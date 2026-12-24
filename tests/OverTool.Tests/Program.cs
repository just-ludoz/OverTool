using OverTool.Core.Ai;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

// Runner minimale (nessuna dipendenza): `dotnet run --project tests/OverTool.Tests` — codice di uscita 1 se un test fallisce.
// I dati di prova vanno in una cartella temporanea, mai in quella dell'utente.
string tmp = Path.Combine(Path.GetTempPath(), "overtool-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tmp);
Environment.SetEnvironmentVariable("APPDATA", tmp);

int passed = 0, failed = 0;

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine("  ok    " + name); }
    catch (Exception e) { failed++; Console.WriteLine("  FAIL  " + name + " -> " + e.Message); }
}

void True(bool cond, string msg = "condizione falsa") { if (!cond) throw new Exception(msg); }
void Eq<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"atteso {expected}, ottenuto {actual}"); }
void Near(double expected, double actual, double eps = 0.01) { if (Math.Abs(expected - actual) > eps) throw new Exception($"atteso {expected}, ottenuto {actual}"); }

Console.WriteLine("FanCurve");
Test("curva di default valida e monotona", () =>
{
    var c = new FanCurve();
    for (int i = 1; i < c.Points.Count; i++) True(c.Points[i].Pct >= c.Points[i - 1].Pct);
});
Test("punti non monotoni vengono corretti", () =>
{
    var c = new FanCurve(new[] { (40, 80), (60, 30), (80, 50) });
    True(c.Points.All(p => p.Pct >= 80), "la velocita' non deve mai scendere");
});
Test("interpolazione lineare", () =>
{
    var c = new FanCurve(new[] { (40, 30), (80, 70), (90, 100) });
    Near(30, c.Target(20));
    Near(50, c.Target(60));
    Near(100, c.Target(120));
});
Test("minimi di sicurezza", () =>
{
    Eq(100, FanCurve.Safe(86, 30));
    Eq(70, FanCurve.Safe(76, 30));
    Eq(40, FanCurve.Safe(66, 30));
    Eq(30, FanCurve.Safe(50, 10));
    Eq(100, FanCurve.Safe(10, 500));
});

Console.WriteLine("Sensori");
Test("parser dei sensori (formato LibreHardwareMonitor)", () =>
{
    var items = new[]
    {
        new SensorItem("/intelcpu/0/temperature/0", "Temperature", "CPU Core #1", 61),
        new SensorItem("/intelcpu/0/temperature/1", "Temperature", "CPU Core #2", 66),
        new SensorItem("/intelcpu/0/temperature/2", "Temperature", "CPU Package", 70),
        new SensorItem("/intelcpu/0/clock/1", "Clock", "CPU Core #1", 4400),
        new SensorItem("/intelcpu/0/clock/2", "Clock", "CPU Core #2", 4600),
        new SensorItem("/intelcpu/0/power/0", "Power", "CPU Package", 88),
        new SensorItem("/gpu-nvidia/0/temperature/0", "Temperature", "GPU Core", 55),
        new SensorItem("/gpu-nvidia/0/temperature/1", "Temperature", "GPU Hot Spot", 68),
        new SensorItem("/gpu-nvidia/0/fan/0", "Fan", "GPU Fan", 1500),
        new SensorItem("/gpu-amd/0/smalldata/0", "SmallData", "GPU Memory Used", 2048),
        new SensorItem("/lpc/nct/0/temperature/0", "Temperature", "Motherboard", 38),
        new SensorItem("/nvme/0/temperature/0", "Temperature", "Composite", 44),
        new SensorItem("/lpc/nct/0/fan/0", "Fan", "Fan #1", 900),
        new SensorItem("/intelcpu/0/load/0", "Load", "CPU Total", null),
    };
    var s = SensorParser.Parse(items);
    Eq(70.0, s.CpuTemp!.Value);
    Eq(2, s.CoreTemps!.Length);
    Near(4500, s.CpuClock!.Value);
    Eq(4600.0, s.CpuClockMax!.Value);
    Eq(88.0, s.CpuPower!.Value);
    Eq(55.0, s.Gpu["nvidia"].Temp!.Value);
    Eq(68.0, s.Gpu["nvidia"].Hotspot!.Value);
    Eq(1500.0, s.Gpu["nvidia"].FanRpm!.Value);
    Eq(2048.0, s.Gpu["amd"].VramUsed!.Value);
    Eq(38.0, s.MotherboardTemp!.Value);
    Eq(44.0, s.DiskTemp!.Value);
    Eq(2, s.Fans.Count);
    True(s.All.All(r => !double.IsNaN(r.Value)) && s.All.Count == 13, "i sensori senza valore vanno scartati");
    Eq("CPU", s.All[0].Group);
});
Test("formattazione sensori", () =>
{
    Eq("61.0 C", SensorParser.Format("temperature", 61));
    Eq("4400 MHz", SensorParser.Format("clock", 4400));
    Eq("1.25 V", SensorParser.Format("voltage", 1.25));
});

Console.WriteLine("Contatori GPU");
Test("aggregazione dei motori per adattatore", () =>
{
    var eng = new (string, double)[]
    {
        ("pid_1_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 30),
        ("pid_2_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 25),
        ("pid_2_luid_0x00000000_0x0000AAAA_phys_0_eng_1_engtype_Copy", 5),
        ("pid_3_luid_0x00000000_0x0000BBBB_phys_0_eng_0_engtype_3D", 90),
    };
    var mem = new (string, double)[]
    {
        ("luid_0x00000000_0x0000AAAA_phys_0", 2.0 * 1048576 * 1024),
        ("luid_0x00000000_0x0000BBBB_phys_0", 512.0 * 1048576),
    };
    var r = GpuCounters.Build(eng, mem);
    Eq(2, r.Count);
    var a = r["0x00000000_0x0000aaaa"];
    Near(55, a.Util);
    Near(55, a.Engines["3d"]);
    Near(5, a.Engines["copy"]);
    // l'adattatore con 2 GB e' quello NVIDIA se la VRAM usata e' 2048 MB
    Eq("0x00000000_0x0000aaaa", GpuCounters.MatchNvidia(r, 2048)!);
    Eq("0x00000000_0x0000bbbb", GpuCounters.PickUnused(r, new HashSet<string> { "0x00000000_0x0000aaaa" })!);
});

Console.WriteLine("Localizzazione");
Test("ogni chiave esiste in italiano e inglese", () =>
{
    Loc.Lang = "it";
    string it = Loc.T("nav_dash");
    Loc.Lang = "en";
    string en = Loc.T("nav_dash");
    True(it != en && it.Length > 0 && en.Length > 0, "traduzioni uguali o vuote");
    Eq("chiave_inesistente", Loc.T("chiave_inesistente"));
});
Test("nessun riferimento al vecchio nome", () =>
{
    foreach (var lang in new[] { "it", "en" })
    {
        Loc.Lang = lang;
        foreach (var k in new[] { "oc_warn", "fps_missing", "st_autostart", "gpu_hint", "admin_howto" })
            True(!Loc.T(k).Contains("PowerControl"), k);
    }
});

Console.WriteLine("Impostazioni");
Test("salvataggio e rilettura", () =>
{
    var s = new AppSettings { Lang = "en" };
    s.Ui.CpuWarn = 77;
    s.Oc.Last.Core = 120;
    s.Oc.Last.Curve = new FanCurve().ToSettings();
    s.Oc.Profiles["1"] = new OcProfile { Mem = 400, FanMode = "curve" };
    SettingsStore.Save(s);
    var r = SettingsStore.Load();
    Eq("en", r.Lang!);
    Eq(77, r.Ui.CpuWarn);
    Eq(120, r.Oc.Last.Core);
    Eq(400, r.Oc.Profiles["1"].Mem);
    Eq(5, r.Oc.Last.Curve.Count);
    True(AppInfo.SettingsFile.StartsWith(tmp), "le impostazioni devono stare nella cartella di prova");
});
Test("file corrotto -> valori predefiniti", () =>
{
    File.WriteAllText(AppInfo.SettingsFile, "{ not json");
    var r = SettingsStore.Load();
    Eq(90, r.Ui.CpuWarn);
});

Console.WriteLine("Ottimizzazione");
Test("ogni impostazione ha titolo e descrizione tradotti", () =>
{
    foreach (var tw in TweakCatalog.Build(new List<string>()))
    {
        True(Loc.Has("opt_t_" + tw.Id), "opt_t_" + tw.Id);
        True(Loc.Has("opt_d_" + tw.Id), "opt_d_" + tw.Id);
    }
});
Test("estrazione GUID dal piano energetico", () =>
{
    Eq("381b4222-f694-41f0-9685-ff5bb260df2e", PowerCfg.ExtractGuid("GUID combinazione per il risparmio energia: 381B4222-F694-41F0-9685-FF5BB260DF2E  (Bilanciato)")!);
    True(PowerCfg.ExtractGuid("niente") is null);
});
Test("backup valori originali (snapshot JSON)", () =>
{
    var s = new AppSettings();
    var eng = new OptEngine(s);
    True(eng.Tweaks.Count == 11, "11 impostazioni attese");
    True(!eng.AnyBackup);
});

Console.WriteLine("Salute e allarmi");
Snapshot Snap(double? cpuTemp = null, double? gpuTemp = null, double ram = 40, double disk = 50) => new()
{
    Cpu = new CpuData { Temp = cpuTemp },
    Ram = new RamData { Pct = ram },
    Gpus = new[] { new GpuData { Name = "GPU", Vendor = "nvidia", Temp = gpuTemp } },
    Disks = new[] { new DiskData { Pct = disk } },
};
Test("salute: tutto ok", () => Eq(HealthLevel.Ok, Health.Evaluate(Snap(50, 50), new UiSettings()).Level));
Test("salute: CPU calda = problema", () =>
{
    var (l, m) = Health.Evaluate(Snap(95, 50), new UiSettings());
    Eq(HealthLevel.Problem, l);
    True(m.Contains("hl_cpu_hot"));
});
Test("salute: RAM quasi piena = attenzione", () => Eq(HealthLevel.Warning, Health.Evaluate(Snap(50, 50, 88), new UiSettings()).Level));

Console.WriteLine("Overclock controller");
var settings = new AppSettings();
var fake = new FakeTuner();
var oc = new OverclockController(fake, settings);
Test("manuale applica subito con minimi di sicurezza", () =>
{
    var errs = new List<string>();
    oc.SetFanMode("manual", 35, FanCurve.Default, errs, gpuTemp: 80);
    Eq(70, fake.LastFan);   // a 80 C il minimo e' 70%
    Eq("manual", oc.FanMode);
});
Test("curva: la ventola segue la temperatura e scende gradualmente", () =>
{
    var errs = new List<string>();
    oc.SetFanMode("curve", 50, FanCurve.Default, errs, gpuTemp: 50);
    oc.FanStep(Snap(null, 85));
    Eq(100, fake.LastFan);
    oc.FanStep(Snap(null, 45));
    Eq(97, fake.LastFan);   // discesa di 3 punti per volta
});
Test("temperatura critica: ripristino automatico", () =>
{
    oc.Dirty = true;
    var warn = oc.Evaluate(Snap(null, 95), new UiSettings(), out _);
    True(warn.Contains("alert_crit"));
    True(fake.EmergencyCalled);
    True(oc.CriticalActive);
    oc.Evaluate(Snap(null, 60), new UiSettings(), out _);
    True(!oc.CriticalActive, "dopo il raffreddamento l'allarme rientra");
});
Test("errore ventola: ritorno al controllo automatico", () =>
{
    fake.FailFan = true;
    var errs = new List<string>();
    oc.SetFanMode("curve", 50, FanCurve.Default, errs, gpuTemp: 50);
    oc.FanStep(Snap(null, 70));
    Eq("auto", oc.FanMode);
    True(oc.FanError.Length > 0);
});


Console.WriteLine("Assistente AI (analisi locale)");
AdvisorInput In(Snapshot sn, double[]? cpuHist = null, double[]? gpuHist = null, bool oc = false, (int, int)? opt = null)
{
    var h = new Dictionary<string, double[]>();
    if (cpuHist is not null) h["cpu"] = cpuHist;
    if (gpuHist is not null) h["g0_util"] = gpuHist;
    return new AdvisorInput { Snapshot = sn, State = new MonitorState(sn, h), Ui = new UiSettings(), SensorsAvailable = true, OverclockApplied = oc, OptScore = opt };
}
Snapshot Sn(double cpu = 20, double? cpuT = 50, double? gpuUtil = 20, double? gpuT = 50, double ram = 40, double? fan = null, double? freq = null, double? freqMax = null) => new()
{
    Cpu = new CpuData { Pct = cpu, Temp = cpuT, Freq = freq, FreqMax = freqMax },
    Ram = new RamData { Pct = ram, Used = ram * 1e8, Total = 1e10 },
    Gpus = new[] { new GpuData { Name = "GPU", Vendor = "nvidia", Util = gpuUtil, Temp = gpuT, Fan = fan } },
};
bool Has(List<Insight> l, string key, Severity? sev = null) => l.Any(i => i.Key == key && (sev is null || i.Severity == sev));
Test("sistema sano: solo 'tutto a posto'", () =>
{
    var r = Advisor.Analyze(In(Sn()));
    Eq(1, r.Count); True(Has(r, "ai_good")); Eq(100, Advisor.Score(r));
});
Test("collo di bottiglia CPU (media degli ultimi secondi)", () =>
{
    var r = Advisor.Analyze(In(Sn(cpu: 40, gpuUtil: 40), Enumerable.Repeat(95.0, 10).ToArray(), Enumerable.Repeat(40.0, 10).ToArray()));
    True(Has(r, "ai_cpu_bound", Severity.Warning));
    True(!Has(r, "ai_good"));
});
Test("un picco isolato non genera falsi allarmi", () =>
{
    var hist = Enumerable.Repeat(20.0, 9).Append(100).ToArray();
    True(!Has(Advisor.Analyze(In(Sn(cpu: 100, gpuUtil: 20), hist, Enumerable.Repeat(20.0, 10).ToArray())), "ai_cpu_bound"));
});
Test("GPU al limite = solo informazione", () =>
{
    var r = Advisor.Analyze(In(Sn(cpu: 50, gpuUtil: 99), Enumerable.Repeat(50.0, 10).ToArray(), Enumerable.Repeat(99.0, 10).ToArray()));
    True(Has(r, "ai_gpu_bound", Severity.Info));
});
Test("temperature alte: CPU e GPU critiche, punteggio basso", () =>
{
    var r = Advisor.Analyze(In(Sn(cpuT: 95, gpuT: 90)));
    True(Has(r, "ai_cpu_hot", Severity.Critical)); True(Has(r, "ai_gpu_hot", Severity.Critical));
    True(Advisor.Score(r) <= 40, "punteggio troppo alto");
    Eq(Severity.Critical, r[0].Severity);
});
Test("throttling: frequenza bassa con CPU calda e carica", () =>
    True(Has(Advisor.Analyze(In(Sn(cpu: 90, cpuT: 92, freq: 3000, freqMax: 4800))), "ai_cpu_throttle")));
Test("CPU calda a riposo", () =>
    True(Has(Advisor.Analyze(In(Sn(cpu: 5, cpuT: 74), Enumerable.Repeat(5.0, 10).ToArray())), "ai_cpu_idle_hot")));
Test("RAM piena indica il processo piu' pesante", () =>
{
    var sn = new Snapshot
    {
        Cpu = new CpuData { Pct = 10 }, Ram = new RamData { Pct = 94, Used = 15e9, Total = 16e9 },
        Procs = new ProcessUsage { Memory = new (string, double)[] { ("chrome", 6e9) } },
    };
    var i = Advisor.Analyze(In(sn)).First(x => x.Key == "ai_ram_high");
    Eq(Severity.Critical, i.Severity);
    True(i.Text.Contains("chrome"), i.Text);
});
Test("overclock vicino alla soglia critica", () =>
    True(Has(Advisor.Analyze(In(Sn(gpuT: 86), oc: true)), "ai_oc_hot")));
Test("ventola GPU lenta e poche ottimizzazioni", () =>
{
    var r = Advisor.Analyze(In(Sn(gpuT: 78, fan: 30), opt: (1, 11)));
    True(Has(r, "ai_gpu_fan")); True(Has(r, "ai_opt_low"));
});
Test("ogni suggerimento ha titolo e testo in IT e EN con i segnaposto giusti", () =>
{
    string[] keys = { "ai_cpu_bound","ai_gpu_bound","ai_cpu_hot","ai_cpu_idle_hot","ai_cpu_throttle","ai_gpu_hot","ai_gpu_fan","ai_oc_hot",
        "ai_vram","ai_ram_high","ai_swap","ai_disk","ai_batt","ai_bg_hog","ai_no_sensors","ai_opt_low","ai_good" };
    int[] args = { 2,2,2,1,3,2,2,2,1,5,2,2,1,2,0,2,0 };
    for (int i = 0; i < keys.Length; i++)
        foreach (var lang in new[] { "it", "en" })
        {
            Loc.Lang = lang;
            True(Loc.Has(keys[i] + "_t") && Loc.Has(keys[i]), keys[i]);
            var text = new Insight(Severity.Info, keys[i], Enumerable.Repeat((object)"X", args[i]).ToArray()).Text;
            True(!text.Contains('{'), keys[i] + "/" + lang + ": " + text);
        }
});

Console.WriteLine("Client Claude");
Test("richiesta: modello, system, token e messaggi alternati", () =>
{
    var json = ClaudeClient.BuildRequest("claude-haiku-5-5", "sys", new[]
    {
        new ChatMessage("assistant", "ignorato (parte con assistant)"),
        new ChatMessage("user", "a"), new ChatMessage("user", "b"), new ChatMessage("assistant", "c"), new ChatMessage("user", "d"),
    });
    using var doc = System.Text.Json.JsonDocument.Parse(json);
    var r = doc.RootElement;
    Eq("claude-haiku-5-5", r.GetProperty("model").GetString()!);
    Eq("sys", r.GetProperty("system").GetString()!);
    Eq(ClaudeClient.MaxTokens, r.GetProperty("max_tokens").GetInt32());
    var m = r.GetProperty("messages");
    Eq(3, m.GetArrayLength());
    Eq("user", m[0].GetProperty("role").GetString()!);
    Eq("a\n\nb", m[0].GetProperty("content").GetString()!);
    Eq("user", m[2].GetProperty("role").GetString()!);
});
Test("risposta riuscita: unisce i blocchi di testo", () =>
{
    var r = ClaudeClient.ParseResponse(200, "{\"content\":[{\"type\":\"text\",\"text\":\"Ciao \"},{\"type\":\"text\",\"text\":\"mondo\"}],\"stop_reason\":\"end_turn\"}");
    True(r.Ok); Eq("Ciao mondo", r.Text);
});
Test("risposta troncata dal limite di token", () =>
    True(ClaudeClient.ParseResponse(200, "{\"content\":[{\"type\":\"text\",\"text\":\"abc\"}],\"stop_reason\":\"max_tokens\"}").Text.EndsWith("…")));
Test("errori mappati sulle chiavi di traduzione", () =>
{
    var e401 = ClaudeClient.ParseResponse(401, "{\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key\"}}");
    True(!e401.Ok); Eq("ai_err_key", e401.ErrorKey); Eq("invalid x-api-key", e401.Detail);
    Eq("ai_err_rate", ClaudeClient.ParseResponse(429, "{}").ErrorKey);
    Eq("ai_err_busy", ClaudeClient.ParseResponse(529, "{}").ErrorKey);
    Eq("ai_err_other", ClaudeClient.ParseResponse(400, "non json").ErrorKey);
    Eq("ai_err_other", ClaudeClient.ParseResponse(200, "{}").ErrorKey);
    foreach (var k in new[] { "ai_err_key", "ai_err_rate", "ai_err_busy", "ai_err_net", "ai_err_other" }) True(Loc.Has(k), k);
});
Test("riepilogo per l'AI: senza processi non li include", () =>
{
    var sn = new Snapshot
    {
        Cpu = new CpuData { Name = "Test CPU", Pct = 12 }, Ram = new RamData { Pct = 40, Used = 4e9, Total = 1e10 },
        Procs = new ProcessUsage { Cpu = new (string, double)[] { ("secret.exe", 50) } }, Foreground = "game.exe",
    };
    var input = In(sn);
    var local = Advisor.Analyze(input);
    var with = ClaudeClient.BuildSnapshot(input, local, true, true);
    var without = ClaudeClient.BuildSnapshot(input, local, false, true);
    True(with.Contains("secret.exe") && with.Contains("game.exe") && with.Contains("Test CPU"));
    True(!without.Contains("secret.exe") && !without.Contains("game.exe"), "i nomi dei processi non devono uscire");
    True(ClaudeClient.SystemPrompt("it").Contains("Italian") && ClaudeClient.SystemPrompt("en").Contains("English"));
});
Test("chiave API: mai in chiaro nelle impostazioni", () =>
{
    var s = new AppSettings();
    s.Ai.KeyProtected = Dpapi.Protect("sk-ant-test") ?? "";   // su Linux restituisce null
    SettingsStore.Save(s);
    True(!File.ReadAllText(AppInfo.SettingsFile).Contains("sk-ant-test"));
    if (AppInfo.IsWindows) Eq("sk-ant-test", Dpapi.Unprotect(s.Ai.KeyProtected)!);
});

Console.WriteLine("Allarmi e modalita' leggera");
Test("cronologia allarmi: una voce per comparsa", () =>
{
    var log = new AlertLog(3);
    log.Update(new[] { "alert_cpu" });
    log.Update(new[] { "alert_cpu" });          // ancora attivo: nessuna nuova voce
    Eq(1, log.Entries.Count);
    log.Update(Array.Empty<string>());
    log.Update(new[] { "alert_cpu", "alert_gpu" });
    Eq(3, log.Entries.Count);
    Eq("alert_gpu", log.Entries[0].Key);
    log.Update(Array.Empty<string>()); log.Update(new[] { "alert_crit" });
    Eq(3, log.Entries.Count);                    // massimo 3
    Eq("alert_crit", log.Entries[0].Key);
});
Test("statistiche: i sensori restano fuori se non richiesti", () =>
{
    var st = new StatsTracker();
    st.Add("cpu_load", 10);
    st.AddMany(new[] { ("s:/cpu/temp", 50.0), ("s:/cpu/temp", 70.0) });
    Eq(1, st.Export(false).Count);
    var all = st.Export(true);
    Eq(2, all.Count);
    Near(60, all["s:/cpu/temp"].Avg);
});
Test("richieste del monitor: valori predefiniti", () =>
{
    var m = new HardwareMonitor();
    True(!m.Eco && !m.LightMode && m.Needs == Demand.All);
    m.Needs = Demand.Processes | Demand.History;
    True((m.Needs & Demand.Io) == 0 && (m.Needs & Demand.Processes) != 0);
    Eq(4.0, HardwareMonitor.EcoInterval);
});

Console.WriteLine("Formattazione e statistiche");
Test("byte e durata", () =>
{
    Eq("1.5 KB", Fmt.Bytes(1536));
    Eq("2.0 GB", Fmt.Bytes(2L * 1024 * 1024 * 1024));
    Eq("1d 01:01:01", Fmt.Duration(86400 + 3661));
});
Test("min / max / media", () =>
{
    var st = new StatsTracker();
    st.Add("x", 10); st.Add("x", 30); st.Add("x", null);
    var r = st.Export()["x"];
    Near(10, r.Min); Near(30, r.Max); Near(20, r.Avg);
    st.Reset();
    Eq(0, st.Export().Count);
});

Directory.Delete(tmp, true);
Console.WriteLine($"\n{passed} test superati, {failed} falliti");
return failed == 0 ? 0 : 1;

sealed class FakeTuner : IGpuTuner
{
    public int? LastFan;
    public bool EmergencyCalled, FailFan;
    public string Vendor => "nvidia";
    public string Label => "fake";
    public bool Ready => true;
    public string Error => "";
    public string GpuName => "Fake GPU";
    public bool SoftwareFan => true;
    public bool NeedsAdmin => false;
    public string PowerUnit => "W";
    public (int Lo, int Hi) CoreLimits => (-200, 300);
    public (int Lo, int Hi) MemLimits => (-500, 1000);
    public bool OverdriveEnabled => true;
    public PowerRange? GetPowerRange() => new(100, 400, 250, 250);
    public string SetPower(int value) => "";
    public string SetCoreOffset(int mhz) => "";
    public string SetMemOffset(int mhz) => "";
    public string SetFan(int pct) { if (FailFan) return "boom"; LastFan = pct; return ""; }
    public string FanAuto() { LastFan = null; return ""; }
    public string ApplyFan(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points) => "";
    public List<string> ResetAll() => new();
    public void Emergency() { EmergencyCalled = true; LastFan = 100; }
}
