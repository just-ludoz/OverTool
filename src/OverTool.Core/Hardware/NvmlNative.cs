using System.Reflection;
using System.Runtime.InteropServices;

namespace OverTool.Core.Hardware;

/// <summary>Collegamenti P/Invoke a nvml.dll (installata con il driver NVIDIA).</summary>
internal static class NvmlNative
{
    internal const string Lib = "nvml";

    private static readonly string[] Candidates =
    {
        @"C:\Windows\System32\nvml.dll",
        @"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll",
        "nvml.dll",
    };

    private static bool _registered;

    internal static void EnsureResolver()
    {
        if (_registered) return;
        _registered = true;
        NativeLibrary.SetDllImportResolver(typeof(NvmlNative).Assembly, (name, asm, path) =>
        {
            if (name != Lib) return IntPtr.Zero;
            foreach (var c in Candidates)
                if (NativeLibrary.TryLoad(c, out var h)) return h;
            return IntPtr.Zero;
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Utilization { public uint Gpu; public uint Memory; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryInfo { public ulong Total; public ulong Free; public ulong Used; }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlInit_v2();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr nvmlErrorString(int result);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetNumFans(IntPtr device, out uint count);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlSystemGetDriverVersion(byte[] version, uint length);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out MemoryInfo mem);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr device, out uint milliwatts);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetClockInfo(IntPtr device, int clockType, out uint mhz);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint pct);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr device, out uint min, out uint max);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr device, out uint milliwatts);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceGetPowerManagementLimit(IntPtr device, out uint milliwatts);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceSetPowerManagementLimit(IntPtr device, uint milliwatts);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceSetGpcClkVfOffset(IntPtr device, int offsetMhz);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceSetMemClkVfOffset(IntPtr device, int offsetMhz);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceSetFanSpeed_v2(IntPtr device, uint fan, uint speed);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] internal static extern int nvmlDeviceSetDefaultFanSpeed_v2(IntPtr device, uint fan);

    internal static string ErrorText(int rc)
    {
        try
        {
            return Marshal.PtrToStringAnsi(nvmlErrorString(rc)) ?? $"NVML error {rc}";
        }
        catch (Exception)
        {
            return $"NVML error {rc}";
        }
    }

    internal static string Ascii(byte[] buf)
    {
        int n = Array.IndexOf(buf, (byte)0);
        return System.Text.Encoding.ASCII.GetString(buf, 0, n < 0 ? buf.Length : n).Trim();
    }

    /// <summary>Chiama una funzione NVML. "" se OK, altrimenti il testo dell'errore.</summary>
    internal static string Call(string name, Func<int> fn)
    {
        int rc;
        try
        {
            rc = fn();
        }
        catch (EntryPointNotFoundException)
        {
            return "unsupported by driver/GPU (" + name + ")";
        }
        catch (Exception e)
        {
            return e.Message;
        }
        if (rc == 0) return "";
        return ErrorText(rc) + (rc == 4 ? " - run as administrator" : "");
    }
}
