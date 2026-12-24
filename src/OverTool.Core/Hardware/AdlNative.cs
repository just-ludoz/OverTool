using System.Runtime.InteropServices;

namespace OverTool.Core.Hardware;

/// <summary>Collegamenti P/Invoke ad atiadlxx.dll (driver AMD, ADL Overdrive8).</summary>
internal static class AdlNative
{
    internal const string Lib = "atiadlxx";

    private static bool _registered;

    internal static void EnsureResolver()
    {
        if (_registered) return;
        _registered = true;
        NativeLibrary.SetDllImportResolver(typeof(AdlNative).Assembly, (name, asm, path) =>
        {
            if (name != Lib) return IntPtr.Zero;
            string root = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            foreach (var c in new[] { Path.Combine(root, "System32", "atiadlxx.dll"), "atiadlxx.dll", "atiadlxy.dll" })
                if (NativeLibrary.TryLoad(c, out var h)) return h;
            return IntPtr.Zero;
        });
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate IntPtr MemAlloc(int size);

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdapterInfo
    {
        public int Size;
        public int AdapterIndex;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] Udid;
        public int BusNumber;
        public int DeviceNumber;
        public int FunctionNumber;
        public int VendorId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] AdapterName;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] DisplayName;
        public int Present;
        public int Exist;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] DriverPath;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] DriverPathExt;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] PnpString;
        public int OsDisplayIndex;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Main_Control_Create(MemAlloc callback, int enumConnectedAdapters, out IntPtr context);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Main_Control_Destroy(IntPtr context);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int count);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr context, IntPtr buffer, int size);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Overdrive_Caps(IntPtr context, int adapter, out int supported, out int enabled, out int version);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Overdrive8_Init_SettingX2_Get(IntPtr context, int adapter, out int capabilities, ref int count, out IntPtr list);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Overdrive8_Current_SettingX2_Get(IntPtr context, int adapter, ref int count, out IntPtr list);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int ADL2_Overdrive8_Setting_Set(IntPtr context, int adapter, int[] input, int[] output);

    internal static string Text(byte[] raw)
    {
        int n = Array.IndexOf(raw, (byte)0);
        return System.Text.Encoding.ASCII.GetString(raw, 0, n < 0 ? raw.Length : n).Trim();
    }
}
