// FIP Monitor - base: log, Win32, SDK DirectOutput e sensores.
// Compila com o csc do .NET Framework 4.x (C# 5) - veja build.ps1.

using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("FIP Monitor")]
[assembly: System.Reflection.AssemblyProduct("FIP Monitor")]
[assembly: System.Reflection.AssemblyVersion("0.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.4.0.0")]

namespace FipMonitor
{
    // ------------------------------------------------------------------ log
    static class Log
    {
        static readonly object Gate = new object();

        // Fica em Documentos, não em AppData: o Windows virtualiza o AppData para apps empacotados
        // (e para tudo que eles abrem), e aí cada instância podia enxergar uma config diferente.
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FIP Monitor");

        // Local usado até a versão 0.3 (só para migrar a config antiga).
        public static readonly string OldDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FipMonitor");
        public static string FilePath { get { return Path.Combine(Dir, "log.txt"); } }

        public static void Init()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1024 * 1024) fi.Delete();
            }
            catch { }
        }

        public static void W(string format, params object[] args)
        {
            try
            {
                string msg = args.Length > 0 ? string.Format(CultureInfo.InvariantCulture, format, args) : format;
                lock (Gate)
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine,
                        Encoding.UTF8);
            }
            catch { }
        }

        public static string Hr(int hr) { return "0x" + hr.ToString("X8"); }
    }

    // --------------------------------------------------------------- Win32
    static class Native
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDllDirectory(string path);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryEx(string path, IntPtr hFile, uint flags);

        [DllImport("user32")]
        public static extern bool SetProcessDPIAware();

        [DllImport("uxtheme", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        [DllImport("dwmapi")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    }

    // ------------------------------------------------- SDK DirectOutput
    // Assinaturas conforme C:\Program Files\Logitech\DirectOutput\SDK\Include\DirectOutput.h
    static class DirectOutput
    {
        public static readonly Guid DeviceTypeFip = new Guid("3E083CD8-6A37-4A58-80A8-3D6A2C07513E");
        public const uint FLAG_SET_AS_ACTIVE = 1;
        public const int E_PAGENOTACTIVE = unchecked((int)0xFF040001);

        public const uint BtnUp = 0x002;    // knob direito, sentido horário
        public const uint BtnDown = 0x004;  // knob direito, anti-horário
        public const uint BtnLeft = 0x008;  // knob esquerdo, anti-horário
        public const uint BtnRight = 0x010; // knob esquerdo, sentido horário
        public const uint Btn1 = 0x020, Btn2 = 0x040, Btn3 = 0x080, Btn4 = 0x100, Btn5 = 0x200, Btn6 = 0x400;

        public static string LoadedFrom;

        // Carrega a DLL pelo caminho registrado pelo driver; as chamadas [DllImport] abaixo
        // passam a usar o módulo já carregado.
        public static void Load()
        {
            string path = null;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Saitek\DirectOutput"))
                    if (k != null) path = k.GetValue("DirectOutput") as string;
            }
            catch { }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                path = @"C:\Program Files\Logitech\DirectOutput\DirectOutput.dll";
            if (!File.Exists(path))
                throw new FileNotFoundException(
                    "DirectOutput.dll não encontrada. Instale o driver do Logitech/Saitek FIP.", path);

            Native.SetDllDirectory(Path.GetDirectoryName(path));
            IntPtr h = Native.LoadLibraryEx(path, IntPtr.Zero, 0x8 /* LOAD_WITH_ALTERED_SEARCH_PATH */);
            if (h == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Falha ao carregar " + path);
            LoadedFrom = path;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void EnumerateCallback(IntPtr hDevice, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void DeviceChangeCallback(IntPtr hDevice, [MarshalAs(UnmanagedType.I1)] bool added, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void PageChangeCallback(IntPtr hDevice, uint page, [MarshalAs(UnmanagedType.I1)] bool active, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void SoftButtonCallback(IntPtr hDevice, uint buttons, IntPtr ctx);

        const string Dll = "DirectOutput.dll";

        [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int DirectOutput_Initialize(string pluginName);
        [DllImport(Dll)] public static extern int DirectOutput_Deinitialize();
        [DllImport(Dll)] public static extern int DirectOutput_RegisterDeviceCallback(DeviceChangeCallback cb, IntPtr ctx);
        [DllImport(Dll)] public static extern int DirectOutput_Enumerate(EnumerateCallback cb, IntPtr ctx);
        [DllImport(Dll)] public static extern int DirectOutput_RegisterPageCallback(IntPtr h, PageChangeCallback cb, IntPtr ctx);
        [DllImport(Dll)] public static extern int DirectOutput_RegisterSoftButtonCallback(IntPtr h, SoftButtonCallback cb, IntPtr ctx);
        [DllImport(Dll)] public static extern int DirectOutput_GetDeviceType(IntPtr h, out Guid type);
        [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int DirectOutput_AddPage(IntPtr h, uint page, string debugName, uint flags);
        [DllImport(Dll)] public static extern int DirectOutput_RemovePage(IntPtr h, uint page);
        [DllImport(Dll)] public static extern int DirectOutput_SetLed(IntPtr h, uint page, uint index, uint value);
        [DllImport(Dll)] public static extern int DirectOutput_SetImage(IntPtr h, uint page, uint index, uint cb, byte[] data);
        [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int DirectOutput_GetSerialNumber(IntPtr h, StringBuilder sb, uint size);
    }

    // --------------------------------------------------------- sensores
    sealed class Snapshot
    {
        public bool AfterburnerOk;
        public float CpuTemp = float.NaN, CpuUse = float.NaN, CpuClock = float.NaN, CpuPower = float.NaN;
        public float GpuTemp = float.NaN, GpuTemp2 = float.NaN, GpuUse = float.NaN, GpuClock = float.NaN;
        public float GpuPower = float.NaN, FanPct = float.NaN, FanRpm = float.NaN;
        public float VramUsedMb = float.NaN, VramTotalMb = float.NaN;
        public double RamUsedGb = double.NaN, RamTotalGb = double.NaN;
        public float RamLoad = float.NaN;
    }

    // Lê a memória compartilhada "MAHMSharedMemory" do MSI Afterburner (formato v2.0).
    // As entradas são identificadas pelo dwSrcId, que não depende do idioma do Afterburner.
    static class Afterburner
    {
        const uint Signature = 0x4D41484D; // 'MAHM'
        const uint AllCores = 0xFFFFFFFF;  // entrada agregada da CPU

        public static void Read(Snapshot s)
        {
            MemoryMappedFile mmf;
            try { mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read); }
            catch (FileNotFoundException) { return; }

            using (mmf)
            using (var v = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
            {
                if (v.ReadUInt32(0) != Signature || v.ReadUInt32(4) < 0x20000) return;
                uint headerSize = v.ReadUInt32(8), count = v.ReadUInt32(12), entrySize = v.ReadUInt32(16);
                if (entrySize < 1324) return;

                for (uint i = 0; i < count; i++)
                {
                    long o = headerSize + (long)i * entrySize;
                    float val = v.ReadSingle(o + 1300);
                    uint gpu = v.ReadUInt32(o + 1316);
                    uint src = v.ReadUInt32(o + 1320);

                    if (gpu == AllCores)
                    {
                        switch (src)
                        {
                            case 0x080: s.CpuTemp = val; break;
                            case 0x090: s.CpuUse = val; break;
                            case 0x0A0: s.CpuClock = val; break;
                            case 0x100: s.CpuPower = val; break;
                        }
                    }
                    else if (gpu == 0)
                    {
                        switch (src)
                        {
                            case 0x00: s.GpuTemp = val; break;
                            case 0xB0: s.GpuTemp2 = val; break;
                            case 0x30: s.GpuUse = val; break;
                            case 0x20: s.GpuClock = val; break;
                            case 0x61: s.GpuPower = val; break;
                            case 0x10: s.FanPct = val; break;
                            case 0x11: s.FanRpm = val; break;
                            case 0x31: s.VramUsedMb = val; break;
                        }
                    }
                }
                s.AfterburnerOk = true;
            }
        }
    }

    static class Sensors
    {
        static bool? lastAfterburner;
        static float vramTotalMb = float.NaN;
        static bool vramProbed;

        // Tamanho da VRAM informado pelo driver de vídeo (o "máximo" do Afterburner é só o limite do gráfico).
        static float VramTotalMb()
        {
            if (vramProbed) return vramTotalMb;
            vramProbed = true;
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return vramTotalMb;
                    long best = 0;
                    foreach (var name in cls.GetSubKeyNames())
                    {
                        try
                        {
                            using (var k = cls.OpenSubKey(name))
                            {
                                object o = k == null ? null : k.GetValue("HardwareInformation.qwMemorySize");
                                if (o is long) best = Math.Max(best, (long)o);
                                else if (o is byte[] && ((byte[])o).Length >= 8) best = Math.Max(best, BitConverter.ToInt64((byte[])o, 0));
                            }
                        }
                        catch { }
                    }
                    if (best > 0) vramTotalMb = best / 1048576f;
                }
            }
            catch (Exception ex) { Log.W("não foi possível ler o tamanho da VRAM: " + ex.Message); }
            Log.W("VRAM total: {0} MB", vramTotalMb);
            return vramTotalMb;
        }

        public static Snapshot Sample()
        {
            var s = new Snapshot();
            s.VramTotalMb = VramTotalMb();
            try { Afterburner.Read(s); }
            catch (Exception ex) { s.AfterburnerOk = false; Log.W("erro lendo o Afterburner: " + ex.Message); }
            if (lastAfterburner != s.AfterburnerOk)
            {
                Log.W(s.AfterburnerOk ? "Afterburner: dados disponíveis" : "Afterburner: memória compartilhada indisponível");
                lastAfterburner = s.AfterburnerOk;
            }

            var m = new Native.MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                s.RamTotalGb = m.ullTotalPhys / 1073741824.0;
                s.RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                s.RamLoad = m.dwMemoryLoad;
            }
            return s;
        }
    }

    sealed class History
    {
        public const int N = 120; // 2 minutos, 1 amostra por segundo
        public readonly float[] CpuTemp = Filled(), CpuUse = Filled(), GpuTemp = Filled(), GpuUse = Filled();

        static float[] Filled()
        {
            var a = new float[N];
            for (int i = 0; i < N; i++) a[i] = float.NaN;
            return a;
        }

        public void Add(Snapshot s)
        {
            Push(CpuTemp, s.CpuTemp); Push(CpuUse, s.CpuUse);
            Push(GpuTemp, s.GpuTemp); Push(GpuUse, s.GpuUse);
        }

        static void Push(float[] a, float v)
        {
            Array.Copy(a, 1, a, 0, N - 1);
            a[N - 1] = v;
        }
    }
}
