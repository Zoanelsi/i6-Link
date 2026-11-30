// Main window: two virtual sticks, switches, channel bars, status, input picker.
// Everything is painted in "logical" 96-dpi units and scaled, so it stays sharp at 125%/150%.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(13, 17, 34), Bg2 = Color.FromArgb(18, 23, 46);
    public static readonly Color Panel = Color.FromArgb(24, 30, 56), PanelHi = Color.FromArgb(30, 38, 70), Edge = Color.FromArgb(44, 54, 92);
    public static readonly Color Grid = Color.FromArgb(36, 46, 80), Fg = Color.FromArgb(228, 234, 247), Dim = Color.FromArgb(128, 140, 175), Faint = Color.FromArgb(80, 92, 128);
    public static readonly Color Cyan = Color.FromArgb(0, 225, 255), Orange = Color.FromArgb(255, 140, 30);
    public static readonly Color Good = Color.FromArgb(60, 220, 130), Bad = Color.FromArgb(255, 85, 95), Warn = Color.FromArgb(255, 190, 60);
    public const string FontName = "Segoe UI";
    public static Font F(float px, bool semibold = false) { return new Font(semibold ? FontName + " Semibold" : FontName, px, GraphicsUnit.Pixel); }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }
    public static void FillRound(Graphics g, Brush b, RectangleF r, float rad) { using (var p = Round(r, rad)) g.FillPath(b, p); }
    public static void DrawRound(Graphics g, Pen pen, RectangleF r, float rad) { using (var p = Round(r, rad)) g.DrawPath(pen, p); }
    public static Color Mix(Color a, Color b, double t) { t = Math.Max(0, Math.Min(1, t)); return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

    // dark button used in both windows
    public static void StyleButton(Button b, bool accent)
    {
        b.FlatStyle = FlatStyle.Flat; b.UseVisualStyleBackColor = false; b.Cursor = Cursors.Hand;
        b.FlatAppearance.BorderColor = accent ? Color.FromArgb(0, 150, 180) : Edge;
        b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(0, 105, 132) : Color.FromArgb(38, 48, 86);
        b.FlatAppearance.MouseDownBackColor = accent ? Color.FromArgb(0, 80, 100) : Color.FromArgb(30, 38, 70);
        b.BackColor = accent ? Color.FromArgb(0, 86, 110) : Panel; b.ForeColor = Fg;
    }
}

class MainForm : Form
{
    static readonly string[] ChName = { "Крен", "Тангаж", "Газ", "Рысканье", "Тумблер A", "Тумблер B", "CH7", "CH8" };

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint remove);
    bool closing;
    int frames; double fps; DateTime fpsT = DateTime.Now;   // measured redraw rate, shown in the header
    readonly Button calibBtn = new Button();
    readonly ComboBox inputBox = new ComboBox();
    readonly Font fTitle = Theme.F(23, true), fVer = Theme.F(11), fSub = Theme.F(12), fLabel = Theme.F(13), fValue = Theme.F(13, true), fSmall = Theme.F(11);
    Bitmap logo;
    float s = 1;                     // dpi scale
    float W, H;                      // logical client size
    RectangleF topToggle;            // "always on top" toggle hit area (logical)
    bool hoverToggle;
    double swA, swB;                 // animated switch knobs 0..1
    double bannerAlpha;              // banner fade
    string bannerText = "";
    readonly DateTime t0 = DateTime.Now;

    readonly TrailBuf trailL = new TrailBuf(), trailR = new TrailBuf();



    public MainForm()
    {
        Text = Program.AppName;
        using (var g = CreateGraphics()) s = g.DpiX / 96f;
        ClientSize = new Size((int)(820 * s), (int)(620 * s));
        MinimumSize = new Size((int)(720 * s), (int)(600 * s));
        BackColor = Theme.Bg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        try
        {
            var ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = ico;
            using (var big = new Icon(ico, 256, 256)) logo = big.ToBitmap();   // drawn scaled, created once
        }
        catch { }

        // calibration
        calibBtn.Text = "Калибровка…";
        Theme.StyleButton(calibBtn, true);
        calibBtn.Font = new Font(Theme.FontName, 9.75f);
        calibBtn.Size = new Size((int)(150 * s), (int)(34 * s));
        calibBtn.Click += (o, e) => { using (var f = new CalibForm()) f.ShowDialog(this); };
        Controls.Add(calibBtn);

        // input picker: "not selected" + every recording input in Windows (refreshed on open)
        inputBox.DropDownStyle = ComboBoxStyle.DropDownList;
        inputBox.FlatStyle = FlatStyle.Flat;
        inputBox.DrawMode = DrawMode.OwnerDrawFixed;
        inputBox.Font = new Font(Theme.FontName, 9.75f);
        inputBox.ItemHeight = (int)(22 * s);
        inputBox.BackColor = Theme.Panel; inputBox.ForeColor = Theme.Fg;
        inputBox.Width = (int)(320 * s);
        inputBox.DrawItem += DrawInputItem;
        inputBox.DropDown += (o, e) => FillInputs();
        inputBox.SelectionChangeCommitted += (o, e) =>
        {
            var d = inputBox.SelectedItem as WasapiCapture.Dev;
            Program.SelectedInput = d == null ? null : d.Id;
            Focus();
        };
        Controls.Add(inputBox);
        FillInputs();

        // window placement and "always on top" from last time
        TopMost = Program.AlwaysOnTop;
        RestoreBounds_();
        FormClosing += (o, e) => { SaveBounds(); };

        Resize += (o, e) => LayoutControls();
        LayoutControls();

        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--calib") >= 0)
            Shown += (o, e) => BeginInvoke(new Action(() => { using (var f = new CalibForm()) f.ShowDialog(this); }));

        // render loop: one frame per monitor refresh (60/144/240 Hz...), driven by the Windows compositor
        Application.Idle += OnIdle;
    }

    void RestoreBounds_()
    {
        var p = (Program.WindowBounds ?? "").Split(',');
        int x, y, w, h;
        if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
        {
            var r = new Rectangle(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
            foreach (var scr in Screen.AllScreens)
                if (scr.WorkingArea.IntersectsWith(r)) { StartPosition = FormStartPosition.Manual; Bounds = r; return; }
        }
        StartPosition = FormStartPosition.CenterScreen;
    }
    void SaveBounds()
    {
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        Program.WindowBounds = r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        Program.AlwaysOnTop = TopMost;
        Program.SaveSettings();
    }

    void LayoutControls()
    {
        int y = (int)(ClientSize.Height - 18 * s - 34 * s);
        calibBtn.Location = new Point((int)(ClientSize.Width - calibBtn.Width - 24 * s), y);
        inputBox.Location = new Point((int)(76 * s), y + (int)((34 * s - inputBox.Height) / 2));
        Invalidate();
    }

    void FillInputs()
    {
        string sel = Program.SelectedInput;
        inputBox.BeginUpdate();
        inputBox.Items.Clear();
        var none = new WasapiCapture.Dev { Id = null, Name = "— не выбрано —" };
        inputBox.Items.Add(none);
        object toSelect = none;
        foreach (var d in Program.Devices()) { inputBox.Items.Add(d); if (d.Id == sel) toSelect = d; }
        if (sel != null && toSelect == none) { var missing = new WasapiCapture.Dev { Id = sel, Name = "(выбранный вход не подключён)" }; inputBox.Items.Add(missing); toSelect = missing; }
        inputBox.SelectedItem = toSelect;
        inputBox.EndUpdate();
    }

    void DrawInputItem(object sender, DrawItemEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        bool editPart = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool hot = (e.State & DrawItemState.Selected) != 0 && !editPart;
        using (var b = new SolidBrush(hot ? Color.FromArgb(0, 86, 110) : Theme.Panel)) g.FillRectangle(b, e.Bounds);
        if (e.Index < 0) return;
        var d = inputBox.Items[e.Index] as WasapiCapture.Dev;
        bool none = d == null || d.Id == null;
        bool active = !none && d.Id == Program.SelectedInput && Program.SignalAlive;
        float dot = 7 * s, x = e.Bounds.X + 8 * s, cy = e.Bounds.Y + e.Bounds.Height / 2f;
        using (var b = new SolidBrush(none ? Theme.Faint : active ? Theme.Good : Theme.Dim)) g.FillEllipse(b, x, cy - dot / 2, dot, dot);
        var tr = new RectangleF(x + dot + 8 * s, e.Bounds.Y, e.Bounds.Width - dot - 20 * s, e.Bounds.Height);
        using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        using (var b = new SolidBrush(none ? Theme.Dim : Theme.Fg))
            g.DrawString(d == null ? "" : d.Name, inputBox.Font, b, tr, sf);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = topToggle.Contains(e.X / s, e.Y / s);
        if (h != hoverToggle) { hoverToggle = h; Cursor = h ? Cursors.Hand : Cursors.Default; }
        base.OnMouseMove(e);
    }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (topToggle.Contains(e.X / s, e.Y / s)) { TopMost = !TopMost; Program.AlwaysOnTop = TopMost; Program.SaveSettings(); }
        base.OnMouseClick(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { closing = true; Application.Idle -= OnIdle; base.OnFormClosed(e); }

    void OnIdle(object sender, EventArgs e)
    {
        MSG m;
        while (!closing && !PeekMessage(out m, IntPtr.Zero, 0, 0, 0))
        {
            if (WindowState == FormWindowState.Minimized || !Visible) { System.Threading.Thread.Sleep(50); continue; }
            Invalidate(); Update();
            if (DwmFlush() != 0) System.Threading.Thread.Sleep(4);   // compositor unavailable: ~240 fps cap
        }
    }

    // ---------------- drawing ----------------
    // Layout (logical units), computed once per frame from the window size.
    float top, S, midX, by, colW, fy;
    RectangleF left, right, ib;

    void ComputeLayout()
    {
        W = ClientSize.Width / s; H = ClientSize.Height / s;
        top = 120;
        float footer = 18 + 34 + 18, barsH = 3 * 32;
        float stickArea = H - top - barsH - footer - 52;
        S = Math.Max(140, Math.Min(stickArea, (W - 48 - 120) / 2));
        float gap = W - 48 - 2 * S;
        left = new RectangleF(24 + (gap - 120) / 4f, top, S, S);
        right = new RectangleF(W - 24 - S - (gap - 120) / 4f, top, S, S);
        midX = (left.Right + right.Left) / 2f;
        by = left.Bottom + 42;
        colW = (W - 48 - 32) / 2f;
        fy = H - 18 - 34;
        ib = new RectangleF(inputBox.Left / s - 4, inputBox.Top / s - 4, inputBox.Width / s + 8, inputBox.Height / s + 8);
        topToggle = new RectangleF(ib.Right + 22, fy + 5, 190, 24);
    }

    // Everything that does not move is painted once into a bitmap and reused every frame.
    Bitmap staticLayer; string staticKey = "";
    Bitmap glowCyan, glowDim, glowOrange;

    static Bitmap MakeGlow(int px, Color c, int alpha)
    {
        var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var path = new GraphicsPath())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            path.AddEllipse(0, 0, px - 1, px - 1);
            using (var pg = new PathGradientBrush(path) { CenterColor = Color.FromArgb(alpha, c), SurroundColors = new[] { Color.FromArgb(0, c) } }) g.FillPath(pg, path);
        }
        return bmp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        ComputeLayout();
        int n = Program.Channels;
        bool alive = Program.SignalAlive;

        if (glowCyan == null)
        {
            int px = (int)(56 * s);
            glowCyan = MakeGlow((int)(52 * s), Theme.Cyan, 110); glowDim = MakeGlow((int)(52 * s), Theme.Dim, 40); glowOrange = MakeGlow((int)(38 * s), Theme.Orange, 90);
        }
        string key = ClientSize.Width + "x" + ClientSize.Height + "|" + alive;
        if (staticLayer == null || key != staticKey)
        {
            if (staticLayer != null) staticLayer.Dispose();
            staticLayer = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);   // premultiplied: fastest to copy
            using (var sg = Graphics.FromImage(staticLayer))
            {
                sg.SmoothingMode = SmoothingMode.AntiAlias; sg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                sg.ScaleTransform(s, s);
                DrawStatic(sg, alive);
            }
            staticKey = key;
        }
        g.DrawImageUnscaled(staticLayer, 0, 0);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(s, s);
        DrawDynamic(g, n, alive);
    }

    void DrawStatic(Graphics g, bool alive)
    {
        // background: soft vertical gradient and a faint glow behind the header
        using (var lg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, H), Theme.Bg2, Theme.Bg)) g.FillRectangle(lg, 0, 0, W, H);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(-W * 0.2f, -H * 0.35f, W * 0.9f, H * 0.6f);
            using (var pg = new PathGradientBrush(path) { CenterColor = Color.FromArgb(22, 0, 200, 255), SurroundColors = new[] { Color.FromArgb(0, 0, 200, 255) } }) g.FillPath(pg, path);
        }
        // header
        if (logo != null) g.DrawImage(logo, new RectangleF(24, 17, 42, 42));
        using (var b = new SolidBrush(Theme.Fg)) g.DrawString(Program.AppName, fTitle, b, 74, 14);
        var tsz = g.MeasureString(Program.AppName, fTitle);
        using (var b = new SolidBrush(Theme.Faint)) g.DrawString("v" + Program.Version, fVer, b, 74 + tsz.Width - 2, 26);

        StickStatic(g, left, "Газ · Рысканье", alive);
        StickStatic(g, right, "Тангаж · Крен", alive);
        foreach (var sw in new[] { new { y = left.Top + S * 0.32f, name = "A" }, new { y = left.Top + S * 0.64f, name = "B" } })
            using (var b = new SolidBrush(Theme.Dim))
            {
                string tx = "Тумблер " + sw.name; var sz = g.MeasureString(tx, fSmall);
                g.DrawString(tx, fSmall, b, midX - sz.Width / 2, sw.y + 19);
            }
        for (int i = 0; i < 6; i++) BarStatic(g, BarX(i), BarY(i), colW, i, alive);

        // footer
        using (var p = new Pen(Color.FromArgb(120, Theme.Edge))) g.DrawLine(p, 24, fy - 14, W - 24, fy - 14);
        using (var b = new SolidBrush(Theme.Dim)) g.DrawString("Вход", fLabel, b, 24, fy + 8);
    }

    float BarX(int i) { return 24 + (i / 3) * (colW + 32); }
    float BarY(int i) { return by + (i % 3) * 32; }

    void DrawDynamic(Graphics g, int n, bool alive)
    {
        double t = (DateTime.Now - t0).TotalSeconds;
        bool fs = Program.failsafe && n > 0;
        Func<int, double> P = i => i < n ? Program.Shown(i) : (i == 2 ? 0 : 0.5);

        frames++;
        if ((DateTime.Now - fpsT).TotalSeconds >= 0.5) { fps = frames / (DateTime.Now - fpsT).TotalSeconds; frames = 0; fpsT = DateTime.Now; }
        var vs = g.MeasureString(Program.AppName, fTitle);
        using (var b = new SolidBrush(Theme.Faint)) g.DrawString(string.Format(CultureInfo.InvariantCulture, "{0:0} FPS", fps), fVer, b, 74 + vs.Width + 34, 26);
        string cur = Program.currentInputName;
        using (var b = new SolidBrush(Theme.Dim)) g.DrawString("FS-i6  →  vJoy" + (Program.inputOpen && cur != "" ? "   ·   " + cur : ""), fSub, b, 77, 44);

        // status chips
        float cx = W - 24;
        cx = Chip(g, cx, 22, Program.vjoyOk ? "vJoy" : "vJoy: нет", Program.vjoyOk ? Theme.Good : Theme.Bad, false, t);
        string lat = alive && Program.AudioLatency >= 0 ? string.Format(CultureInfo.InvariantCulture, "звук {0:0} мс", Program.AudioLatency) : "звук —";
        cx = Chip(g, cx, 22, lat, alive ? Theme.Cyan : Theme.Dim, false, t);
        cx = Chip(g, cx, 22, alive ? string.Format(CultureInfo.InvariantCulture, "{0:0} → {1:0} Гц", Program.PpmHz, Program.VJoyHz) : "— Гц", alive ? Theme.Cyan : Theme.Dim, false, t);
        cx = Chip(g, cx, 22, alive ? "Сигнал OK" : "Нет сигнала", alive ? Theme.Good : Theme.Bad, alive, t);

        // banner (fades in/out)
        string warn = null;
        if (!Program.vjoyOk) warn = Program.vjoyState + " — игры не увидят пульт, но стики здесь показываются.";
        if (!alive)
        {
            if (Program.inputOpen) warn = fs ? "Сигнал пропал: защита вернула стики в центр, газ в 0. Проверьте пульт и кабель." : "Нет сигнала с пульта: включите пульт и проверьте кабель, или выберите другой вход внизу.";
            else warn = Program.inputState;
        }
        if (warn != null) bannerText = warn;
        bannerAlpha += ((warn != null ? 1 : 0) - bannerAlpha) * 0.25;
        if (bannerAlpha > 0.02)
        {
            int a = (int)(255 * bannerAlpha);
            var r = new RectangleF(24, 76, W - 48, 34);
            using (var b = new SolidBrush(Color.FromArgb(a * 34 / 255, Theme.Warn))) Theme.FillRound(g, b, r, 9);
            using (var p = new Pen(Color.FromArgb(a * 120 / 255, Theme.Warn))) Theme.DrawRound(g, p, r, 9);
            using (var b = new SolidBrush(Color.FromArgb(a, Theme.Warn))) Theme.FillRound(g, b, new RectangleF(r.X + 1, r.Y + 7, 3, r.Height - 14), 1.5f);
            using (var b = new SolidBrush(Color.FromArgb(a, Theme.Warn)))
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(bannerText, fLabel, b, new RectangleF(r.X + 14, r.Y, r.Width - 22, r.Height), sf);
        }

        // sticks (mode 2: left = yaw X / throttle Y, right = roll X / pitch Y)
        var pl = StickPoint(left, P(3), P(2));
        var pr = StickPoint(right, P(0), P(1));
        double now = (DateTime.Now - t0).TotalSeconds;
        trailL.Add(pl, now); trailR.Add(pr, now);
        StickDynamic(g, left, pl, trailL,
            alive ? string.Format(CultureInfo.InvariantCulture, "газ {0,3:0}%   рыск. {1,3:0}%", P(2) * 100, P(3) * 100) : "газ —   рыск. —", alive, now);
        StickDynamic(g, right, pr, trailR,
            alive ? string.Format(CultureInfo.InvariantCulture, "танг. {0,3:0}%   крен {1,3:0}%", P(1) * 100, P(0) * 100) : "танг. —   крен —", alive, now);

        // switches (knobs slide smoothly)
        swA += ((P(4) > 0.5 ? 1 : 0) - swA) * 0.3; swB += ((P(5) > 0.5 ? 1 : 0) - swB) * 0.3;
        DrawSwitch(g, midX, left.Top + S * 0.32f, swA, alive && n > 4);
        DrawSwitch(g, midX, left.Top + S * 0.64f, swB, alive && n > 5);

        for (int i = 0; i < 6; i++) BarDynamic(g, BarX(i), BarY(i), colW, i, P(i), alive && i < n);

        // input box ring (pulses orange while nothing is chosen) and the "always on top" toggle
        bool needInput = Program.SelectedInput == null;
        Color ring = needInput ? Theme.Mix(Theme.Edge, Theme.Orange, 0.5 + 0.5 * Math.Sin(t * 4)) : (alive ? Color.FromArgb(0, 150, 180) : Theme.Edge);
        using (var p = new Pen(ring, needInput ? 1.6f : 1.2f)) Theme.DrawRound(g, p, ib, 7);
        DrawToggle(g, topToggle.X, fy + 8, TopMost, hoverToggle);
        using (var b = new SolidBrush(hoverToggle ? Theme.Fg : Theme.Dim)) g.DrawString("Поверх всех окон", fLabel, b, topToggle.X + 44, fy + 8);
    }

    PointF StickPoint(RectangleF r, double x, double y)
    {
        float pad = 14;
        return new PointF(r.Left + pad + (float)x * (r.Width - 2 * pad), r.Top + pad + (float)(1 - y) * (r.Height - 2 * pad));
    }

    // the stick panels look like in the earlier version: flat panel, 4x4 grid, one ring
    void StickStatic(Graphics g, RectangleF r, string title, bool alive)
    {
        using (var b = new SolidBrush(Theme.Panel)) Theme.FillRound(g, b, r, 18);
        using (var pen = new Pen(Theme.Edge, 1.5f)) Theme.DrawRound(g, pen, r, 18);
        using (var pen = new Pen(Theme.Grid, 1f))
            for (int k = 1; k < 4; k++)
            {
                float x = r.Left + r.Width * k / 4f, y = r.Top + r.Height * k / 4f;
                g.DrawLine(pen, x, r.Top + 10, x, r.Bottom - 10);
                g.DrawLine(pen, r.Left + 10, y, r.Right - 10, y);
            }
        using (var pen = new Pen(Color.FromArgb(70, Theme.Cyan), 1f))
        {
            float c = Math.Min(r.Width, r.Height) * 0.36f;
            g.DrawEllipse(pen, r.X + r.Width / 2 - c, r.Y + r.Height / 2 - c, 2 * c, 2 * c);
        }
        using (var b = new SolidBrush(Theme.Fg)) g.DrawString(title, fValue, b, r.Left + 4, r.Bottom + 8);
    }

    // stick dot with a game-style crosshair through it, a fading trail and a glow
    void StickDynamic(Graphics g, RectangleF r, PointF p, TrailBuf trail, string values, bool alive, double now)
    {
        Color dot = alive ? Theme.Cyan : Theme.Dim;
        var center = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);

        // crosshair: full-width / full-height lines through the dot, with small end markers on the edges
        using (var pen = new Pen(Color.FromArgb(alive ? 95 : 45, dot), 1f))
        {
            g.DrawLine(pen, r.Left + 6, p.Y, r.Right - 6, p.Y);
            g.DrawLine(pen, p.X, r.Top + 6, p.X, r.Bottom - 6);
        }
        using (var b = new SolidBrush(Color.FromArgb(alive ? 200 : 80, dot)))
        {
            g.FillPolygon(b, new[] { new PointF(r.Left + 1, p.Y - 5), new PointF(r.Left + 7, p.Y), new PointF(r.Left + 1, p.Y + 5) });
            g.FillPolygon(b, new[] { new PointF(r.Right - 1, p.Y - 5), new PointF(r.Right - 7, p.Y), new PointF(r.Right - 1, p.Y + 5) });
            g.FillPolygon(b, new[] { new PointF(p.X - 5, r.Top + 1), new PointF(p.X, r.Top + 7), new PointF(p.X + 5, r.Top + 1) });
            g.FillPolygon(b, new[] { new PointF(p.X - 5, r.Bottom - 1), new PointF(p.X, r.Bottom - 7), new PointF(p.X + 5, r.Bottom - 1) });
        }

        // line from the center to the dot
        using (var pen = new Pen(Color.FromArgb(90, dot), 2f)) g.DrawLine(pen, center, p);

        // trail: positions from the last 0.22 s (same length at any monitor refresh rate)
        trail.Draw(g, dot, now);

        g.DrawImage(alive ? glowCyan : glowDim, p.X - 26, p.Y - 26, 52, 52);
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, p.X - 9, p.Y - 9, 18, 18);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, p.X - 3.5f, p.Y - 3.5f, 7, 7);

        using (var b = new SolidBrush(Theme.Dim))
        {
            var sz = g.MeasureString(values, fLabel);
            g.DrawString(values, fLabel, b, r.Right - sz.Width - 2, r.Bottom + 9);
        }
    }

    // time-based trail of recent dot positions
    class TrailBuf
    {
        const int N = 256; const double Life = 0.22;
        readonly PointF[] pos = new PointF[N]; readonly double[] time = new double[N]; int head, count;
        public void Add(PointF p, double t) { pos[head] = p; time[head] = t; head = (head + 1) % N; if (count < N) count++; }
        public void Draw(Graphics g, Color c, double now)
        {
            for (int k = count - 1; k >= 1; k--)
            {
                int i = (head - 1 - k + N * 2) % N;
                double age = now - time[i];
                if (age > Life || age < 0) continue;
                float f = (float)(1 - age / Life);
                float rr = 2.5f + 6f * f;
                using (var b = new SolidBrush(Color.FromArgb((int)(10 + 100 * f * f), c))) g.FillEllipse(b, pos[i].X - rr, pos[i].Y - rr, 2 * rr, 2 * rr);
            }
        }
    }

    void DrawSwitch(Graphics g, float cx, float cy, double k, bool alive)
    {
        var r = new RectangleF(cx - 27, cy - 14, 54, 28);
        Color on = Theme.Orange;
        Color fill = alive ? Theme.Mix(Theme.Panel, Color.FromArgb(90, 60, 30), k) : Theme.Panel;
        using (var b = new SolidBrush(fill)) Theme.FillRound(g, b, r, 14);
        using (var p = new Pen(alive ? Theme.Mix(Theme.Edge, on, k) : Theme.Edge, 1.4f)) Theme.DrawRound(g, p, r, 14);
        float kx = (float)(r.Left + 3 + (r.Width - 28) * k);
        if (alive && k > 0.5) g.DrawImage(glowOrange, kx - 8, r.Top - 8, 38, 38);
        using (var b = new SolidBrush(alive ? Theme.Mix(Theme.Dim, on, k) : Theme.Faint)) g.FillEllipse(b, kx, r.Top + 3, 22, 22);
    }

    void BarStatic(Graphics g, float x, float y, float w, int ch, bool alive)
    {
        using (var b = new SolidBrush(Theme.Faint)) g.DrawString("CH" + (ch + 1), fSmall, b, x, y + 5);
        using (var b = new SolidBrush(alive ? Theme.Fg : Theme.Dim)) g.DrawString(ChName[ch], fLabel, b, x + 36, y + 3);
        float bx = x + 128, bw = w - 128 - 50, bh = 10, byy = y + 8;
        var track = new RectangleF(bx, byy, bw, bh);
        using (var b = new SolidBrush(Theme.Panel)) Theme.FillRound(g, b, track, 5);
        using (var pen = new Pen(Theme.Edge)) Theme.DrawRound(g, pen, track, 5);
    }

    void BarDynamic(Graphics g, float x, float y, float w, int ch, double p, bool alive)
    {
        float bx = x + 128, bw = w - 128 - 50, bh = 10, byy = y + 8;
        bool centered = ch == 0 || ch == 1 || ch == 3;
        if (alive)
        {
            Color c = ch >= 4 ? Theme.Orange : Theme.Cyan;
            RectangleF fill;
            if (centered)
            {
                float mid = bx + bw / 2, px = bx + (float)(bw * p);
                fill = new RectangleF(Math.Min(mid, px), byy, Math.Max(2, Math.Abs(px - mid)), bh);   // grows from the center
            }
            else fill = new RectangleF(bx, byy, Math.Max(bh, (float)(bw * p)), bh);
            using (var lg = new LinearGradientBrush(new RectangleF(bx, byy, bw, bh), Color.FromArgb(110, c), c, 0f)) Theme.FillRound(g, lg, fill, 5);
            float tipX = centered ? bx + (float)(bw * p) : fill.Right - 2;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, tipX - 3, byy + bh / 2 - 3, 6, 6);
        }
        if (centered) using (var pen = new Pen(Color.FromArgb(110, Theme.Fg))) g.DrawLine(pen, bx + bw / 2, byy - 3, bx + bw / 2, byy + bh + 3);
        using (var b = new SolidBrush(alive ? Theme.Fg : Theme.Dim))
        using (var sf = new StringFormat { Alignment = StringAlignment.Far })
            g.DrawString(alive ? string.Format(CultureInfo.InvariantCulture, "{0:0}%", p * 100) : "—", fValue, b, new RectangleF(x + w - 46, y + 2, 46, 20), sf);
    }

    void DrawToggle(Graphics g, float x, float y, bool on, bool hover)
    {
        var r = new RectangleF(x, y, 34, 18);
        using (var b = new SolidBrush(on ? Color.FromArgb(0, 105, 132) : Theme.Panel)) Theme.FillRound(g, b, r, 9);
        using (var p = new Pen(on ? Color.FromArgb(0, 170, 200) : (hover ? Theme.Dim : Theme.Edge), 1.2f)) Theme.DrawRound(g, p, r, 9);
        float kx = on ? r.Right - 16 : r.Left + 2;
        using (var b = new SolidBrush(on ? Color.White : Theme.Dim)) g.FillEllipse(b, kx, r.Top + 2, 14, 14);
    }

    // a rounded "pill" right-aligned at x; returns the x where the next pill should end
    float Chip(Graphics g, float rightX, float y, string text, Color c, bool pulse, double t)
    {
        var sz = g.MeasureString(text, fSub);
        var r = new RectangleF(rightX - sz.Width - 26, y, sz.Width + 26, 26);
        using (var b = new SolidBrush(Color.FromArgb(30, c))) Theme.FillRound(g, b, r, 13);
        using (var p = new Pen(Color.FromArgb(140, c))) Theme.DrawRound(g, p, r, 13);
        float d = 6, dx = r.X + 10, dy = r.Y + 10;
        if (pulse)
        {
            double ph = (t % 1.6) / 1.6; float rr = (float)(3 + 6 * ph);
            using (var b = new SolidBrush(Color.FromArgb((int)(120 * (1 - ph)), c))) g.FillEllipse(b, dx + d / 2 - rr, dy + d / 2 - rr, 2 * rr, 2 * rr);
        }
        using (var b = new SolidBrush(c)) g.FillEllipse(b, dx, dy, d, d);
        using (var b = new SolidBrush(Theme.Fg)) g.DrawString(text, fSub, b, r.X + 19, r.Y + 5);
        return r.X - 8;
    }
}