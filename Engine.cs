// FlySky FPV - turns a FlySky FS-i6 (or any PPM trainer port) into a game controller.
// The trainer port's PPM signal is fed into any audio input; this program decodes it and
// drives vJoy device 1 with full 0..100% travel on every axis.
//
// Files: Engine.cs (startup, processing, output), Audio.cs (WASAPI capture), Ppm.cs (decoder, filters),
//        VJoy.cs (driver interface), MainForm.cs + D2D.cs (main window, Direct2D), CalibForm.cs + Theme.cs (calibration wizard),
//        AxesForm.cs (axis mapping: channel, invert, dead zone, expo).
// Build: build.ps1   (csc from .NET Framework 4, C# 5)
// Flags: --test (5 s console check), --sim (filter simulation), --debug (stats.txt + trace black box), --reset
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;


class Program
{
    const uint DEV = 1;
    // CH1..CH8 -> X, Y, Z, Rx, Ry, Rz, Slider0, Slider1 (remap in the simulator if needed)
    static readonly uint[] AxisUsage = { 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37 };
    static readonly string[] AxisName = { "X", "Y", "Z", "Rx", "Ry", "Rz", "Sl0", "Sl1" };
    const int MAXCH = 8;

    // ================= tuning =================
    // (tuned with --sim: flick delay ~8 ms, slow-move delay ~11 ms, rest tremble ~0.4%)
    static double MinCutoffHz = 1.5;   // smoothing when the stick is still (lower = calmer)
    static double Beta = 0.15;         // how fast smoothing opens up when the stick moves (higher = snappier)
    static double DCutoffHz = 4.0;     // how quickly movement is detected
    static double DeadbandUs = 3;      // changes below this are ignored
    static double[] calCenter = new double[MAXCH]; // stick centers, us (measured by the calibration wizard)
    const double CenterZoneUs = 6;     // sticky center (+-0.6%)
    static double Predict = 0.5;       // 0 = no prediction (steps), 1 = extrapolate motion between frames
    static double MoveGateUsPerS = 400; // below this speed the stick counts as still (no prediction)
    // (tuned with --sim: no direction reversals while moving, flick 95% in ~4 ms, slow move ~3 ms behind)
    static double Converge = 0.2;      // how fast the axis catches up after a new frame (fraction of a frame)
    static double VelSmooth = 0.5;   // averaging of the predicted speed (0 = raw, 0.9 = very smooth)
    const int OutputHz = 1000;         // vJoy updates per second
    static bool IsCenterStick(int ch) { return ch == 0 || ch == 1 || ch == 3; } // CH1 roll, CH2 pitch, CH4 yaw
    // ==========================================

    static int rate;
    static double[] calMin = new double[MAXCH], calMax = new double[MAXCH];
    static OneEuro[] filt = new OneEuro[MAXCH];
    static double[] held = new double[MAXCH], lastGood = new double[MAXCH], pendingJump = new double[MAXCH];
    static int[] seen = new int[MAXCH];
    static JitterWindow[] jitter = NewWindows(), rawJitter = NewWindows();
    static JitterWindow[] NewWindows() { var w = new JitterWindow[MAXCH]; for (int i = 0; i < MAXCH; i++) w[i] = new JitterWindow(); return w; }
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
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    public const string AppName = "FlySky FPV";
    public static string Version { get { var v = typeof(Program).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; } }
    public static bool Debug;
    // settings and calibration live in %APPDATA%\FlySky FPV, so the program itself can sit anywhere (even read-only)
    public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    [STAThread]
    static int Main(string[] args)
    {
        bool console = Array.IndexOf(args, "--sim") >= 0 || Array.IndexOf(args, "--test") >= 0;
        if (console) { AttachConsole(-1); try { Console.OutputEncoding = Encoding.UTF8; } catch { } }
        if (Array.IndexOf(args, "--sim") >= 0) return Sim.Run(args);
        if (Array.IndexOf(args, "--brand") >= 0) return Brand.Apply();
        if (Array.IndexOf(args, "--remove-vjoy") >= 0) return Brand.RemoveVJoy();
        if (Array.IndexOf(args, "--uninstall") >= 0) return Brand.Uninstall(Array.IndexOf(args, "--quiet") >= 0);
        Brand.SetUserName();        Debug = Array.IndexOf(args, "--debug") >= 0;

        // only one copy may run (two would fight over vJoy): bring the running one to the front instead
        bool first;
        var mutex = new Mutex(true, "FlySkyFPV.SingleInstance", out first);
        if (!first && !console)
        {
            IntPtr w = FindWindow(null, AppName);
            // the window may be hidden in the tray: ask the running copy to show itself
            if (w != IntPtr.Zero) { AllowSetForegroundWindow(-1); PostMessage(w, MainForm.WM_SHOWME, IntPtr.Zero, IntPtr.Zero); }
            return 0;
        }

        try { Directory.CreateDirectory(DataDir); } catch { }
        calFile = Path.Combine(DataDir, "calibration.txt");
        settingsFile = Path.Combine(DataDir, "settings.txt");
        // one-time move of files that older versions kept next to the exe
        foreach (var name in new[] { "calibration.txt", "settings.txt" })
        {
            string old = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name), now = Path.Combine(DataDir, name);
            try { if (File.Exists(old) && !File.Exists(now)) File.Move(old, now); } catch { }
        }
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

        try { SetProcessDPIAware(); } catch { }   // sharp at 125%/150% (the window scales itself)
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.CatchException);
        System.Windows.Forms.Application.ThreadException += (s, e) => Crash(e.Exception, true);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception, false);
        var engine = new Thread(() => { try { Engine(); } catch (Exception ex) { Crash(ex, false); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        engine.Start();
        System.Windows.Forms.Application.Run(new MainForm());   // drawn by the graphics card (Direct2D)
        running = false;
        engine.Join(1000);
        outThread.Join(300);
        GC.KeepAlive(mutex);
        return 0;
    }

    // writes error.log in the data folder and tells the user where it is
    static void Crash(Exception ex, bool canContinue)
    {
        string log = Path.Combine(DataDir, "error.log");
        try { File.AppendAllText(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  v" + Version + "\r\n" + ex + "\r\n\r\n"); } catch { }
        try
        {
            System.Windows.Forms.MessageBox.Show("Произошла ошибка: " + (ex != null ? ex.Message : "?") + "\n\nПодробности записаны в:\n" + log +
                (canContinue ? "\n\nПрограмма продолжит работу." : ""), AppName, System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
        catch { }
    }

    // writes a file safely: a crash or power loss mid-write never leaves a half-written file
    static void SafeWrite(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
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

    // ---- input selection (saved in settings.txt). null = nothing chosen yet ----
    static string selectedId;
    static volatile bool restartAudio;
    public static volatile string currentInputName = "", currentInputId = "";
    public static volatile bool inputOpen;    // the chosen input is open and being listened to
    static string settingsFile;
    // window placement and options, remembered between runs
    public static string WindowBounds = "";
    public static bool AlwaysOnTop;
    public static bool WizardDone;     // the first-run wizard was shown (or the program was set up before it existed)
    public static bool TrayTipShown;   // the "I'm in the tray now" hint was shown once

    // ---- axes (like a game's "controls" screen): which channel drives each vJoy axis, invert, deadzone, expo ----
    public class AxisCfg
    {
        public int Src;        // channel 0..7, -1 = off (axis stays centered)
        public bool Inv;
        public double Dz;      // 0..0.3: dead zone around center (sticks) or at the bottom (throttle)
        public double Expo;    // 0..1: softer around center, full travel kept
        public AxisCfg Clone() { return (AxisCfg)MemberwiseClone(); }
    }
    public static readonly string[] AxisNames = AxisName;
    static volatile AxisCfg[] axisCfg = DefaultAxes();
    public static AxisCfg[] DefaultAxes() { var a = new AxisCfg[MAXCH]; for (int i = 0; i < MAXCH; i++) a[i] = new AxisCfg { Src = i }; return a; }
    public static AxisCfg[] Axes
    {
        get { var c = axisCfg; var r = new AxisCfg[MAXCH]; for (int i = 0; i < MAXCH; i++) r[i] = c[i].Clone(); return r; }
        set { var r = new AxisCfg[MAXCH]; for (int i = 0; i < MAXCH; i++) r[i] = value[i].Clone(); axisCfg = r; }
    }
    public static bool CenteredChannel(int ch) { return IsCenterStick(ch); }
    public static bool AxisExists(int a) { return vjoyOk && axisOk[a]; }
    // channel position 0..1 -> axis position 0..1
    public static double Curve(AxisCfg c, double p)
    {
        if (IsCenterStick(c.Src))
        {
            double d = 2 * p - 1, ad = Math.Abs(d);
            ad = ad <= c.Dz ? 0 : (ad - c.Dz) / (1 - c.Dz);
            ad = ad * (1 - c.Expo) + ad * ad * ad * c.Expo;
            p = 0.5 + 0.5 * Math.Sign(d) * ad;
        }
        else
        {
            p = p <= c.Dz ? 0 : (p - c.Dz) / (1 - c.Dz);
            double d = 2 * p - 1;
            p = 0.5 + 0.5 * (d * (1 - c.Expo) + d * d * d * c.Expo);
        }
        if (c.Inv) p = 1 - p;
        return p < 0 ? 0 : p > 1 ? 1 : p;
    }
    public static double AxisOut(int a)
    {
        var c = axisCfg[a];
        if (c.Src < 0 || c.Src >= nCh) return 0.5;
        return Curve(c, shownP[c.Src]);
    }
    static string AxesToText()
    {
        var sb = new StringBuilder(); var c = axisCfg;
        for (int i = 0; i < MAXCH; i++)
            sb.Append(string.Format(CultureInfo.InvariantCulture, "axis{0}={1};{2};{3:0.###};{4:0.###}\r\n", i, c[i].Src, c[i].Inv ? 1 : 0, c[i].Dz, c[i].Expo));
        return sb.ToString();
    }
    static void AxisFromText(string key, string val)
    {
        int i; if (!int.TryParse(key.Substring(4), out i) || i < 0 || i >= MAXCH) return;
        var p = val.Split(';'); if (p.Length < 4) return;
        var c = new AxisCfg(); double d;
        if (!int.TryParse(p[0], out c.Src) || c.Src < -1 || c.Src >= MAXCH) return;
        c.Inv = p[1] == "1";
        if (double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.Dz = Math.Max(0, Math.Min(0.3, d));
        if (double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.Expo = Math.Max(0, Math.Min(1, d));
        var all = axisCfg; all[i] = c;
    }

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
            string autoFound = null; bool wasAuto = false;
            string[] lines = null;
            for (int attempt = 0; attempt < 10 && lines == null; attempt++)   // the file may be briefly busy (antivirus, a closing copy)
                try { lines = File.ReadAllLines(settingsFile); } catch (IOException) { Thread.Sleep(50); }
            if (lines == null) return;
            foreach (var line in lines)
            {
                int k = line.IndexOf('='); if (k < 0) continue;
                string key = line.Substring(0, k).Trim(), val = line.Substring(k + 1).Trim();
                if (key == "input") { if (val == "auto") wasAuto = true; else selectedId = val == "" ? null : val; }
                if (key == "autoFound") autoFound = val == "" ? null : val;   // from the older "Auto" mode
                if (key == "window") WindowBounds = val;
                if (key == "topmost") AlwaysOnTop = val == "1";
                if (key.StartsWith("axis")) AxisFromText(key, val);
                if (key == "traytip") TrayTipShown = val == "1";
                if (key == "wizard") WizardDone = val == "1";
            }
            if (selectedId != null) WizardDone = true;   // already set up before the wizard existed
            if (wasAuto && selectedId == null && autoFound != null) { selectedId = autoFound; SaveSettings(); }
        }
        catch { }
    }
    public static void SaveSettings()
    {
        try
        {
            SafeWrite(settingsFile, "input=" + (selectedId ?? "") + "\r\nwindow=" + WindowBounds + "\r\ntopmost=" + (AlwaysOnTop ? "1" : "0") + "\r\ntraytip=" + (TrayTipShown ? "1" : "0") + "\r\nwizard=" + (WizardDone ? "1" : "0") + "\r\n" + AxesToText());
        }
        catch { }
    }

    // audio + decoding loop: listens to the chosen input, waits for it to appear, reconnects if it disappears
    static void Engine()
    {
        DateTime lastVJoyTry = DateTime.MinValue, lastSave = DateTime.Now;
        while (running)
        {
            restartAudio = false;
            inputOpen = false;
            if (!vjoyOk && (DateTime.Now - lastVJoyTry).TotalSeconds > 3) { TryVJoy(); lastVJoyTry = DateTime.Now; }

            WasapiCapture.Dev chosen = null;
            if (selectedId != null) foreach (var d in WasapiCapture.ListDevices()) if (d.Id == selectedId) chosen = d;
            if (chosen == null)
            {
                inputState = selectedId == null ? "Выберите внизу вход, к которому подключён кабель от пульта."
                                                 : "Выбранный вход не подключён. Подключите его или выберите другой.";
                currentInputName = "";
                for (int k = 0; k < 10 && running && !restartAudio; k++) Thread.Sleep(100);
                continue;
            }

            var was = new WasapiCapture();
            try { if (!was.Open(chosen.Id)) { Thread.Sleep(1000); continue; } }
            catch (Exception e) { inputState = "Не удалось открыть «" + chosen.Name + "»: " + e.Message; Thread.Sleep(2000); continue; }
            rate = was.Rate;
            audioMode = string.Format(CultureInfo.InvariantCulture, "{0}, {1:0.#} мс", was.Mode, was.EnginePeriodMs);
            currentInputName = was.DeviceName; currentInputId = chosen.Id;
            inputState = "Вход: " + was.DeviceName;
            inputOpen = true;
            var dec = new Decoder(rate);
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
                    if (OnFrame(frames[f], now)) calDirty = true;
            };

            DateTime lastData = DateTime.Now;
            try
            {
                while (running && !restartAudio)
                {
                    if (was.Event.WaitOne(50)) lastData = DateTime.Now;
                    was.Drain(feed);
                    UpdateQuality();
                    if ((DateTime.Now - lastData).TotalSeconds > 2) throw new Exception("input lost");
                    if (!vjoyOk && (DateTime.Now - lastVJoyTry).TotalSeconds > 3) { TryVJoy(); lastVJoyTry = DateTime.Now; }
                    if (calDirty && (DateTime.Now - lastSave).TotalSeconds > 5) { SaveCal(); calDirty = false; lastSave = DateTime.Now; }
                    if (Debug)
                    {
                        string flag = Path.Combine(DataDir, "dump.flag");
                        if (File.Exists(flag)) { try { File.Delete(flag); DumpTrace(); } catch { } }
                        if ((DateTime.Now - lastStats).TotalSeconds > 2) { SaveStats(); lastStats = DateTime.Now; }
                    }
                }
            }
            catch { inputState = "Вход «" + was.DeviceName + "» пропал, переподключаюсь..."; }
            inputOpen = false;
            was.Stop();
            for (int k = 0; k < 3 && running && !restartAudio; k++) Thread.Sleep(100);
        }
        SaveCal();
        if (vjoyOk) try { VJoy.RelinquishVJD(DEV); } catch { }
    }

    // ---- signal quality, 0..100 (-1 = no signal): share of frames that arrived intact over the last 3 s ----
    // drops when frames go missing (loose cable, input volume too low/high) or channels spike (interference)
    public static volatile int SignalQuality = -1;
    static readonly int[] qGood = new int[3], qBad = new int[3]; static int qSlot, qLastGood, qLastBad, qFilled; static DateTime qT = DateTime.Now;
    static void UpdateQuality()
    {
        if ((DateTime.Now - qT).TotalSeconds < 1) return;
        double sec = (DateTime.Now - qT).TotalSeconds; qT = DateTime.Now;
        int g = goodFrames, b = badFrames + glitches;
        qGood[qSlot] = g - qLastGood; qBad[qSlot] = b - qLastBad; qLastGood = g; qLastBad = b; qSlot = (qSlot + 1) % 3;
        if (!SignalAlive) { SignalQuality = -1; qFilled = 0; return; }
        if (++qFilled <= 3) { SignalQuality = -1; return; }   // the first 3 s after the signal appears are incomplete: no verdict yet
        double good = 0, bad = 0; for (int k = 0; k < 3; k++) { good += qGood[k]; bad += qBad[k]; }
        double expected = 3 * sec / Math.Max(0.008, frameDt);        // frames that should have arrived
        double q = Math.Min(good, expected) / expected - bad / expected;
        SignalQuality = (int)Math.Round(Math.Max(0, Math.Min(1, q)) * 100);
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
    static double[] trT; static float[,] trOut, trRaw;   // allocated only with --debug
    static int trPos, trCount;
    static double[] lastRawFrame = new double[MAXCH];
    static void TraceAdd(double now)
    {
        lock (outLock)
        {
            if (trT == null) { trT = new double[TRACE]; trOut = new float[TRACE, MAXCH]; trRaw = new float[TRACE, MAXCH]; }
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
            if (trT == null) return;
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
        File.WriteAllText(Path.Combine(DataDir, "trace.csv"), sb.ToString());
    }

    // value shown at time 'now': last frame + predicted motion since it arrived, lightly smoothed
    // Continuous path: after each frame the axis moves in a straight line from where it is now
    // to where the stick will be at the next frame. No overshoot-and-snap-back, so no 50 Hz "saw".
    static double[] segFrom = new double[MAXCH], rawP = new double[MAXCH], holdP = new double[MAXCH];
    static int[] lastDir = new int[MAXCH];
    static double Lead = 0.25;          // how far past the last measured stick position prediction may go (in frames of motion)
    const double BackTol = 0.004;     // 0.4%: raw noise allowed when deciding "the stick is still ahead"
    const double FailsafeAfter = 0.5;   // s without frames -> sticks glide to center, throttle to zero
    public static volatile bool failsafe;
    public static void Render(double now)
    {
        lock (outLock)
        {
            double dtR = lastRenderT < 0 ? 0 : now - lastRenderT;
            lastRenderT = now;
            if (curT >= 0 && now - curT > FailsafeAfter)
            {
                failsafe = true;
                double k = 1 - Math.Exp(-dtR / 0.15);
                for (int i = 0; i < nCh; i++)
                {
                    double fs = IsCenterStick(i) ? 0.5 : i == 2 ? 0 : shownP[i];   // switches keep their position
                    shownP[i] += (fs - shownP[i]) * k;
                    velP[i] = 0; holdP[i] = double.NaN; lastDir[i] = 0;
                }
                return;
            }
            failsafe = false;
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr attr, string name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr cb, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

    // ~1000 updates per second without burning a CPU core: sleeps on a high-resolution timer
    static double lastRefresh;
    static void OutputLoop(Func<bool> running)
    {
        timeBeginPeriod(1);
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0x2 /*HIGH_RESOLUTION*/, 0x1F0003);
        if (timer == IntPtr.Zero) timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0, 0x1F0003);
        double rateT0 = Clock.Elapsed.TotalSeconds, nextT = rateT0; int ticks = 0;
        try
        {
            while (running())
            {
                // idle (no input open or long without signal): 50 updates per second are plenty
                bool idle = !inputOpen || curT < 0 || Clock.Elapsed.TotalSeconds - curT > 2;
                nextT += idle ? 0.02 : 1.0 / OutputHz;
                double wait = nextT - Clock.Elapsed.TotalSeconds;
                if (wait < -0.05) { nextT = Clock.Elapsed.TotalSeconds; wait = 0; }   // fell far behind: resync
                if (wait > 0.0002)
                {
                    long due = -(long)(wait * 1e7);   // 100 ns units, negative = relative
                    if (timer != IntPtr.Zero && SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitForSingleObject(timer, 100);
                    else Thread.Sleep(Math.Max(1, (int)(wait * 1000)));
                }
                double now = Clock.Elapsed.TotalSeconds;
                Render(now);
                if (Debug) TraceAdd(now);
                if (lastRefresh > now) lastRefresh = 0;
                if (vjoyOk)
                {
                    // vJoy only reports changes; re-send everything 20 times a second so a game started
                    // while the sticks are still (e.g. throttle down) sees the real position, not "center"
                    bool refresh = now - lastRefresh > 0.05;
                    if (refresh) lastRefresh = now;
                    for (int i = 0; i < MAXCH && nCh > 0; i++)
                    {
                        if (!axisOk[i]) continue;
                        int v = axMin[i] + (int)Math.Round(AxisOut(i) * (axMax[i] - axMin[i]));
                        if (v != lastSent[i] || refresh)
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
            // (a glitch is counted only when the jump was NOT confirmed, so flipping a switch never counts)
            if (seen[i] > 0 && Math.Abs(us - lastGood[i]) > 450)
            {
                if (pendingJump[i] != 0 && Math.Abs(us - pendingJump[i]) < 150) pendingJump[i] = 0; // confirmed (switch flip)
                else { if (pendingJump[i] != 0) glitches++; pendingJump[i] = us; us = lastGood[i]; }
            }
            else { if (pendingJump[i] != 0) glitches++; pendingJump[i] = 0; }
            lastGood[i] = us;
            if (seen[i] < 1000) seen[i]++;
            if (seen[i] > 10 && !calibrating)
            {
                if (us < calMin[i] - 1) { calMin[i] = us; changed = true; }
                if (us > calMax[i] + 1) { calMax[i] = us; changed = true; }
            }
            rawJitter[i].Add(us / 1000.0);
            if (filt[i] == null) filt[i] = new OneEuro(MinCutoffHz, Beta, DCutoffHz);
            // switches (CH5+) jump between fixed positions: no smoothing and no prediction (they would overshoot)
            bool sw = i >= 4;
            double sm = sw ? us : filt[i].Filter(us, 0.02);
            if (Math.Abs(sm - held[i]) > DeadbandUs || held[i] == 0) held[i] = sm;
            us = held[i];
            rawUs[i] = us;
            // speed for prediction: smoothed, and only when the stick clearly moves (noise never predicts)
            double spd = sw ? 0 : filt[i].Speed;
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
            File.WriteAllText(Path.Combine(DataDir, "stats.txt"), sb.ToString());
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
            SafeWrite(calFile, sb.ToString());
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

