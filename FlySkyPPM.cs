// FlySkyPPM - reads PPM from the FS-i6 trainer port through an audio input
// and drives vJoy device 1 with full 0..100% travel on every axis.
// Build: csc /platform:x64 /optimize /win32icon:fpv.ico FlySkyPPM.cs   (C# 5, .NET Framework 4)
// Usage: FlySkyPPM.exe [--test] [--sim] [--reset]   (input is chosen in the window and saved in settings.txt)
//   Build: csc /target:winexe /platform:x64 /optimize /unsafe /win32icon:fpv.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll FlySkyPPM.cs MainForm.cs CalibForm.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// ======================= audio: WASAPI (low latency) =======================
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    int RegisterEndpointNotificationCallback(IntPtr client);
    int UnregisterEndpointNotificationCallback(IntPtr client);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    int GetCount(out int count);
    int Item(int index, out IMMDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    int OpenPropertyStore(int access, out IPropertyStore store);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetState(out int state);
}
[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    int GetCount(out int count);
    int GetAt(int prop, out PROPERTYKEY key);
    int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
    int Commit();
}
[StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
[StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }

// IAudioClient3 declares the whole vtable (IAudioClient + IAudioClient2 + IAudioClient3).
[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient3
{
    int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    int GetBufferSize(out int frames);
    int GetStreamLatency(out long latency);
    int GetCurrentPadding(out int frames);
    int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    int GetMixFormat(out IntPtr format);
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    int Start();
    int Stop();
    int Reset();
    int SetEventHandle(IntPtr handle);
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    int IsOffloadCapable(int category, out int capable);
    int SetClientProperties(IntPtr props);
    int GetBufferSizeLimits(IntPtr format, int eventDriven, out long min, out long max);
    int GetSharedModeEnginePeriod(IntPtr format, out int defaultPeriod, out int fundamentalPeriod, out int minPeriod, out int maxPeriod);
    int GetCurrentSharedModeEnginePeriod(out IntPtr format, out int period);
    int InitializeSharedAudioStream(int streamFlags, int periodInFrames, IntPtr format, IntPtr sessionGuid);
}
[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    int GetBufferSize(out int frames);
    int GetStreamLatency(out long latency);
    int GetCurrentPadding(out int frames);
    int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    int GetMixFormat(out IntPtr format);
    int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    int Start();
    int Stop();
    int Reset();
    int SetEventHandle(IntPtr handle);
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}
[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    int GetBuffer(out IntPtr data, out int frames, out int flags, out long devicePosition, out long qpcPosition);
    int ReleaseBuffer(int frames);
    int GetNextPacketSize(out int frames);
}
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

class WasapiCapture
{
    public int Rate, Channels, Bits, BlockAlign;
    public bool IsFloat;
    public string DeviceName, DeviceId, Mode;
    public double EnginePeriodMs;
    IAudioClient3 client3; IAudioClient client; IAudioCaptureClient cap;
    public AutoResetEvent Event = new AutoResetEvent(false);
    short[] conv = new short[0];

    static readonly PROPERTYKEY PKEY_FriendlyName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

    public class Dev { public string Id, Name; public override string ToString() { return Name; } }

    // all active recording inputs (microphones, line-ins) with their stable Windows ids
    public static List<Dev> ListDevices()
    {
        var res = new List<Dev>();
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDeviceCollection col; en.EnumAudioEndpoints(1 /*capture*/, 1 /*active*/, out col);
            int n; col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d; col.Item(i, out d);
                string id; d.GetId(out id);
                res.Add(new Dev { Id = id, Name = Name(d) });
            }
        }
        catch { }
        return res;
    }

    static string Name(IMMDevice d)
    {
        IPropertyStore ps; d.OpenPropertyStore(0, out ps);
        var key = PKEY_FriendlyName; PROPVARIANT v; ps.GetValue(ref key, out v);
        return v.vt == 31 ? Marshal.PtrToStringUni(v.p) : "";
    }

    // opens a recording input by its Windows id, in shared mode:
    // the Windows default device is not changed and other apps can keep using the microphone
    public bool Open(string deviceId)
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice dev;
        if (en.GetDevice(deviceId, out dev) != 0 || dev == null) return false;
        int state; dev.GetState(out state);
        if (state != 1) return false;
        DeviceName = Name(dev); DeviceId = deviceId;

        object o;
        var iid3 = typeof(IAudioClient3).GUID;
        if (dev.Activate(ref iid3, 23, IntPtr.Zero, out o) == 0) client3 = (IAudioClient3)o;
        else { var iid = typeof(IAudioClient).GUID; Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 23, IntPtr.Zero, out o)); client = (IAudioClient)o; }

        IntPtr fmt;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.GetMixFormat(out fmt) : client.GetMixFormat(out fmt));
        short tag = Marshal.ReadInt16(fmt, 0);
        Channels = Marshal.ReadInt16(fmt, 2);
        Rate = Marshal.ReadInt32(fmt, 4);
        BlockAlign = Marshal.ReadInt16(fmt, 12);
        Bits = Marshal.ReadInt16(fmt, 14);
        IsFloat = tag == 3;
        if (tag == unchecked((short)0xFFFE))
        {
            var sub = new byte[16]; Marshal.Copy(fmt + 24, sub, 0, 16);
            IsFloat = new Guid(sub) == new Guid("00000003-0000-0010-8000-00aa00389b71");
        }

        const int EVENTCALLBACK = 0x00040000;
        int hr = -1;
        if (client3 != null)
        {
            int def, fund, min, max;
            if (client3.GetSharedModeEnginePeriod(fmt, out def, out fund, out min, out max) == 0)
            {
                hr = client3.InitializeSharedAudioStream(EVENTCALLBACK, min, fmt, IntPtr.Zero);
                if (hr == 0) { EnginePeriodMs = min * 1000.0 / Rate; Mode = "WASAPI низкая задержка"; }
            }
            if (hr != 0) { hr = client3.Initialize(0, EVENTCALLBACK, 0, 0, fmt, IntPtr.Zero); Mode = "WASAPI"; }
        }
        else { hr = client.Initialize(0, EVENTCALLBACK, 0, 0, fmt, IntPtr.Zero); Mode = "WASAPI"; }
        Marshal.ThrowExceptionForHR(hr);
        if (EnginePeriodMs == 0)
        {
            long dp, mp; if (client3 != null) client3.GetDevicePeriod(out dp, out mp); else client.GetDevicePeriod(out dp, out mp);
            EnginePeriodMs = dp / 10000.0;
        }

        Marshal.ThrowExceptionForHR(client3 != null ? client3.SetEventHandle(Event.SafeWaitHandle.DangerousGetHandle()) : client.SetEventHandle(Event.SafeWaitHandle.DangerousGetHandle()));
        var ciid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.GetService(ref ciid, out o) : client.GetService(ref ciid, out o));
        cap = (IAudioCaptureClient)o;
        Marshal.ThrowExceptionForHR(client3 != null ? client3.Start() : client.Start());
        return true;
    }

    // calls onData(samples, count, qpcSecondsOfFirstSample) for every captured packet (first channel only)
    public void Drain(Action<short[], int, double> onData)
    {
        while (true)
        {
            int next; if (cap.GetNextPacketSize(out next) != 0 || next == 0) return;
            IntPtr data; int frames, flags; long devPos, qpc;
            if (cap.GetBuffer(out data, out frames, out flags, out devPos, out qpc) != 0) return;
            if (conv.Length < frames) conv = new short[frames * 2];
            if ((flags & 2) != 0) Array.Clear(conv, 0, frames); // silent
            else if (IsFloat && Bits == 32)
                for (int i = 0; i < frames; i++) { float f = ReadFloat(data, i * BlockAlign); int v = (int)(f * 32767); conv[i] = (short)(v > 32767 ? 32767 : v < -32768 ? -32768 : v); }
            else if (Bits == 16)
                for (int i = 0; i < frames; i++) conv[i] = Marshal.ReadInt16(data, i * BlockAlign);
            else if (Bits == 24 || Bits == 32)
                for (int i = 0; i < frames; i++) conv[i] = Marshal.ReadInt16(data, i * BlockAlign + Bits / 8 - 2);
            cap.ReleaseBuffer(frames);
            onData(conv, frames, qpc / 1e7); // qpc is in 100 ns units
        }
    }
    static unsafe float ReadFloat(IntPtr p, int off) { return *(float*)((byte*)p + off); }

    public void Stop() { try { if (client3 != null) client3.Stop(); else client.Stop(); } catch { } }
}

// ======================= audio: MME (fallback) =======================
static class WaveIn
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WAVEINCAPS
    {
        public short wMid, wPid; public int vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public int dwFormats; public short wChannels, wReserved1;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct WAVEFORMATEX { public short wFormatTag, nChannels; public int nSamplesPerSec, nAvgBytesPerSec; public short nBlockAlign, wBitsPerSample, cbSize; }
    [StructLayout(LayoutKind.Sequential)]
    public struct WAVEHDR { public IntPtr lpData; public int dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public int dwFlags, dwLoops; public IntPtr lpNext, reserved; }

    [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveInGetDevCapsW")] public static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS c, int sz);
    [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, IntPtr id, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int sz);
    [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int sz);
    [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int sz);
    [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);
    public const int CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;

    public static string Name(int i)
    {
        var c = new WAVEINCAPS();
        waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(WAVEINCAPS)));
        return c.szPname ?? "";
    }
}

static class VJoy
{
    const string Dll = @"C:\Program Files\vJoy\x64\vJoyInterface.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool vJoyEnabled();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int GetVJDStatus(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool AcquireVJD(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void RelinquishVJD(uint id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisExist(uint id, uint axis);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMax(uint id, uint axis, ref int max);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMin(uint id, uint axis, ref int min);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool SetAxis(int value, uint id, uint axis);
    public const int STAT_OWN = 0, STAT_FREE = 1, STAT_BUSY = 2, STAT_MISS = 3;
}

class Program
{
    const uint DEV = 1;
    // CH1..CH8 -> X, Y, Z, Rx, Ry, Rz, Slider0, Slider1 (remap in the simulator if needed)
    static readonly uint[] AxisUsage = { 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37 };
    static readonly string[] AxisName = { "X", "Y", "Z", "Rx", "Ry", "Rz", "Sl0", "Sl1" };
    const int MAXCH = 8;

    // ================= tuning =================
    // (tuned with --sim: flick delay ~8 ms, slow-move delay ~11 ms, rest tremble ~0.4%)
    static double MinCutoffHz = 0.8;   // smoothing when the stick is still (lower = calmer)
    static double Beta = 0.03;         // how fast smoothing opens up when the stick moves (higher = snappier)
    static double DCutoffHz = 4.0;     // how quickly movement is detected
    static double DeadbandUs = 3;      // changes below this are ignored
    static double[] calCenter = new double[MAXCH]; // stick centers, us (measured by the calibration wizard)
    const double CenterZoneUs = 6;     // sticky center (+-0.6%)
    static double Predict = 1.0;       // 0 = no prediction (steps), 1 = extrapolate motion between frames
    static double MoveGateUsPerS = 400; // below this speed the stick counts as still (no prediction)
    // (tuned with --sim: no direction reversals while moving, flick 95% in ~4 ms, slow move ~3 ms behind)
    static double Converge = 0.3;      // how fast the axis catches up after a new frame (fraction of a frame)
    static double VelSmooth = 0.5;   // averaging of the predicted speed (0 = raw, 0.9 = very smooth)
    const int OutputHz = 1000;         // vJoy updates per second
    static bool IsCenterStick(int ch) { return ch == 0 || ch == 1 || ch == 3; } // CH1 roll, CH2 pitch, CH4 yaw
    // ==========================================

    static int rate;
    static double[] calMin = new double[MAXCH], calMax = new double[MAXCH];
    static OneEuro[] filt = new OneEuro[MAXCH];
    static double[] held = new double[MAXCH], lastGood = new double[MAXCH], pendingJump = new double[MAXCH];
    static int[] seen = new int[MAXCH];
    static Window[] jitter = NewWindows(), rawJitter = NewWindows();
    static Window[] NewWindows() { var w = new Window[MAXCH]; for (int i = 0; i < MAXCH; i++) w[i] = new Window(); return w; }
    static double[] outPct = new double[MAXCH], rawUs = new double[MAXCH];
    static int nCh = 0, goodFrames = 0, badFrames = 0, glitches = 0;
    static bool[] axisOk = new bool[MAXCH];
    static int[] axMin = new int[MAXCH], axMax = new int[MAXCH];
    static string calFile, audioMode = "";
    static DateTime lastFrame = DateTime.MinValue, lastStats = DateTime.MinValue;
    static double[] seenMinPct = { 9, 9, 9, 9, 9, 9, 9, 9 }, seenMaxPct = { -9, -9, -9, -9, -9, -9, -9, -9 };
    static double audioLatencyMs = -1;

    // ======================= startup =======================
    static volatile bool running = true;
    static volatile bool calDirty = false;
    public static volatile bool vjoyOk = false;
    public static volatile string vjoyState = "vJoy: проверка...";
    public static volatile string inputState = "Поиск входа...";

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        bool console = Array.IndexOf(args, "--sim") >= 0 || Array.IndexOf(args, "--test") >= 0;
        if (console) { AttachConsole(-1); try { Console.OutputEncoding = Encoding.UTF8; } catch { } }
        if (Array.IndexOf(args, "--sim") >= 0) return Sim.Run(args);
        calFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "calibration.txt");
        settingsFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
        LoadSettings();
        for (int i = 0; i < MAXCH; i++) { calMin[i] = 1000; calMax[i] = 2000; calCenter[i] = 1500; }
        if (Array.IndexOf(args, "--reset") >= 0) { try { File.Delete(calFile); } catch { } }
        LoadCal();

        var outThread = new Thread(() => OutputLoop(() => running)) { IsBackground = true, Priority = ThreadPriority.Highest };
        outThread.Start();

        if (Array.IndexOf(args, "--test") >= 0)
        {
            var eng = new Thread(Engine) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            eng.Start();
            Thread.Sleep(5000);
            Console.WriteLine(vjoyState + " | " + inputState + " | audio=" + audioMode + " good=" + goodFrames + " bad=" + badFrames + " glitches=" + glitches + " ch=" + nCh +
                string.Format(CultureInfo.InvariantCulture, " audioLatency={0:0.0}ms vjoyHz={1:0}", audioLatencyMs, outRate));
            for (int i = 0; i < nCh; i++) Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "CH{0} {1} {2:0.0}us -> {3:0.0}%", i + 1, AxisName[i], rawUs[i], outPct[i] * 100));
            running = false; eng.Join(500);
            return 0;
        }

        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        var engine = new Thread(Engine) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        engine.Start();
        System.Windows.Forms.Application.Run(new MainForm());
        running = false;
        engine.Join(1000);
        outThread.Join(300);
        return 0;
    }

    // ---- calibration wizard API ----
    public static volatile bool calibrating;              // while true, auto-expansion of the range is paused
    public static double RawUs(int i) { return lastGood[i]; } // latest unsmoothed pulse width of a channel, us
    public static void ApplyCalibration(double[] min, double[] max, double[] center, int n)
    {
        for (int i = 0; i < n && i < MAXCH; i++) { calMin[i] = min[i]; calMax[i] = max[i]; calCenter[i] = center[i]; }
        SaveCal();
    }

    // connects to vJoy; safe to call again later (e.g. after vJoy gets installed)
    static void TryVJoy()
    {
        try
        {
            if (!VJoy.vJoyEnabled()) { vjoyState = "vJoy выключен (откройте Configure vJoy)"; return; }
            int st = VJoy.GetVJDStatus(DEV);
            if (st == VJoy.STAT_BUSY) { vjoyState = "vJoy занят другой программой"; return; }
            if (st == VJoy.STAT_MISS) { vjoyState = "vJoy: устройство 1 не настроено"; return; }
            if (st != VJoy.STAT_OWN && !VJoy.AcquireVJD(DEV)) { vjoyState = "vJoy: не удалось подключиться"; return; }
            for (int i = 0; i < MAXCH; i++)
            {
                axisOk[i] = VJoy.GetVJDAxisExist(DEV, AxisUsage[i]);
                axMin[i] = 0; axMax[i] = 32767;
                if (axisOk[i]) { VJoy.GetVJDAxisMin(DEV, AxisUsage[i], ref axMin[i]); VJoy.GetVJDAxisMax(DEV, AxisUsage[i], ref axMax[i]); }
                lastSent[i] = -1;
            }
            vjoyOk = true; vjoyState = "vJoy: подключён";
        }
        catch (DllNotFoundException) { vjoyState = "vJoy не установлен"; }
        catch (Exception e) { vjoyState = "vJoy: ошибка " + e.Message; }
    }

    // ---- input selection (saved in settings.txt). null = auto: find the input that carries the remote's signal ----
    static string selectedId;                 // chosen input id, or null for auto
    static string autoFoundId;                // last input where auto mode found the remote
    static volatile bool restartAudio;
    public static volatile string currentInputName = "";
    static string settingsFile;

    public static List<WasapiCapture.Dev> Devices() { return WasapiCapture.ListDevices(); }
    public static string SelectedInput
    {
        get { return selectedId; }
        set { selectedId = value; SaveSettings(); restartAudio = true; }
    }

    static void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            foreach (var line in File.ReadAllLines(settingsFile))
            {
                int k = line.IndexOf('='); if (k < 0) continue;
                string key = line.Substring(0, k), val = line.Substring(k + 1);
                if (key == "input") selectedId = val == "auto" || val == "" ? null : val;
                if (key == "autoFound") autoFoundId = val == "" ? null : val;
            }
        }
        catch { }
    }
    static void SaveSettings()
    {
        try { File.WriteAllText(settingsFile, "input=" + (selectedId ?? "auto") + "\r\nautoFound=" + (autoFoundId ?? "") + "\r\n"); } catch { }
    }

    // audio + decoding loop. Manual: listens to the chosen input (waits for it to appear).
    // Auto: listens to each input for ~1.5 s and stays on the first one that carries PPM.
    static void Engine()
    {
        DateTime lastVJoyTry = DateTime.MinValue, lastSave = DateTime.Now;
        while (running)
        {
            restartAudio = false;
            if (!vjoyOk && (DateTime.Now - lastVJoyTry).TotalSeconds > 3) { TryVJoy(); lastVJoyTry = DateTime.Now; }

            var devs = WasapiCapture.ListDevices();
            var candidates = new List<WasapiCapture.Dev>();
            bool auto = selectedId == null;
            if (!auto)
            {
                foreach (var d in devs) if (d.Id == selectedId) candidates.Add(d);
                if (candidates.Count == 0)
                {
                    inputState = "Выбранный вход не подключён. Подключите его или выберите другой.";
                    currentInputName = "";
                    for (int k = 0; k < 20 && running && !restartAudio; k++) Thread.Sleep(100);
                    continue;
                }
            }
            else
            {
                foreach (var d in devs) if (d.Id == autoFoundId) candidates.Add(d);   // try the last good one first
                foreach (var d in devs) if (d.Id != autoFoundId) candidates.Add(d);
                if (candidates.Count == 0)
                {
                    inputState = "В системе нет ни одного микрофона или линейного входа.";
                    for (int k = 0; k < 20 && running && !restartAudio; k++) Thread.Sleep(100);
                    continue;
                }
            }

            foreach (var cand in candidates)
            {
                if (!running || restartAudio) break;
                WasapiCapture was = new WasapiCapture();
                try { if (!was.Open(cand.Id)) continue; }
                catch { continue; }
                rate = was.Rate;
                audioMode = string.Format(CultureInfo.InvariantCulture, "{0}, {1:0.#} мс", was.Mode, was.EnginePeriodMs);
                currentInputName = was.DeviceName;
                inputState = auto ? "Ищу пульт: проверяю «" + was.DeviceName + "»..." : "Вход: " + was.DeviceName;

                var dec = new Decoder(rate);
                int framesHere = 0;
                Action<short[], int, double> feed = (buf, cnt, tFirst) =>
                {
                    var frames = dec.Feed(buf, cnt);
                    double now = Clock.Elapsed.TotalSeconds;
                    if (tFirst > 0)
                    {
                        double lat = (QpcNow() - tFirst - cnt / (double)rate) * 1000;
                        if (lat > -5 && lat < 500) audioLatencyMs = audioLatencyMs < 0 ? lat : audioLatencyMs * 0.98 + lat * 0.02;
                    }
                    for (int f = 0; f < frames.Count; f++)
                    {
                        int before = goodFrames;
                        if (OnFrame(frames[f], now)) calDirty = true;
                        if (goodFrames > before) framesHere++;
                    }
                };

                DateTime opened = DateTime.Now, lastData = DateTime.Now;
                bool locked = !auto;
                try
                {
                    while (running && !restartAudio)
                    {
                        if (was.Event.WaitOne(50)) lastData = DateTime.Now;
                        was.Drain(feed);
                        if ((DateTime.Now - lastData).TotalSeconds > 2) throw new Exception("input lost");
                        if (!locked)
                        {
                            if (framesHere >= 15)
                            {
                                locked = true; autoFoundId = cand.Id; SaveSettings();
                                inputState = "Вход: " + was.DeviceName + " (найден автоматически)";
                            }
                            else if ((DateTime.Now - opened).TotalSeconds > 1.5) break; // no remote here, try the next input
                        }
                        if (!vjoyOk && (DateTime.Now - lastVJoyTry).TotalSeconds > 3) { TryVJoy(); lastVJoyTry = DateTime.Now; }
                        string flag = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dump.flag");
                        if (File.Exists(flag)) { try { File.Delete(flag); DumpTrace(); } catch { } }
                        if (calDirty && (DateTime.Now - lastSave).TotalSeconds > 5) { SaveCal(); calDirty = false; lastSave = DateTime.Now; }
                        if ((DateTime.Now - lastStats).TotalSeconds > 2) { SaveStats(); lastStats = DateTime.Now; }
                    }
                }
                catch { inputState = "Вход «" + was.DeviceName + "» пропал, переподключаюсь..."; }
                was.Stop();
                if (locked) break; // was on the right input: start over (reconnect / new selection)
            }
            if (auto && running && !restartAudio && !SignalAlive) inputState = "Ищу пульт на всех входах... Включите пульт и подключите кабель.";
            for (int k = 0; k < 3 && running && !restartAudio; k++) Thread.Sleep(100);
        }
        SaveCal();
        if (vjoyOk) try { VJoy.RelinquishVJD(DEV); } catch { }
    }

    // ---- data for the window ----
    public static bool SignalAlive { get { return (DateTime.Now - lastFrame).TotalMilliseconds < 300; } }
    public static int Channels { get { return nCh; } }
    public static double Shown(int i) { return shownP[i]; }
    public static double PpmHz { get { return 1.0 / frameDt; } }
    public static double VJoyHz { get { return outRate; } }
    public static double AudioLatency { get { return audioLatencyMs; } }
    public static string AudioMode { get { return audioMode; } }


    [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long v);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long v);
    static double QpcNow() { long c, f; QueryPerformanceCounter(out c); QueryPerformanceFrequency(out f); return (double)c / f; }

    // ---------------- output: 1000 Hz, motion prediction between PPM frames ----------------
    public static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static readonly object outLock = new object();
    static double[] curP = new double[MAXCH], velP = new double[MAXCH], shownP = new double[MAXCH];
    static double curT = -1, frameDt = 0.02, lastArrival = -1, lastRenderT = -1;
    static int[] lastSent = { -1, -1, -1, -1, -1, -1, -1, -1 };
    static double outRate;

    [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
    [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);

    // ---- "black box": last 60 s of output at 1 kHz plus raw frame values; dumped to trace.csv on 'D' or dump.flag ----
    const int TRACE = 60000;
    static double[] trT = new double[TRACE]; static float[,] trOut = new float[TRACE, MAXCH], trRaw = new float[TRACE, MAXCH];
    static int trPos, trCount;
    static double[] lastRawFrame = new double[MAXCH];
    static void TraceAdd(double now)
    {
        lock (outLock)
        {
            trT[trPos] = now;
            for (int i = 0; i < MAXCH; i++) { trOut[trPos, i] = (float)shownP[i]; trRaw[trPos, i] = (float)lastRawFrame[i]; }
            trPos = (trPos + 1) % TRACE; if (trCount < TRACE) trCount++;
        }
    }
    static void DumpTrace()
    {
        var sb = new StringBuilder("t_ms");
        for (int i = 0; i < nCh; i++) sb.Append(",out" + (i + 1) + ",raw" + (i + 1));
        sb.AppendLine();
        lock (outLock)
        {
            int start = (trPos - trCount + TRACE) % TRACE;
            double t0 = trT[start];
            for (int k = 0; k < trCount; k++)
            {
                int j = (start + k) % TRACE;
                sb.Append(((trT[j] - t0) * 1000).ToString("0.0", CultureInfo.InvariantCulture));
                for (int i = 0; i < nCh; i++) sb.Append(',').Append((trOut[j, i] * 100).ToString("0.000", CultureInfo.InvariantCulture)).Append(',').Append(trRaw[j, i].ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine();
            }
        }
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "trace.csv"), sb.ToString());
    }

    // value shown at time 'now': last frame + predicted motion since it arrived, lightly smoothed
    // Continuous path: after each frame the axis moves in a straight line from where it is now
    // to where the stick will be at the next frame. No overshoot-and-snap-back, so no 50 Hz "saw".
    static double[] segFrom = new double[MAXCH], rawP = new double[MAXCH], holdP = new double[MAXCH];
    static int[] lastDir = new int[MAXCH];
    static double Lead = 0.5;          // how far past the last measured stick position prediction may go (in frames of motion)
    const double BackTol = 0.004;     // 0.4%: raw noise allowed when deciding "the stick is still ahead"
    public static void Render(double now)
    {
        lock (outLock)
        {
            lastRenderT = now;
            double since = curT < 0 ? frameDt : now - curT;
            if (since < 0) since = 0; if (since > frameDt) since = frameDt;
            // two straight pieces: catch up to the predicted point in Converge*frame, then keep the stick's speed
            double tc = frameDt * Converge;
            for (int i = 0; i < nCh; i++)
            {
                if (holdP[i] == holdP[i]) { shownP[i] = holdP[i]; continue; } // holding (see OnFrame)
                double v = velP[i] * Predict;
                double pc = curP[i] + v * tc;                      // predicted point at the end of the catch-up
                double p = since <= tc ? segFrom[i] + (pc - segFrom[i]) * (since / tc)
                                       : pc + v * (since - tc);
                // never move against the stick's direction (this is what looked like noise)
                if (v > 0 && p < segFrom[i]) p = segFrom[i];
                if (v < 0 && p > segFrom[i]) p = segFrom[i];
                // never run far ahead of where the stick really is (limits overshoot when it stops)
                double bound = rawP[i] + v * since * Lead;
                if (v > 0) p = Math.Min(p, Math.Max(bound, segFrom[i]));
                if (v < 0) p = Math.Max(p, Math.Min(bound, segFrom[i]));
                if (p < 0) p = 0; if (p > 1) p = 1;
                shownP[i] = p;
            }
        }
    }

    static void OutputLoop(Func<bool> running)
    {
        timeBeginPeriod(1);
        double period = 1.0 / OutputHz, nextT = Clock.Elapsed.TotalSeconds;
        int ticks = 0; double rateT0 = nextT;
        try
        {
            while (running())
            {
                double now = Clock.Elapsed.TotalSeconds;
                if (now < nextT) { if (nextT - now > 0.0012) Thread.Sleep(1); else Thread.SpinWait(100); continue; }
                nextT += period;
                if (now - nextT > 0.05) nextT = now + period;
                Render(now);
                TraceAdd(now);
                if (vjoyOk)
                {
                    for (int i = 0; i < nCh; i++)
                    {
                        if (!axisOk[i]) continue;
                        int v = axMin[i] + (int)Math.Round(shownP[i] * (axMax[i] - axMin[i]));
                        if (v != lastSent[i])
                        {
                            if (!VJoy.SetAxis(v, DEV, AxisUsage[i])) { vjoyOk = false; vjoyState = "vJoy отключился, переподключаюсь..."; break; }
                            lastSent[i] = v;
                        }
                    }
                }
                ticks++;
                if (now - rateT0 >= 1) { outRate = ticks / (now - rateT0); ticks = 0; rateT0 = now; }
            }
        }
        finally { timeEndPeriod(1); }
    }

    // a complete PPM frame arrived at time 'arrival' (seconds on Clock). Returns true if calibration changed.
    public static bool OnFrame(double[] fr, double arrival)
    {
        if (fr.Length < 4 || fr.Length > 12) { badFrames++; return false; }
        for (int i = 0; i < fr.Length; i++) if (fr[i] < 700 || fr[i] > 2300) { badFrames++; return false; }
        goodFrames++;
        lastFrame = DateTime.Now;
        int n = Math.Min(fr.Length, MAXCH);
        bool changed = false;
        var newP = new double[n]; var newV = new double[n]; var newRaw = new double[n];
        for (int i = 0; i < n; i++)
        {
            double us = fr[i];
            lastRawFrame[i] = us;
            // glitch guard without delay: a jump bigger than a hand can do in 20 ms must be confirmed by the next frame
            if (seen[i] > 0 && Math.Abs(us - lastGood[i]) > 450)
            {
                if (pendingJump[i] != 0 && Math.Abs(us - pendingJump[i]) < 150) pendingJump[i] = 0; // confirmed (switch flip)
                else { pendingJump[i] = us; glitches++; us = lastGood[i]; }
            }
            else pendingJump[i] = 0;
            lastGood[i] = us;
            if (seen[i] < 1000) seen[i]++;
            if (seen[i] > 10 && !calibrating)
            {
                if (us < calMin[i] - 1) { calMin[i] = us; changed = true; }
                if (us > calMax[i] + 1) { calMax[i] = us; changed = true; }
            }
            rawJitter[i].Add(us / 1000.0);
            if (filt[i] == null) filt[i] = new OneEuro(MinCutoffHz, Beta, DCutoffHz);
            double sm = filt[i].Filter(us, 0.02);
            if (Math.Abs(sm - held[i]) > DeadbandUs || held[i] == 0) held[i] = sm;
            us = held[i];
            rawUs[i] = us;
            // speed for prediction: smoothed, and only when the stick clearly moves (noise never predicts)
            double spd = filt[i].Speed;
            // soft gate: prediction fades in between 0.6x and 1.5x of the gate speed (no on/off flicker)
            double g = (Math.Abs(spd) - MoveGateUsPerS * 0.6) / (MoveGateUsPerS * 0.9);
            if (g < 0) g = 0; if (g > 1) g = 1;
            newV[i] = spd * g / Math.Max(1, calMax[i] - calMin[i]);
            newP[i] = ToPct(i, us);
            newRaw[i] = ToPct(i, lastGood[i]);   // where the stick really is right now (unsmoothed)
            outPct[i] = newP[i];
            jitter[i].Add(newP[i]);
            if (newP[i] < seenMinPct[i]) seenMinPct[i] = newP[i];
            if (newP[i] > seenMaxPct[i]) seenMaxPct[i] = newP[i];
        }
        lock (outLock)
        {
            if (lastArrival > 0) { double dt = arrival - lastArrival; if (dt > 0.008 && dt < 0.05) frameDt = frameDt * 0.9 + dt * 0.1; }
            lastArrival = arrival;
            for (int i = 0; i < n; i++)
            {
                bool fresh = curT < 0 || i >= nCh;
                // speed from consecutive smoothed positions, lightly averaged; zero when the stick is still
                double v = fresh ? 0 : (newP[i] - curP[i]) / frameDt;
                velP[i] = fresh ? 0 : velP[i] * VelSmooth + v * (1 - VelSmooth);
                if (newV[i] == 0) velP[i] = 0;
                if (velP[i] > 1e-4) lastDir[i] = 1; else if (velP[i] < -1e-4) lastDir[i] = -1;
                segFrom[i] = fresh ? newP[i] : shownP[i];
                rawP[i] = newRaw[i];
                // no step backwards while the real stick is still ahead of (or at) the output:
                // hold here and let the smoothed value catch up instead of wobbling back and forth
                double from = segFrom[i];
                holdP[i] = double.NaN;
                if (!fresh && lastDir[i] > 0 && newP[i] < from && rawP[i] >= from - BackTol) holdP[i] = from;
                if (!fresh && lastDir[i] < 0 && newP[i] > from && rawP[i] <= from + BackTol) holdP[i] = from;
                if (holdP[i] != holdP[i] && newV[i] == 0) lastDir[i] = 0;
                if (fresh) shownP[i] = newP[i];
                curP[i] = newP[i];
            }
            nCh = n;
            curT = arrival;
        }
        return changed;
    }

    static double ToPct(int i, double us)
    {
        double margin = rate > 0 ? 1.5 * 1e6 / rate + 5 : 36;
        double lo = calMin[i] + margin, hi = calMax[i] - margin, p;
        if (IsCenterStick(i))
        {
            double Center = calCenter[i], d = us - Center;
            if (Math.Abs(d) <= CenterZoneUs) p = 0.5;
            else if (d > 0) p = 0.5 + 0.5 * (d - CenterZoneUs) / (hi - Center - CenterZoneUs);
            else p = 0.5 + 0.5 * (d + CenterZoneUs) / (Center - lo - CenterZoneUs);
        }
        else p = (us - lo) / (hi - lo);
        return p < 0 ? 0 : p > 1 ? 1 : p;
    }


    static void SaveStats()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(DateTime.Now.ToString("HH:mm:ss") + " audio=" + audioMode + " frames=" + goodFrames + " errors=" + badFrames + " glitches=" + glitches +
                string.Format(CultureInfo.InvariantCulture, " ppmHz={0:0.0} vjoyHz={1:0} audioLatency={2:0.0}ms", 1.0 / frameDt, outRate, audioLatencyMs));
            for (int i = 0; i < nCh; i++)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "CH{0} {1}: out {2:0.0}%..{3:0.0}%  now {4:0.00}%  tremble(2s) raw {5:0.00}% -> smooth {6:0.00}%",
                    i + 1, AxisName[i], seenMinPct[i] * 100, seenMaxPct[i] * 100, outPct[i] * 100, rawJitter[i].PeakToPeak() * 100, jitter[i].PeakToPeak() * 100));
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stats.txt"), sb.ToString());
        }
        catch { }
    }

    static void LoadCal()
    {
        try
        {
            if (!File.Exists(calFile)) return;
            foreach (var line in File.ReadAllLines(calFile))
            {
                var p = line.Split(' ');
                if (p.Length != 3 && p.Length != 4) continue;
                int i = int.Parse(p[0]);
                if (i < 0 || i >= MAXCH) continue;
                calMin[i] = double.Parse(p[1], CultureInfo.InvariantCulture);
                calMax[i] = double.Parse(p[2], CultureInfo.InvariantCulture);
                if (p.Length == 4) calCenter[i] = double.Parse(p[3], CultureInfo.InvariantCulture);
            }
        }
        catch { }
    }

    static void SaveCal()
    {
        try
        {
            var sb = new StringBuilder();
            for (int i = 0; i < MAXCH; i++) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0} {2:0.0} {3:0.0}", i, calMin[i], calMax[i], calCenter[i]));
            File.WriteAllText(calFile, sb.ToString());
        }
        catch { }
    }


    // ---------------- simulation: measures delay and stillness of the filter chain offline ----------------
    static class Sim
    {
        public static int Run(string[] args)
        {
            var inv = CultureInfo.InvariantCulture;
            int si = Array.IndexOf(args, "--sim");
            if (args.Length > si + 4)
            {
                MinCutoffHz = double.Parse(args[si + 1], inv); Beta = double.Parse(args[si + 2], inv);
                DCutoffHz = double.Parse(args[si + 3], inv); Predict = double.Parse(args[si + 4], inv);
                if (args.Length > si + 5) MoveGateUsPerS = double.Parse(args[si + 5], inv);
                if (args.Length > si + 6) DeadbandUs = double.Parse(args[si + 6], inv);
                if (args.Length > si + 7) VelSmooth = double.Parse(args[si + 7], inv);
                if (args.Length > si + 8) Converge = double.Parse(args[si + 8], inv);
                if (args.Length > si + 9) Lead = double.Parse(args[si + 9], inv);
            }
            rate = 48000;
            for (int i = 0; i < MAXCH; i++) { calMin[i] = 1000; calMax[i] = 2000; }
            var rnd = new Random(1);
            Func<double> noise = () => { double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble(); return 2.0 * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2); }; // sigma 2 us

            // input: CH1 rest 3 s, fast flick to 2000 over 60 ms, hold, slow move back over 1 s, rest
            Func<double, double> input = t =>
            {
                if (t < 3) return 1650;                       // held off-center (no sticky zone helps here)
                if (t < 3.06) return 1650 + 350 * (t - 3) / 0.06;
                if (t < 4) return 2000;
                if (t < 5) return 2000 - 500 * (t - 4);
                return 1500;
            };
            var outT = new List<double>(); var outV = new List<double>(); var inV = new List<double>();
            double restMin = 9, restMax = -9;
            const double latency = 0.0; // only the processing chain is measured here
            for (int ms = 0; ms < 7000; ms++)
            {
                double t = ms / 1000.0;
                if (ms % 20 == 0) OnFrame(new[] { input(t) + noise(), 1500 + noise(), 1000 + noise(), 1500 + noise(), 2000 + noise(), 2000 + noise() }, t + latency);
                Render(t);
                outT.Add(t); outV.Add(shownP[0]); inV.Add(ToPct(0, input(t)));
                if (t > 1 && t < 3) { restMin = Math.Min(restMin, shownP[0]); restMax = Math.Max(restMax, shownP[0]); }
            }
            Func<double, double, double, double> cross = (from, level, dir) =>
            {
                for (int k = 0; k < outT.Count; k++) if (outT[k] >= from && (dir > 0 ? outV[k] >= level : outV[k] <= level)) return outT[k];
                return double.NaN;
            };
            Func<double, double, double, double> crossIn = (from, level, dir) =>
            {
                for (int k = 0; k < outT.Count; k++) if (outT[k] >= from && (dir > 0 ? inV[k] >= level : inV[k] <= level)) return outT[k];
                return double.NaN;
            };
            double flick50 = (cross(3, 0.75, 1) - crossIn(3, 0.75, 1)) * 1000;
            double flick90 = (cross(3, 0.95, 1) - crossIn(3, 0.95, 1)) * 1000;
            double slow50 = (cross(4, 0.75, -1) - crossIn(4, 0.75, -1)) * 1000;
            double overshoot = 0; for (int k = 0; k < outT.Count; k++) if (outT[k] > 5) overshoot = Math.Max(overshoot, Math.Abs(outV[k] - 0.5));
            double maxStep = 0; for (int k = 1; k < outV.Count; k++) maxStep = Math.Max(maxStep, Math.Abs(outV[k] - outV[k - 1]));
            // "saw" during the slow steady move (4.1..4.9 s): direction reversals and deviation from a straight line
            int rev = 0, last = 0; double sawMax = 0;
            for (int k = 1; k < outT.Count; k++)
            {
                if (outT[k] < 4.15 || outT[k] > 4.9) continue;
                double d = outV[k] - outV[k - 1];
                if (Math.Abs(d) > 1e-6) { int sg = Math.Sign(d); if (last != 0 && sg != last) rev++; last = sg; }
                sawMax = Math.Max(sawMax, Math.Abs(outV[k] - (inV[k] + 0.5 * (outT[k] - 4.15) * 0))); // placeholder, replaced below
            }
            // deviation from best-fit line over the window
            double sx = 0, sy = 0, sxx = 0, sxy = 0; int cntW = 0;
            for (int k = 0; k < outT.Count; k++) if (outT[k] >= 4.15 && outT[k] <= 4.9) { sx += outT[k]; sy += outV[k]; sxx += outT[k] * outT[k]; sxy += outT[k] * outV[k]; cntW++; }
            double slope = (cntW * sxy - sx * sy) / (cntW * sxx - sx * sx), icpt = (sy - slope * sx) / cntW;
            sawMax = 0; for (int k = 0; k < outT.Count; k++) if (outT[k] >= 4.15 && outT[k] <= 4.9) sawMax = Math.Max(sawMax, Math.Abs(outV[k] - (icpt + slope * outT[k])));
            int allRev = 0; int lsg = 0;
            for (int k = 1; k < outV.Count; k++) { double d = outV[k] - outV[k - 1]; if (Math.Abs(d) > 1e-4) { int sg = Math.Sign(d); if (lsg != 0 && sg != lsg) allRev++; lsg = sg; } }
            Console.Write(string.Format(inv, "[slow move: reversals {0}, wobble {1:0.00}%; whole run reversals {2} (input has 2)] ", rev, sawMax * 100, allRev));
            Console.Write(string.Format(inv, "lead={4} conv={2} vs={3} gate={0} db={1} ", MoveGateUsPerS, DeadbandUs, Converge, VelSmooth, Lead));
            Console.WriteLine(string.Format(inv, "minCut={0} beta={1} dCut={2} predict={3}:  rest tremble {4:0.00}%  flick delay(half) {5:0.0} ms  flick delay(95%) {6:0.0} ms  slow-move delay {7:0.0} ms  overshoot after stop {8:0.00}%  max step/ms {9:0.00}%",
                MinCutoffHz, Beta, DCutoffHz, Predict, (restMax - restMin) * 100, flick50, flick90, slow50, overshoot * 100, maxStep * 100));
            return 0;
        }
    }
}

// One Euro filter (Casiez et al.): adaptive low-pass, cutoff rises with speed.
class OneEuro
{
    readonly double minCutoff, beta, dCutoff;
    double x = double.NaN, dx;
    public double Speed { get { return dx; } } // smoothed speed, units per second
    public OneEuro(double minCutoff, double beta, double dCutoff) { this.minCutoff = minCutoff; this.beta = beta; this.dCutoff = dCutoff; }
    static double Alpha(double cutoff, double dt) { double tau = 1.0 / (2 * Math.PI * cutoff); return 1.0 / (1.0 + tau / dt); }
    public double Filter(double v, double dt)
    {
        if (double.IsNaN(x)) { x = v; dx = 0; return v; }
        double d = (v - x) / dt;
        dx += Alpha(dCutoff, dt) * (d - dx);
        double cutoff = minCutoff + beta * Math.Abs(dx);
        x += Alpha(cutoff, dt) * (v - x);
        return x;
    }
}

// last ~2 s of values, for measuring how much an axis trembles
class Window
{
    readonly double[] buf = new double[100]; int n, pos;
    public void Add(double v) { buf[pos] = v; pos = (pos + 1) % buf.Length; if (n < buf.Length) n++; }
    public double PeakToPeak() { if (n == 0) return 0; double lo = 9, hi = -9; for (int i = 0; i < n; i++) { if (buf[i] < lo) lo = buf[i]; if (buf[i] > hi) hi = buf[i]; } return hi - lo; }
}

// PPM decoder: adaptive threshold with hysteresis, sub-sample edge timing,
// channel = time between consecutive rising edges, sync gap > 3 ms.
// A frame is returned as soon as its last channel is complete (no waiting for the sync gap).
class Decoder
{
    readonly int rate;
    double hi = 1, lo = -1;
    bool state;
    long n;
    double lastEdge = -1;
    short prev;
    List<double> cur = new List<double>();
    bool synced, emitted;
    readonly double[] ring = new double[8]; // last samples, for exact edge timing
    int expected = 0, expectedVotes = 0, lastCount = 0;
    public int Level { get { return (int)(hi - lo); } }

    public Decoder(int rate) { this.rate = rate; }

    public List<double[]> Feed(short[] s, int count)
    {
        var frames = new List<double[]>();
        double rel = 1.0 / (rate * 0.5);
        for (int i = 0; i < count; i++, n++)
        {
            double x = s[i];
            if (x > hi) hi = x; else hi -= (hi - lo) * rel;
            if (x < lo) lo = x; else lo += (hi - lo) * rel;
            double mid = (hi + lo) / 2, hyst = (hi - lo) * 0.15;
            ring[(int)(n & 7)] = x;
            if ((hi - lo) < 2000) { prev = s[i]; continue; }
            if (!state && x > mid + hyst)
            {
                state = true;
                // the edge may span several samples: walk back to the samples that straddle the mid level
                double t = n;
                for (int b = 0; b < 6 && n - b - 1 >= 0; b++)
                {
                    double a1 = ring[(int)((n - b - 1) & 7)], a2 = ring[(int)((n - b) & 7)];
                    if (a1 <= mid && a2 > mid) { t = n - b - 1 + (mid - a1) / (a2 - a1); break; }
                }
                if (lastEdge >= 0)
                {
                    double us = (t - lastEdge) * 1e6 / rate;
                    if (us > 3000)
                    {
                        // sync gap: learn how many channels a frame has
                        if (synced && cur.Count > 0)
                        {
                            if (cur.Count == lastCount) { if (expectedVotes < 10) expectedVotes++; } else expectedVotes = 0;
                            lastCount = cur.Count;
                            if (expectedVotes >= 3) expected = cur.Count;
                            if (!emitted) frames.Add(cur.ToArray()); // channel count unknown/changed: emit at sync
                        }
                        cur.Clear(); synced = true; emitted = false;
                    }
                    else if (synced)
                    {
                        cur.Add(us);
                        if (expected > 0 && cur.Count == expected && !emitted) { frames.Add(cur.ToArray()); emitted = true; }
                    }
                    if (cur.Count > 16) { cur.Clear(); synced = false; }
                }
                lastEdge = t;
            }
            else if (state && x < mid - hyst) state = false;
            prev = s[i];
        }
        return frames;
    }
}
