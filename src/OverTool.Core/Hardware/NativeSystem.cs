using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Hardware;

/// <summary>Letture di sistema tramite API Windows (nessun contatore WMI / PowerShell).</summary>
public static class NativeSystem
{
    // ---------------------------------------------------------------- CPU per core
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcPerf
    {
        public long Idle, Kernel, User, Dpc, Interrupt;
        public uint InterruptCount;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int returned);

    private static long[]? _lastBusy, _lastTotal;

    /// <summary>Utilizzo (%) di ogni core logico dall'ultima chiamata (la prima restituisce zeri).</summary>
    public static double[] CpuPerCore()
    {
        int n = Environment.ProcessorCount;
        var res = new double[n];
        if (!AppInfo.IsWindows) return res;
        int size = Marshal.SizeOf<ProcPerf>();
        IntPtr buf = Marshal.AllocHGlobal(size * n);
        try
        {
            if (NtQuerySystemInformation(8, buf, size * n, out int ret) != 0) return res;
            int count = Math.Min(n, ret / size);
            var busy = new long[n];
            var total = new long[n];
            for (int i = 0; i < count; i++)
            {
                var p = Marshal.PtrToStructure<ProcPerf>(buf + i * size);
                total[i] = p.Kernel + p.User;           // Kernel comprende l'idle
                busy[i] = total[i] - p.Idle;
            }
            if (_lastBusy is { } lb && _lastTotal is { } lt && lb.Length == n)
            {
                for (int i = 0; i < count; i++)
                {
                    long dt = total[i] - lt[i];
                    res[i] = dt > 0 ? Num.Clamp((busy[i] - lb[i]) * 100.0 / dt, 0, 100) : 0;
                }
            }
            _lastBusy = busy;
            _lastTotal = total;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return res;
    }

    // ---------------------------------------------------------------- core fisici
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref int length);

    public static int PhysicalCores()
    {
        if (!AppInfo.IsWindows) return Environment.ProcessorCount;
        try
        {
            int len = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);   // RelationProcessorCore
            if (len <= 0) return Environment.ProcessorCount;
            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return Environment.ProcessorCount;
                int off = 0, cores = 0;
                while (off < len)
                {
                    cores++;
                    off += Marshal.ReadInt32(buf, off + 4);   // campo Size della struttura
                }
                return Math.Max(1, cores);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch (Exception)
        {
            return Environment.ProcessorCount;
        }
    }

    // ---------------------------------------------------------------- memoria
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    public static Monitoring.RamData Memory()
    {
        var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!AppInfo.IsWindows || !GlobalMemoryStatusEx(ref m)) return new Monitoring.RamData();
        double total = m.TotalPhys, avail = m.AvailPhys;
        double swapTotal = Math.Max(0, (double)m.TotalPageFile - total);
        double swapUsed = Math.Max(0, ((double)m.TotalPageFile - m.AvailPageFile) - (total - avail));
        swapUsed = Math.Min(swapUsed, swapTotal);
        return new Monitoring.RamData
        {
            Total = total,
            Avail = avail,
            Used = total - avail,
            Pct = total > 0 ? (total - avail) * 100.0 / total : 0,
            SwapTotal = swapTotal,
            SwapUsed = swapUsed,
            SwapPct = swapTotal > 0 ? swapUsed * 100.0 / swapTotal : 0,
        };
    }

    // ---------------------------------------------------------------- batteria
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    public static Monitoring.BatteryData? Battery()
    {
        if (!AppInfo.IsWindows || !GetSystemPowerStatus(out var s)) return null;
        if ((s.BatteryFlag & 128) != 0 || s.BatteryFlag == 255 || s.BatteryPercent > 100) return null;   // nessuna batteria
        return new Monitoring.BatteryData { Pct = s.BatteryPercent, Plugged = s.AcLine == 1 };
    }

    public static bool OnBattery() => Battery() is { Plugged: false };

    // ---------------------------------------------------------------- rete
    public static (double Sent, double Received) NetworkBytes()
    {
        double sent = 0, recv = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var st = ni.GetIPv4Statistics();
                sent += st.BytesSent;
                recv += st.BytesReceived;
            }
        }
        catch (Exception) { /* alcune schede virtuali non espongono le statistiche */ }
        return (sent, recv);
    }

    // ---------------------------------------------------------------- dischi
    public static List<Monitoring.DiskData> Disks()
    {
        var list = new List<Monitoring.DiskData>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType is DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Ram) continue;
                double total = d.TotalSize, used = total - d.TotalFreeSpace;
                list.Add(new Monitoring.DiskData { Mount = d.Name, Total = total, Used = used, Pct = total > 0 ? used * 100 / total : 0 });
            }
        }
        catch (Exception) { /* unita' di rete scollegata */ }
        return list;
    }

    // ---------------------------------------------------------------- finestra in primo piano
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    public static string? ForegroundProcess()
    {
        if (!AppInfo.IsWindows) return null;
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == 0) return null;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- processi piu' pesanti
    private static readonly Dictionary<int, TimeSpan> LastCpu = new();
    private static DateTime _lastProcTime = DateTime.UtcNow;

    /// <summary>Raggruppa per nome: CPU% (rispetto a tutti i core) e memoria (working set).</summary>
    public static (int Count, Monitoring.ProcessUsage Usage) Processes()
    {
        var cpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var mem = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        double elapsed = Math.Max(0.2, (now - _lastProcTime).TotalSeconds);
        var next = new Dictionary<int, TimeSpan>();
        Process[] all;
        try { all = Process.GetProcesses(); }
        catch (Exception) { return (0, new Monitoring.ProcessUsage()); }

        foreach (var p in all)
        {
            try
            {
                if (p.Id == 0) continue;   // System Idle Process
                string name = p.ProcessName;
                mem[name] = mem.GetValueOrDefault(name) + p.WorkingSet64;
                var t = p.TotalProcessorTime;
                next[p.Id] = t;
                if (LastCpu.TryGetValue(p.Id, out var prev))
                    cpu[name] = cpu.GetValueOrDefault(name) + (t - prev).TotalSeconds / elapsed * 100.0 / Environment.ProcessorCount;
            }
            catch (Exception) { /* processo protetto o terminato */ }
            finally { p.Dispose(); }
        }
        LastCpu.Clear();
        foreach (var kv in next) LastCpu[kv.Key] = kv.Value;
        _lastProcTime = now;

        return (all.Length, new Monitoring.ProcessUsage
        {
            Cpu = cpu.OrderByDescending(k => k.Value).Take(6).Select(k => (k.Key, Math.Max(0, k.Value))).ToList(),
            Memory = mem.OrderByDescending(k => k.Value).Take(6).Select(k => (k.Key, k.Value)).ToList(),
        });
    }
}
