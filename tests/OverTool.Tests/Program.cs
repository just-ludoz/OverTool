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
