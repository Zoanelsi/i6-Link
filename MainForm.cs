// Main window, drawn by the graphics card through Direct2D at the monitor's refresh rate (v-sync).
// Three layers: "static" (background, panels, grid, labels) and "text" (chips, numbers, footer) are
// pre-rendered into GPU bitmaps and only redrawn when they change; the moving parts (dots, crosshairs,
// bars, switches) are drawn every frame - a few dozen GPU primitives, almost no CPU.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using D2D;
using GColor = System.Drawing.Color;

class MainForm : Form
{
    internal static readonly string[] ChName = { "Крен", "Тангаж", "Газ", "Рысканье", "Тумблер A", "Тумблер B", "CH7", "CH8" };

    // palette (same as before)
    static readonly GColor Bg = GColor.FromArgb(13, 17, 34), Bg2 = GColor.FromArgb(18, 23, 46), Panel = GColor.FromArgb(24, 30, 56), Edge = GColor.FromArgb(44, 54, 92), Grid = GColor.FromArgb(36, 46, 80);
    static readonly GColor Fg = GColor.FromArgb(228, 234, 247), Dim = GColor.FromArgb(128, 140, 175), Faint = GColor.FromArgb(80, 92, 128);
    static readonly GColor Cyan = GColor.FromArgb(0, 225, 255), Orange = GColor.FromArgb(255, 140, 30), Good = GColor.FromArgb(60, 220, 130), Bad = GColor.FromArgb(255, 85, 95), Warn = GColor.FromArgb(255, 190, 60);
    static readonly GColor AccentBg = GColor.FromArgb(0, 86, 110), AccentHover = GColor.FromArgb(0, 105, 132), AccentEdge = GColor.FromArgb(0, 150, 180);
    static GColor A(GColor c, int a) { return GColor.FromArgb(Math.Max(0, Math.Min(255, a)), c); }
    static GColor Mix(GColor a, GColor b, double t) { t = Math.Max(0, Math.Min(1, t)); return GColor.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    static ColorF CF(GColor c) { return new ColorF(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f); }

    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint remove);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    static RECT FrameOf(IntPtr h)
    {
        RECT r; // visible frame (without the invisible resize borders), as the user sees it
        if (DwmGetWindowAttribute(h, 9 /*EXTENDED_FRAME_BOUNDS*/, out r, 16) != 0) GetWindowRect(h, out r);
        return r;
    }

    // true while the active window (e.g. a game) lies on top of this one and hides it completely:
    // then nothing is drawn and the CPU/GPU time goes to the game
    DateTime coverCheck; bool covered;
    bool Covered()
    {
        if (!covered && (DateTime.Now - coverCheck).TotalMilliseconds < 250) return false;
        coverCheck = DateTime.Now;
        covered = false;
        if (TopMost) return false;
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == Handle || IsIconic(fg)) return false;
        RECT a = FrameOf(fg), b = FrameOf(Handle);
        if (a.L > b.L || a.T > b.T || a.R < b.R || a.B < b.B) return false;
        // the active window must be above this one (the desktop counts as active too, but lies underneath)
        for (IntPtr w = GetWindow(Handle, 3 /*GW_HWNDPREV*/); w != IntPtr.Zero; w = GetWindow(w, 3))
            if (w == fg) { covered = true; break; }
        return covered;
    }

    // ---- Direct2D objects ----
    IFactory factory; IntPtr factoryPtr, dwritePtr; IDWriteFactory dwrite;
    IntPtr rtPtr; IRenderTarget rt;
    IntPtr brushPtr; ISolidColorBrush brush;            // one brush, recolored per draw
    IntPtr staticRtPtr, staticBmp, textRtPtr, textBmp;  // cached layers
    IRenderTarget staticRt, textRt;
    IntPtr glowCyan, glowDim, glowOrange, logoBmp;
    IntPtr[] barBrush = new IntPtr[6];
    IntPtr triL, triR, triT, triB;
    readonly Dictionary<string, IntPtr> formats = new Dictionary<string, IntPtr>();
    bool deviceOk; bool staticDirty = true; string textSig = "";

    float s = 1;               // dpi scale (pixels per dip)
    float W, H;                // client size in dips
    readonly DateTime t0 = DateTime.Now;
    bool hoverInput, hoverToggle, hoverCalib, hoverAxes, hoverFix, bannerFix, fixShown;
    System.Drawing.RectangleF fixRect; int inVol = -1; DateTime volT;
    double swA, swB, bannerAlpha; string bannerText = "";
    int frames; double fps; DateTime fpsT = DateTime.Now;
    bool lastAlive;
    readonly ContextMenuStrip inputMenu = new ContextMenuStrip();

    public MainForm()
    {
        Text = Program.AppName;
        using (var g = CreateGraphics()) s = g.DpiX / 96f;
        ClientSize = new System.Drawing.Size((int)(820 * s), (int)(620 * s));
        MinimumSize = new System.Drawing.Size((int)(720 * s), (int)(640 * s));
        BackColor = Bg;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        DoubleBuffered = false;
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        TopMost = Program.AlwaysOnTop;
        RestorePlacement();
        FormClosing += (o, e) => SavePlacement();
        Theme.DarkTitleBar(Handle);   // the handle already exists (CreateGraphics above made it)
        tray = new Tray(this);
        Resize += (o, e) => { ReleaseTarget(); if (WindowState == FormWindowState.Minimized && Visible) tray.HideToTray(); };
        Application.Idle += OnIdle;
        FormClosed += (o, e) => { Application.Idle -= OnIdle; tray.Dispose(); ReleaseAll(); };

        inputMenu.Renderer = new DarkMenuRenderer();
        inputMenu.ShowImageMargin = false;
        inputMenu.Font = new System.Drawing.Font("Segoe UI", 9.75f);

        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--calib") >= 0)
            Shown += (o, e) => BeginInvoke(new Action(OpenCalibration));
        if ((!Program.WizardDone && !startHidden) || Array.IndexOf(Environment.GetCommandLineArgs(), "--wizard") >= 0)
            Shown += (o, e) => BeginInvoke(new Action(OpenWizard));
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--axes") >= 0)
            Shown += (o, e) => BeginInvoke(new Action(OpenAxes));
    }

    // ---- tray: minimized -> hidden next to the clock; --tray (autostart) -> start hidden ----
    public const int WM_SHOWME = 0x8001;   // sent by a second copy of the program
    readonly Tray tray;
    bool startHidden = Array.IndexOf(Environment.GetCommandLineArgs(), "--tray") >= 0;
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && value) { startHidden = false; value = false; if (!IsHandleCreated) CreateHandle(); }
        base.SetVisibleCore(value);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_SHOWME) { tray.ShowWindow(); return; }
        base.WndProc(ref m);
    }

    void RestorePlacement()
    {
        var p = (Program.WindowBounds ?? "").Split(',');
        int x, y, w, h;
        if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
        {
            var r = new System.Drawing.Rectangle(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
            foreach (var scr in Screen.AllScreens)
                if (scr.WorkingArea.IntersectsWith(r)) { StartPosition = FormStartPosition.Manual; Bounds = r; return; }
        }
        StartPosition = FormStartPosition.CenterScreen;
    }
    void SavePlacement()
    {
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        Program.WindowBounds = r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        Program.AlwaysOnTop = TopMost;
        Program.SaveSettings();
    }

    // ---------------- render loop: one frame per monitor refresh ----------------
    void OnIdle(object sender, EventArgs e)
    {
        MSG m;
        while (!IsDisposed && !PeekMessage(out m, IntPtr.Zero, 0, 0, 0))
        {
            if (WindowState == FormWindowState.Minimized || !Visible || Covered()) { System.Threading.Thread.Sleep(50); continue; }
            var t = DateTime.Now;
            RenderFrame();
            // EndDraw waits for the next display refresh; if the window is hidden it may not, so don't spin
            if ((DateTime.Now - t).TotalMilliseconds < 1) DwmFlush();
        }
    }
    protected override void OnPaint(PaintEventArgs e) { RenderFrame(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    // ---------------- device resources ----------------
    void CreateFactories()
    {
        if (factory != null) return;
        var iid = typeof(IFactory).GUID;
        Marshal.ThrowExceptionForHR(Native.D2D1CreateFactory(0, ref iid, IntPtr.Zero, out factoryPtr));
        factory = Native.As<IFactory>(factoryPtr);
        var wid = typeof(IDWriteFactory).GUID;
        Marshal.ThrowExceptionForHR(Native.DWriteCreateFactory(0, ref wid, out dwritePtr));
        dwrite = Native.As<IDWriteFactory>(dwritePtr);
        triL = Tri(new PointF(0, -5), new PointF(6, 0), new PointF(0, 5));
        triR = Tri(new PointF(0, -5), new PointF(-6, 0), new PointF(0, 5));
        triT = Tri(new PointF(-5, 0), new PointF(0, 6), new PointF(5, 0));
        triB = Tri(new PointF(-5, 0), new PointF(0, -6), new PointF(5, 0));
    }

    IntPtr Tri(PointF a, PointF b, PointF c)
    {
        IntPtr g; factory.CreatePathGeometry(out g);
        var pg = Native.As<IPathGeometry>(g);
        IntPtr sinkPtr; pg.Open(out sinkPtr);
        var sink = Native.As<IGeometrySink>(sinkPtr);
        sink.BeginFigure(a, 0); sink.AddLine(b); sink.AddLine(c); sink.EndFigure(1); sink.Close();
        Marshal.ReleaseComObject(sink); Native.Release(ref sinkPtr); Marshal.ReleaseComObject(pg);
        return g;
    }

    void CreateTarget()
    {
        CreateFactories();
        var cs = ClientSize;
        var rtp = new RenderTargetProperties { PixelFormat = new PixelFormat { Format = 87, AlphaMode = 1 }, DpiX = 96 * s, DpiY = 96 * s };
        var hp = new HwndRenderTargetProperties { Hwnd = Handle, PixelSize = new SizeU { W = (uint)Math.Max(1, cs.Width), H = (uint)Math.Max(1, cs.Height) }, PresentOptions = 0 /* wait for v-sync */ };
        Marshal.ThrowExceptionForHR(factory.CreateHwndRenderTarget(ref rtp, ref hp, out rtPtr));
        rt = Native.As<IRenderTarget>(rtPtr);
        rt.SetTextAntialiasMode(1);   // ClearType
        var white = new ColorF(1, 1, 1, 1);
        rt.CreateSolidColorBrush(ref white, IntPtr.Zero, out brushPtr);
        brush = Native.As<ISolidColorBrush>(brushPtr);
        glowCyan = Glow(Cyan, 110, 26); glowDim = Glow(Dim, 40, 26); glowOrange = Glow(Orange, 90, 19);
        logoBmp = MakeLogo();
        W = cs.Width / s; H = cs.Height / s;
        ComputeLayout();
        for (int i = 0; i < 6; i++)
        {
            float bx = BarX(i) + 128, bw = colW - 128 - 50;
            GColor c = i >= 4 ? Orange : Cyan;
            var stops = new[] { new GradientStop { Position = 0, Color = CF(A(c, 110)) }, new GradientStop { Position = 1, Color = CF(c) } };
            IntPtr coll; rt.CreateGradientStopCollection(stops, 2, 0, 0, out coll);
            var lp = new LinearProps { Start = new PointF(bx, 0), End = new PointF(bx + bw, 0) };
            rt.CreateLinearGradientBrush(ref lp, IntPtr.Zero, coll, out barBrush[i]);
            Native.Release(ref coll);
        }
        // cached layers: same size as the window
        rt.CreateCompatibleRenderTarget(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out staticRtPtr);
        staticRt = Native.As<IRenderTarget>(staticRtPtr);
        Native.As<IBitmapRenderTarget>(staticRtPtr).GetBitmap(out staticBmp);
        rt.CreateCompatibleRenderTarget(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out textRtPtr);
        textRt = Native.As<IRenderTarget>(textRtPtr);
        textRt.SetTextAntialiasMode(2);   // grayscale (transparent layer)
        Native.As<IBitmapRenderTarget>(textRtPtr).GetBitmap(out textBmp);
        staticDirty = true; textSig = "";
        deviceOk = true;
    }

    IntPtr Glow(GColor c, int alpha, float r)
    {
        var stops = new[] { new GradientStop { Position = 0, Color = CF(A(c, alpha)) }, new GradientStop { Position = 1, Color = CF(A(c, 0)) } };
        IntPtr coll; int hr1 = rt.CreateGradientStopCollection(stops, 2, 0, 0, out coll);
        var rp = new RadialProps { RX = r, RY = r };
        IntPtr b; int hr2 = rt.CreateRadialGradientBrush(ref rp, IntPtr.Zero, coll, out b);
        if (Program.Debug) DebugLog(string.Format("glow: stops hr=0x{0:X8} coll={1} brush hr=0x{2:X8} b={3}", hr1, coll, hr2, b));
        Native.Release(ref coll);
        return b;
    }

    IntPtr MakeLogo()
    {
        try
        {
            var ico = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            int px = (int)Math.Round(42 * s * 2);
            using (var big = new System.Drawing.Icon(ico, 256, 256))
            using (var src = big.ToBitmap())
            using (var bmp = new System.Drawing.Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(src, 0, 0, px, px); }
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, px, px), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                var bp = new BitmapProperties { PixelFormat = new PixelFormat { Format = 87, AlphaMode = 1 }, DpiX = 96, DpiY = 96 };
                IntPtr b; rt.CreateBitmap(new SizeU { W = (uint)px, H = (uint)px }, data.Scan0, (uint)data.Stride, ref bp, out b);
                bmp.UnlockBits(data);
                return b;
            }
        }
        catch { return IntPtr.Zero; }
    }

    IntPtr Fmt(float size, bool bold, int align)
    {
        string k = size + "|" + bold + "|" + align;
        IntPtr f;
        if (formats.TryGetValue(k, out f)) return f;
        dwrite.CreateTextFormat("Segoe UI", IntPtr.Zero, bold ? 600 : 400, 0, 5, size, "ru-ru", out f);
        var tf = Native.As<ITextFormat>(f);
        tf.SetTextAlignment(align); tf.SetWordWrapping(1);
        Marshal.ReleaseComObject(tf);
        formats[k] = f;
        return f;
    }

    static void DebugLog(string s) { try { System.IO.File.AppendAllText(System.IO.Path.Combine(Program.DataDir, "d2d.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n"); } catch { } }

    void ReleaseTarget()
    {
        deviceOk = false;
        if (staticRt != null) { Marshal.ReleaseComObject(staticRt); staticRt = null; }
        if (textRt != null) { Marshal.ReleaseComObject(textRt); textRt = null; }
        if (brush != null) { Marshal.ReleaseComObject(brush); brush = null; }
        if (rt != null) { Marshal.ReleaseComObject(rt); rt = null; }
        Native.Release(ref staticBmp); Native.Release(ref staticRtPtr); Native.Release(ref textBmp); Native.Release(ref textRtPtr);
        Native.Release(ref glowCyan); Native.Release(ref glowDim); Native.Release(ref glowOrange); Native.Release(ref logoBmp);
        for (int i = 0; i < 6; i++) Native.Release(ref barBrush[i]);
        Native.Release(ref brushPtr); Native.Release(ref rtPtr);
    }
    void ReleaseAll()
    {
        ReleaseTarget();
        foreach (var f in new List<IntPtr>(formats.Values)) { var p = f; Native.Release(ref p); }
        formats.Clear();
        Native.Release(ref triL); Native.Release(ref triR); Native.Release(ref triT); Native.Release(ref triB);
        if (dwrite != null) { Marshal.ReleaseComObject(dwrite); dwrite = null; }
        if (factory != null) { Marshal.ReleaseComObject(factory); factory = null; }
        Native.Release(ref dwritePtr); Native.Release(ref factoryPtr);
    }

    // ---------------- drawing helpers (current target passed explicitly) ----------------
    void Col(GColor c) { var cf = CF(c); brush.SetColor(ref cf); }
    void Line(IRenderTarget t, float x1, float y1, float x2, float y2, GColor c, float w) { Col(c); t.DrawLine(new PointF(x1, y1), new PointF(x2, y2), brushPtr, w, IntPtr.Zero); }
    void FillRR(IRenderTarget t, float x, float y, float w, float h, float r, GColor c) { Col(c); var rr = new RoundedRect { Rect = new RectF(x, y, x + w, y + h), RX = r, RY = r }; t.FillRoundedRectangle(ref rr, brushPtr); }
    void DrawRR(IRenderTarget t, float x, float y, float w, float h, float r, GColor c, float sw) { Col(c); var rr = new RoundedRect { Rect = new RectF(x + sw / 2, y + sw / 2, x + w - sw / 2, y + h - sw / 2), RX = r, RY = r }; t.DrawRoundedRectangle(ref rr, brushPtr, sw, IntPtr.Zero); }
    void FillCircle(IRenderTarget t, float x, float y, float r, GColor c) { Col(c); var e = new Ellipse { P = new PointF(x, y), RX = r, RY = r }; t.FillEllipse(ref e, brushPtr); }
    void DrawCircle(IRenderTarget t, float x, float y, float r, GColor c, float sw) { Col(c); var e = new Ellipse { P = new PointF(x, y), RX = r, RY = r }; t.DrawEllipse(ref e, brushPtr, sw, IntPtr.Zero); }
    // align: 0 left, 1 right (x = right edge), 2 center (x = center)
    void Txt(IRenderTarget t, string s, float size, GColor c, float x, float y, bool bold = false, int align = 0, float maxW = 2000)
    {
        Col(c);
        RectF r = align == 0 ? new RectF(x, y, x + maxW, y + size * 2) : align == 1 ? new RectF(x - maxW, y, x, y + size * 2) : new RectF(x - maxW / 2, y, x + maxW / 2, y + size * 2);
        t.DrawText(s, (uint)s.Length, Fmt(size, bold, align), ref r, brushPtr, 2 /* clip */, 0);
    }
    static float TextW(string s, float size, bool bold = false)
    {
        using (var f = new System.Drawing.Font("Segoe UI", size, bold ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel))
            return TextRenderer.MeasureText(s, f, new System.Drawing.Size(4000, 100), TextFormatFlags.NoPadding).Width * (bold ? 0.95f : 1f);
    }
    readonly Dictionary<string, float> widthCache = new Dictionary<string, float>();
    float TW(string s, float size, bool bold = false)
    {
        string k = s + "|" + size + "|" + bold; float w;
        if (!widthCache.TryGetValue(k, out w)) { if (widthCache.Count > 500) widthCache.Clear(); w = TextW(s, size, bold); widthCache[k] = w; }
        return w;
    }

    // ---------------- layout (dips) ----------------
    float top = 120, S, midX, by, colW, fy;
    System.Drawing.RectangleF left, right, inputRect, toggleRect, calibRect, axesRect;
    void ComputeLayout()
    {
        float footer = 18 + 34 + 18, barsH = 3 * 32;
        float stickArea = H - top - barsH - footer - 52;
        S = Math.Max(140, Math.Min(stickArea, (W - 48 - 120) / 2));
        float gap = W - 48 - 2 * S;
        left = new System.Drawing.RectangleF(24 + (gap - 120) / 4, top, S, S);
        right = new System.Drawing.RectangleF(W - 24 - S - (gap - 120) / 4, top, S, S);
        midX = (left.Right + right.Left) / 2;
        by = left.Bottom + 42;
        colW = (W - 48 - 32) / 2;
        fy = H - 18 - 34;
        calibRect = new System.Drawing.RectangleF(W - 24 - 128, fy, 128, 34);
        axesRect = new System.Drawing.RectangleF(calibRect.X - 10 - 84, fy, 84, 34);
        float toggleW = 34 + 10 + TW("Поверх окон", 13) + 4;
        inputRect = new System.Drawing.RectangleF(72, fy, Math.Max(180, Math.Min(330, axesRect.X - 20 - toggleW - 22 - 72)), 34);
        toggleRect = new System.Drawing.RectangleF(inputRect.Right + 22, fy + 5, toggleW, 24);
    }
    float BarX(int i) { return 24 + (i / 3) * (colW + 32); }
    float BarY(int i) { return by + (i % 3) * 32; }

    // ---------------- frame ----------------
    static readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
    double accPrep, accDraw, accEnd, accGap, lastEnd; int accN;
    void RenderFrame()
    {
        if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
        double tFrame = sw.Elapsed.TotalMilliseconds;
        try
        {
            if (!deviceOk) CreateTarget();
            bool alive = Program.SignalAlive;
            if (alive != lastAlive) { lastAlive = alive; staticDirty = true; }
            if (staticDirty) { DrawStaticLayer(alive); staticDirty = false; }
            double t = (DateTime.Now - t0).TotalSeconds;
            int n = Program.Channels;
            Func<int, double> P = i => i < n ? Program.Shown(i) : (i == 2 ? 0 : 0.5);
            frames++;
            if ((DateTime.Now - fpsT).TotalSeconds >= 0.5) { fps = frames / (DateTime.Now - fpsT).TotalSeconds; frames = 0; fpsT = DateTime.Now; if (Program.Debug) DebugLog(string.Format(CultureInfo.InvariantCulture, "fps {0:0.0}", fps)); }
            UpdateTextLayer(alive, n, P, t);

            double tA = sw.Elapsed.TotalMilliseconds;
            rt.BeginDraw();
            var full = new RectF(0, 0, W, H);
            rt.DrawBitmap(staticBmp, ref full, 1, 0, IntPtr.Zero);
            DrawMoving(alive, n, P, t);
            rt.DrawBitmap(textBmp, ref full, 1, 0, IntPtr.Zero);
            if (Program.Debug) { var dr = new RectF(300, 60, 520, 110); rt.FillRectangle(ref dr, barBrush[0]); var de = new Ellipse { P = new PointF(0, 0), RX = 26, RY = 26 }; var dm = Matrix.Translation(560, 85); rt.SetTransform(ref dm); rt.FillEllipse(ref de, glowCyan); var di = Matrix.Identity; rt.SetTransform(ref di); }
            double tB = sw.Elapsed.TotalMilliseconds;
            int hr = rt.EndDraw(IntPtr.Zero, IntPtr.Zero);
            double tC = sw.Elapsed.TotalMilliseconds;
            accPrep += tA - tFrame; accDraw += tB - tA; accEnd += tC - tB; accGap += tFrame - lastEnd; lastEnd = tC; accN++;
            if (Program.Debug && accN >= 100) { DebugLog(string.Format(CultureInfo.InvariantCulture, "avg ms: gap-before-frame {0:0.00} prep {1:0.00} draw {2:0.00} EndDraw {3:0.00}", accGap / accN, accPrep / accN, accDraw / accN, accEnd / accN)); accPrep = accDraw = accEnd = accGap = 0; accN = 0; }
            if (hr == Native.RecreateTarget) ReleaseTarget();
        }
        catch (Exception ex)
        {
            ReleaseTarget();
            if (Program.Debug) try { System.IO.File.AppendAllText(System.IO.Path.Combine(Program.DataDir, "error.log"), "render: " + ex + "\r\n"); } catch { }
            System.Threading.Thread.Sleep(100);
        }
    }

    // background, panels, grid, labels: drawn once per resize / signal change
    void DrawStaticLayer(bool alive)
    {
        var t = staticRt;
        t.BeginDraw();
        var bg = CF(Bg); t.Clear(ref bg);
        // soft vertical gradient + faint halo behind the header
        for (int i = 0; i < 24; i++)
        {
            var r = new RectF(0, H * i / 24f, W, H * (i + 1) / 24f + 1);
            Col(Mix(Bg2, Bg, i / 23.0)); t.FillRectangle(ref r, brushPtr);
        }
        var halo = Glow(GColor.FromArgb(0, 200, 255), 22, 1);
        var hm = new Matrix { M11 = W * 0.45f, M22 = H * 0.3f, DX = W * 0.25f, DY = 0 };
        t.SetTransform(ref hm);
        var he = new Ellipse { P = new PointF(0, 0), RX = 1, RY = 1 };
        t.FillEllipse(ref he, halo);
        var id = Matrix.Identity; t.SetTransform(ref id);
        Native.Release(ref halo);

        if (logoBmp != IntPtr.Zero) { var lr = new RectF(24, 17, 66, 59); t.DrawBitmap(logoBmp, ref lr, 1, 1, IntPtr.Zero); }
        Txt(t, Program.AppName, 23, Fg, 73, 12, true);
        Txt(t, "v" + Program.Version, 11, Faint, 74 + TW(Program.AppName, 23, true) + 4, 25);

        StickPanel(t, left, "Газ · Рысканье");
        StickPanel(t, right, "Тангаж · Крен");
        Txt(t, "Тумблер A", 11, Dim, midX, left.Top + S * 0.32f + 19, false, 2, 120);
        Txt(t, "Тумблер B", 11, Dim, midX, left.Top + S * 0.64f + 19, false, 2, 120);
        for (int i = 0; i < 6; i++)
        {
            float x = BarX(i), y = BarY(i), bx = x + 128, bw = colW - 128 - 50;
            Txt(t, "CH" + (i + 1), 11, Faint, x, y + 5);
            Txt(t, ChName[i], 13, alive ? Fg : Dim, x + 36, y + 3);
            FillRR(t, bx, y + 8, bw, 10, 5, Panel);
            DrawRR(t, bx, y + 8, bw, 10, 5, Edge, 1);
            if (i == 0 || i == 1 || i == 3) Line(t, bx + bw / 2, y + 5, bx + bw / 2, y + 21, A(Fg, 110), 1);
        }
        Line(t, 24, fy - 14, W - 24, fy - 14, A(Edge, 120), 1);
        Txt(t, "Вход", 13, Dim, 24, fy + 8);
        t.EndDraw(IntPtr.Zero, IntPtr.Zero);
    }

    void StickPanel(IRenderTarget t, System.Drawing.RectangleF r, string title)
    {
        FillRR(t, r.X, r.Y, r.Width, r.Height, 18, Panel);
        DrawRR(t, r.X, r.Y, r.Width, r.Height, 18, Edge, 1.5f);
        for (int k = 1; k < 4; k++)
        {
            float x = r.Left + r.Width * k / 4, y = r.Top + r.Height * k / 4;
            Line(t, x, r.Top + 10, x, r.Bottom - 10, Grid, 1);
            Line(t, r.Left + 10, y, r.Right - 10, y, Grid, 1);
        }
        float c = Math.Min(r.Width, r.Height) * 0.36f;
        DrawCircle(t, r.X + r.Width / 2, r.Y + r.Height / 2, c, A(Cyan, 70), 1);
        Txt(t, title, 13, Fg, r.Left + 4, r.Bottom + 8, true);
    }

    // chips, banner, numbers and footer controls: re-rendered only when something in them changes
    void UpdateTextLayer(bool alive, int n, Func<int, double> P, double t)
    {
        bool fs = Program.failsafe && n > 0;
        string warn = null;
        if (!Program.vjoyOk) warn = Program.vjoyState + " — игры не увидят пульт, но стики здесь показываются.";
        if (!alive)
        {
            if (Program.inputOpen) warn = fs ? "Сигнал пропал: защита вернула стики в центр, газ в 0. Проверьте пульт и кабель." : "Нет сигнала с пульта: включите пульт и проверьте кабель, или выберите другой вход внизу.";
            else warn = Program.inputState;
        }
        int q = Program.SignalQuality;
        // Windows volume of the input: low volume = noise or no signal; the banner then offers a button to fix it
        if ((DateTime.Now - volT).TotalSeconds >= 1) { volT = DateTime.Now; inVol = Program.inputOpen ? WasapiCapture.GetVolume(Program.currentInputId) : -1; }
        bool fix = false;
        if (Program.vjoyOk && Program.inputOpen && inVol >= 0 && inVol < 70 && (!alive || q < 95))
        {
            warn = (alive ? "Сигнал с помехами: " : "Нет сигнала: ") + (inVol == 0 ? "громкость этого входа в Windows выключена." : "громкость этого входа в Windows всего " + inVol + "%.");
            fix = true;
        }
        else if (alive && q >= 0 && q < 80 && warn == null)
        {
            fix = inVol >= 0 && inVol < 100;
            warn = "Сигнал с помехами (" + q + "%): " + (fix ? "громкость входа в Windows " + inVol + "%. Или вставьте штекер плотнее." : "вставьте штекер плотнее и проверьте кабель.");
        }
        if (warn != null) { bannerText = warn; bannerFix = fix; }
        double target = warn != null ? 1 : 0;
        if (Math.Abs(target - bannerAlpha) > 0.01) bannerAlpha += (target - bannerAlpha) * 0.2; else bannerAlpha = target;
        bool needInput = Program.SelectedInput == null;
        int ringStep = needInput ? (int)(20 * (0.5 + 0.5 * Math.Sin(t * 4))) : -1;
        var pct = new int[6];
        for (int i = 0; i < 6; i++) pct[i] = (int)Math.Round(P(i) * 100);

        string sig = q + string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3:0}|{4:0}|{5:0}|{6}|{7:0.00}|{8}{9}{10}|{11}|{12}|{13}|{14:0}|{15}|{16}",
            alive, Program.vjoyOk, Program.inputOpen ? Program.currentInputName : "", Program.PpmHz, Program.VJoyHz, Program.AudioLatency,
            bannerText + bannerFix + hoverFix, bannerAlpha, hoverInput, hoverToggle, hoverCalib.ToString() + hoverAxes, TopMost, needInput, ringStep, fps, n, string.Join(",", pct));
        fixShown = bannerFix && bannerAlpha > 0.5;
        if (sig == textSig) return;
        textSig = sig;

        var g = textRt;
        g.BeginDraw();
        var clear = new ColorF(0, 0, 0, 0); g.Clear(ref clear);
        float vx = 74 + TW(Program.AppName, 23, true) + 4 + TW("v" + Program.Version, 11) + 10;
        Txt(g, string.Format(CultureInfo.InvariantCulture, "{0:0} FPS", fps), 11, Faint, vx, 25);
        string cur = Program.currentInputName;
        Txt(g, "FS-i6  →  vJoy" + (Program.inputOpen && cur != "" ? "   ·   " + cur : ""), 12, Dim, 77, 44);

        float cx = W - 24;
        cx = Chip(g, cx, 22, Program.vjoyOk ? "vJoy" : "vJoy: нет", Program.vjoyOk ? Good : Bad);
        cx = Chip(g, cx, 22, alive && Program.AudioLatency >= 0 ? string.Format(CultureInfo.InvariantCulture, "звук {0:0} мс", Program.AudioLatency) : "звук —", alive ? Cyan : Dim);
        cx = Chip(g, cx, 22, alive ? string.Format(CultureInfo.InvariantCulture, "{0:0} → {1:0} Гц", Program.PpmHz, Program.VJoyHz) : "— Гц", alive ? Cyan : Dim);
        GColor qc = q >= 95 || q < 0 ? Good : q >= 80 ? Warn : Bad;
        cx = Chip(g, cx, 22, alive ? (q >= 0 ? "Сигнал " + q + "%" : "Сигнал OK") : "Нет сигнала", alive ? qc : Bad);
        pulseX = cx + 8 + 13; pulseY = 22 + 13;
        if (bannerAlpha > 0.02)
        {
            int a = (int)(255 * bannerAlpha);
            float bx = 24, byy = 76, bw = W - 48, bh = 34;
            FillRR(g, bx, byy, bw, bh, 9, A(Warn, a * 34 / 255));
            DrawRR(g, bx, byy, bw, bh, 9, A(Warn, a * 120 / 255), 1);
            FillRR(g, bx + 1, byy + 7, 3, bh - 14, 1.5f, A(Warn, a));
            float tw = bw - 22;
            if (bannerFix)
            {
                fixRect = new System.Drawing.RectangleF(bx + bw - 6 - 138, byy + 5, 138, bh - 10);
                FillRR(g, fixRect.X, fixRect.Y, fixRect.Width, fixRect.Height, 6, A(Warn, a * (hoverFix ? 90 : 55) / 255));
                DrawRR(g, fixRect.X, fixRect.Y, fixRect.Width, fixRect.Height, 6, A(Warn, a * 170 / 255), 1);
                Txt(g, "Поставить 100%", 13, A(Fg, a), fixRect.X + fixRect.Width / 2, byy + 8, true, 2);
                tw -= fixRect.Width + 10;
            }
            Txt(g, bannerText, 13, A(Warn, a), bx + 14, byy + 8, false, 0, tw);
        }

        // numbers under the sticks and next to the bars
        Txt(g, alive ? "газ " + pct[2] + "%   рыск. " + pct[3] + "%" : "газ —   рыск. —", 13, Dim, left.Right - 2, left.Bottom + 9, false, 1);
        Txt(g, alive ? "танг. " + pct[1] + "%   крен " + pct[0] + "%" : "танг. —   крен —", 13, Dim, right.Right - 2, right.Bottom + 9, false, 1);
        for (int i = 0; i < 6; i++)
        {
            bool on = alive && i < n;
            Txt(g, on ? pct[i] + "%" : "—", 13, on ? Fg : Dim, BarX(i) + colW, BarY(i) + 2, true, 1);
        }

        // input box
        var ir = inputRect;
        GColor ring = needInput ? Mix(Edge, Orange, ringStep / 20.0) : (hoverInput ? Cyan : alive ? AccentEdge : Edge);
        FillRR(g, ir.X, ir.Y, ir.Width, ir.Height, 8, hoverInput ? GColor.FromArgb(30, 38, 70) : Panel);
        DrawRR(g, ir.X, ir.Y, ir.Width, ir.Height, 8, ring, needInput ? 1.6f : 1.2f);
        string name = needInput ? "— не выбрано —" : (Program.currentInputName != "" ? Program.currentInputName : "(выбранный вход не подключён)");
        FillCircle(g, ir.X + 14, ir.Y + ir.Height / 2, 3.5f, needInput ? Faint : alive ? Good : Dim);
        Txt(g, name, 13, needInput ? Dim : Fg, ir.X + 26, ir.Y + 8, false, 0, ir.Width - 52);
        GColor chev = hoverInput ? Fg : Dim;
        float ax = ir.Right - 18, ay = ir.Y + ir.Height / 2;
        Line(g, ax - 4, ay + 2, ax, ay - 2, chev, 1.6f); Line(g, ax, ay - 2, ax + 4, ay + 2, chev, 1.6f);

        // "always on top" toggle
        float tx = toggleRect.X, ty = fy + 8;
        bool on2 = TopMost;
        FillRR(g, tx, ty, 34, 18, 9, on2 ? AccentHover : Panel);
        DrawRR(g, tx, ty, 34, 18, 9, on2 ? GColor.FromArgb(0, 170, 200) : (hoverToggle ? Dim : Edge), 1.2f);
        FillCircle(g, on2 ? tx + 25 : tx + 9, ty + 9, 7, on2 ? GColor.White : Dim);
        Txt(g, "Поверх окон", 13, hoverToggle ? Fg : Dim, tx + 44, fy + 7);

        // axes and calibration buttons
        var ar = axesRect;
        FillRR(g, ar.X, ar.Y, ar.Width, ar.Height, 7, hoverAxes ? GColor.FromArgb(38, 48, 86) : Panel);
        DrawRR(g, ar.X, ar.Y, ar.Width, ar.Height, 7, hoverAxes ? Dim : Edge, 1);
        Txt(g, "Оси…", 13, Fg, ar.X + ar.Width / 2, ar.Y + 8, false, 2, ar.Width);
        var cr = calibRect;
        FillRR(g, cr.X, cr.Y, cr.Width, cr.Height, 7, hoverCalib ? AccentHover : AccentBg);
        DrawRR(g, cr.X, cr.Y, cr.Width, cr.Height, 7, AccentEdge, 1);
        Txt(g, "Калибровка…", 13, Fg, cr.X + cr.Width / 2, cr.Y + 8, false, 2, cr.Width);
        g.EndDraw(IntPtr.Zero, IntPtr.Zero);
    }
    float pulseX, pulseY;

    float Chip(IRenderTarget g, float rightX, float y, string text, GColor c)
    {
        float tw = TW(text, 12);
        float x = rightX - tw - 28, w = tw + 28;
        FillRR(g, x, y, w, 26, 13, A(c, 30));
        DrawRR(g, x, y, w, 26, 13, A(c, 140), 1);
        FillCircle(g, x + 13, y + 13, 3, c);
        Txt(g, text, 12, Fg, x + 21, y + 5);
        return x - 8;
    }

    // ---------------- moving parts (every frame) ----------------
    void DrawMoving(bool alive, int n, Func<int, double> P, double t)
    {
        // "signal OK" pulse
        if (alive)
        {
            double ph = (t % 1.6) / 1.6;
            FillCircle(rt, pulseX, pulseY, (float)(3 + 6 * ph), A(Good, (int)(120 * (1 - ph))));
        }
        Stick(left, P(3), P(2), alive, t);
        Stick(right, P(0), P(1), alive, t);

        // switches snap to 3 stops (down / middle / up), so a 3-position switch shows its middle too
        Func<double, double> stop = p => p < 0.25 ? 0 : p > 0.75 ? 1 : 0.5;
        swA += (stop(P(4)) - swA) * 0.25; swB += (stop(P(5)) - swB) * 0.25;
        Switch(midX, left.Top + S * 0.32f, swA, alive && n > 4);
        Switch(midX, left.Top + S * 0.64f, swB, alive && n > 5);

        for (int i = 0; i < 6; i++)
        {
            if (!(alive && i < n)) continue;
            float x = BarX(i), y = BarY(i), bx = x + 128, bw = colW - 128 - 50, byy = y + 8; double p = P(i);
            bool centered = i == 0 || i == 1 || i == 3;
            float fx, fw;
            if (centered) { float mid = bx + bw / 2, px = bx + (float)(bw * p); fx = Math.Min(mid, px); fw = Math.Max(2, Math.Abs(px - mid)); }
            else { fx = bx; fw = Math.Max(10, (float)(bw * p)); }
            var rr = new RoundedRect { Rect = new RectF(fx, byy, fx + fw, byy + 10), RX = 5, RY = 5 };
            rt.FillRoundedRectangle(ref rr, barBrush[i]);
            float tip = centered ? bx + (float)(bw * p) : fx + fw - 2;
            FillCircle(rt, tip, byy + 5, 3, GColor.White);
        }
    }

    void Stick(System.Drawing.RectangleF r, double vx, double vy, bool alive, double t)
    {
        float pad = 14;
        float px = r.Left + pad + (float)vx * (r.Width - 2 * pad), py = r.Top + pad + (float)(1 - vy) * (r.Height - 2 * pad);
        GColor dot = alive ? Cyan : Dim;
        // game-style crosshair through the dot, with markers on the panel edges
        GColor cross = A(dot, alive ? 95 : 45);
        Line(rt, r.Left + 6, py, r.Right - 6, py, cross, 1);
        Line(rt, px, r.Top + 6, px, r.Bottom - 6, cross, 1);
        Col(A(dot, alive ? 200 : 80));
        Mark(triL, r.Left + 1, py); Mark(triR, r.Right - 1, py); Mark(triT, px, r.Top + 1); Mark(triB, px, r.Bottom - 1);
        // line from center, glow, dot
        Line(rt, r.X + r.Width / 2, r.Y + r.Height / 2, px, py, A(dot, 90), 2);
        var gm = Matrix.Translation(px, py); rt.SetTransform(ref gm);
        var ge = new Ellipse { RX = 26, RY = 26 }; rt.FillEllipse(ref ge, alive ? glowCyan : glowDim);
        var id = Matrix.Identity; rt.SetTransform(ref id);
        FillCircle(rt, px, py, 9, dot);
        FillCircle(rt, px, py, 3.5f, GColor.White);
    }
    void Mark(IntPtr tri, float x, float y)
    {
        var m = Matrix.Translation(x, y); rt.SetTransform(ref m);
        rt.FillGeometry(tri, brushPtr, IntPtr.Zero);
        var id = Matrix.Identity; rt.SetTransform(ref id);
    }

    void Switch(float cx, float cy, double k, bool alive)
    {
        float x = cx - 27, y = cy - 14;
        FillRR(rt, x, y, 54, 28, 14, alive ? Mix(Panel, GColor.FromArgb(90, 60, 30), k) : Panel);
        DrawRR(rt, x, y, 54, 28, 14, alive ? Mix(Edge, Orange, k) : Edge, 1.4f);
        float kx = x + 14 + (float)(26 * k);
        // tick marks for the three positions
        for (int j = 0; j < 3; j++) FillCircle(rt, x + 14 + 13 * j, cy, 1.5f, A(Fg, alive ? 60 : 30));
        if (alive && k > 0.4)
        {
            var gm = Matrix.Translation(kx, cy); rt.SetTransform(ref gm);
            var ge = new Ellipse { RX = 19, RY = 19 }; rt.FillEllipse(ref ge, glowOrange);
            var id = Matrix.Identity; rt.SetTransform(ref id);
        }
        FillCircle(rt, kx, cy, 11, alive ? Mix(Dim, Orange, k) : Faint);
    }

    // ---------------- mouse ----------------
    protected override void OnMouseMove(MouseEventArgs e)
    {
        float x = e.X / s, y = e.Y / s;
        hoverInput = inputRect.Contains(x, y); hoverToggle = toggleRect.Contains(x, y); hoverCalib = calibRect.Contains(x, y); hoverAxes = axesRect.Contains(x, y); hoverFix = fixShown && fixRect.Contains(x, y);
        Cursor = hoverInput || hoverToggle || hoverCalib || hoverAxes || hoverFix ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hoverInput = hoverToggle = hoverCalib = hoverAxes = hoverFix = false; base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        float x = e.X / s, y = e.Y / s;
        if (e.Button == MouseButtons.Left)
        {
            if (fixShown && fixRect.Contains(x, y)) { WasapiCapture.SetVolume(Program.currentInputId, 100); inVol = WasapiCapture.GetVolume(Program.currentInputId); }
            else if (toggleRect.Contains(x, y)) { TopMost = !TopMost; Program.AlwaysOnTop = TopMost; Program.SaveSettings(); }
            else if (calibRect.Contains(x, y)) OpenCalibration();
            else if (axesRect.Contains(x, y)) OpenAxes();            else if (inputRect.Contains(x, y)) OpenInputList();
        }
        base.OnMouseClick(e);
    }

    void OpenCalibration() { using (var f = new CalibForm()) f.ShowDialog(this); staticDirty = true; }
    internal void OpenWizard()
    {
        if (OwnedForms.Length > 0) return;   // another dialog is open
        using (var f = new WizardForm()) f.ShowDialog(this);
        Program.WizardDone = true; Program.SaveSettings(); staticDirty = true;
    }
    void OpenAxes() { hoverAxes = false; using (var f = new AxesForm()) f.ShowDialog(this); staticDirty = true; }

    // dark list of recording inputs, opening upwards from the input box
    void OpenInputList()
    {
        inputMenu.Items.Clear();
        var items = new List<WasapiCapture.Dev> { new WasapiCapture.Dev { Id = null, Name = "— не выбрано —" } };
        items.AddRange(Program.Devices());
        string sel = Program.SelectedInput;
        foreach (var d in items)
        {
            var dev = d;
            var it = new ToolStripMenuItem((dev.Id == sel ? "●  " : "    ") + dev.Name);
            it.ForeColor = dev.Id == null ? Dim : Fg;
            if (dev.Id == sel) it.Font = new System.Drawing.Font(inputMenu.Font, System.Drawing.FontStyle.Bold);
            it.Click += (o, e) => Program.SelectedInput = dev.Id;
            inputMenu.Items.Add(it);
        }
        inputMenu.MinimumSize = new System.Drawing.Size((int)(inputRect.Width * s), 0);
        inputMenu.Show(this, new System.Drawing.Point((int)(inputRect.X * s), (int)((inputRect.Y - 4) * s)), ToolStripDropDownDirection.AboveRight);
    }

    internal class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { base.OnRenderItemText(e); }
    }
    class DarkColors : ProfessionalColorTable
    {
        public override GColor ToolStripDropDownBackground { get { return Panel; } }
        public override GColor MenuBorder { get { return AccentEdge; } }
        public override GColor MenuItemSelected { get { return AccentBg; } }
        public override GColor MenuItemBorder { get { return AccentBg; } }
        public override GColor MenuItemSelectedGradientBegin { get { return AccentBg; } }
        public override GColor MenuItemSelectedGradientEnd { get { return AccentBg; } }
        public override GColor ImageMarginGradientBegin { get { return Panel; } }
        public override GColor ImageMarginGradientMiddle { get { return Panel; } }
        public override GColor ImageMarginGradientEnd { get { return Panel; } }
    }
}
