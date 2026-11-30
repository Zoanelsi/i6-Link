// FlySky FPV window: two virtual sticks, channel bars, status. Redraws ~60 times a second.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

class MainForm : Form
{
    // ---- theme ----
    static readonly Color Bg = Color.FromArgb(14, 18, 36);
    static readonly Color Panel = Color.FromArgb(24, 30, 56);
    static readonly Color PanelEdge = Color.FromArgb(44, 54, 92);
    static readonly Color Grid = Color.FromArgb(38, 48, 82);
    static readonly Color Fg = Color.FromArgb(226, 232, 245);
    static readonly Color Dim = Color.FromArgb(128, 140, 175);
    static readonly Color Cyan = Color.FromArgb(0, 225, 255);
    static readonly Color Orange = Color.FromArgb(255, 140, 30);
    static readonly Color Good = Color.FromArgb(60, 220, 130);
    static readonly Color Bad = Color.FromArgb(255, 85, 95);
    static readonly Color Warn = Color.FromArgb(255, 190, 60);

    static readonly string[] ChName = { "Крен", "Тангаж", "Газ", "Рысканье", "Тумблер A", "Тумблер B", "CH7", "CH8" };

    readonly Timer timer = new Timer();
    readonly Button resetBtn = new Button();
    readonly CheckBox topBox = new CheckBox();
    readonly ComboBox inputBox = new ComboBox();
    readonly Label inputLabel = new Label();
    readonly Font fTitle = new Font("Segoe UI Semibold", 17f);
    readonly Font fSub = new Font("Segoe UI", 9f);
    readonly Font fLabel = new Font("Segoe UI", 9.5f);
    readonly Font fValue = new Font("Segoe UI Semibold", 10f);
    readonly Font fBig = new Font("Segoe UI Semibold", 12f);
    Icon appIcon;

    // trails for the stick dots
    const int TrailLen = 14;
    readonly PointF[] trailL = new PointF[TrailLen], trailR = new PointF[TrailLen];
    int trailPos;

    public MainForm()
    {
        Text = "FlySky FPV";
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(700, 560);
        BackColor = Bg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = appIcon; } catch { }

        resetBtn.Text = "Калибровка…";
        resetBtn.FlatStyle = FlatStyle.Flat;
        resetBtn.FlatAppearance.BorderColor = PanelEdge;
        resetBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 50, 90);
        resetBtn.BackColor = Panel; resetBtn.ForeColor = Fg;
        resetBtn.Font = fLabel; resetBtn.Size = new Size(150, 32);
        resetBtn.Cursor = Cursors.Hand;
        resetBtn.Click += (s, e) => { using (var f = new CalibForm()) f.ShowDialog(this); };
        Controls.Add(resetBtn);

        // input picker: Auto + every recording input in Windows (refreshed each time it opens)
        inputLabel.Text = "Вход:"; inputLabel.ForeColor = Dim; inputLabel.BackColor = Bg; inputLabel.Font = fLabel; inputLabel.AutoSize = true;
        Controls.Add(inputLabel);
        inputBox.DropDownStyle = ComboBoxStyle.DropDownList;
        inputBox.FlatStyle = FlatStyle.Flat;
        inputBox.BackColor = Panel; inputBox.ForeColor = Fg; inputBox.Font = fLabel; inputBox.Width = 300;
        inputBox.DropDown += (s, e) => FillInputs();
        inputBox.SelectionChangeCommitted += (s, e) =>
        {
            var d = inputBox.SelectedItem as WasapiCapture.Dev;
            Program.SelectedInput = d == null || d.Id == null ? null : d.Id;
        };
        Controls.Add(inputBox);
        FillInputs();

        topBox.Text = "Поверх всех окон";
        topBox.ForeColor = Dim; topBox.BackColor = Bg; topBox.Font = fLabel; topBox.AutoSize = true;
        topBox.CheckedChanged += (s, e) => TopMost = topBox.Checked;
        Controls.Add(topBox);

        Resize += (s, e) => LayoutControls();
        LayoutControls();

        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--calib") >= 0)
            Shown += (s, e) => BeginInvoke(new Action(() =>
            {
                try { using (var f = new CalibForm()) f.ShowDialog(this); }
                catch (Exception ex) { System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.txt"), ex.ToString()); }
            }));
        timer.Interval = 15;
        timer.Tick += (s, e) => Invalidate();
        timer.Start();
    }

    void LayoutControls()
    {
        int y = ClientSize.Height - 18 - 32;
        resetBtn.Location = new Point(ClientSize.Width - resetBtn.Width - 24, y);
        inputLabel.Location = new Point(24, y + 7);
        inputBox.Location = new Point(70, y + 4);
        topBox.Location = new Point(inputBox.Right + 20, y + 6);
    }

    void FillInputs()
    {
        string sel = Program.SelectedInput;
        inputBox.BeginUpdate();
        inputBox.Items.Clear();
        var auto = new WasapiCapture.Dev { Id = null, Name = "Авто — найти пульт самому" };
        inputBox.Items.Add(auto);
        object toSelect = auto;
        foreach (var d in Program.Devices()) { inputBox.Items.Add(d); if (d.Id == sel) toSelect = d; }
        if (sel != null && toSelect == auto) { var missing = new WasapiCapture.Dev { Id = sel, Name = "(выбранный вход не подключён)" }; inputBox.Items.Add(missing); toSelect = missing; }
        inputBox.SelectedItem = toSelect;
        inputBox.EndUpdate();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { timer.Stop(); base.OnFormClosed(e); }

    // ---------------- drawing ----------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        int W = ClientSize.Width, H = ClientSize.Height;

        int n = Program.Channels;
        Func<int, double> P = i => i < n ? Program.Shown(i) : 0.5;
        bool alive = Program.SignalAlive;

        // header
        if (appIcon != null) g.DrawIcon(new Icon(appIcon, 40, 40), new Rectangle(24, 18, 40, 40));
        using (var b = new SolidBrush(Fg)) g.DrawString("FlySky FPV", fTitle, b, 72, 14);
        string cur = Program.currentInputName;
        using (var b = new SolidBrush(Dim)) g.DrawString("FS-i6  →  vJoy" + (alive && cur != "" ? "   ·   " + cur : ""), fSub, b, 75, 44);

        // status chips (right side of the header)
        float cx = W - 24;
        cx = Chip(g, cx, 22, Program.vjoyOk ? "vJoy" : "vJoy: нет", Program.vjoyOk ? Good : Bad);
        string lat = Program.AudioLatency >= 0 ? string.Format(CultureInfo.InvariantCulture, "звук {0:0} мс", Program.AudioLatency) : "звук —";
        cx = Chip(g, cx, 22, lat, alive ? Cyan : Dim);
        cx = Chip(g, cx, 22, alive ? string.Format(CultureInfo.InvariantCulture, "{0:0} Гц → {1:0} Гц", Program.PpmHz, Program.VJoyHz) : "— Гц", alive ? Cyan : Dim);
        cx = Chip(g, cx, 22, alive ? "Сигнал OK" : "Нет сигнала", alive ? Good : Bad);

        // warning banner
        string warn = null;
        if (!Program.vjoyOk) warn = Program.vjoyState + " — игры не увидят пульт, но стики здесь показываются.";
        if (!alive)
        {
            string inp = Program.inputState;
            warn = inp.StartsWith("Вход:") ? "Нет сигнала с пульта: включите пульт и проверьте кабель (или выберите другой вход внизу)." : inp;
        }
        int top = 76;
        if (warn != null)
        {
            var r = new RectangleF(24, top, W - 48, 34);
            using (var b = new SolidBrush(Color.FromArgb(40, Warn))) FillRound(g, b, r, 8);
            using (var p = new Pen(Color.FromArgb(140, Warn))) DrawRound(g, p, r, 8);
            using (var b = new SolidBrush(Warn)) g.DrawString("⚠  " + warn, fLabel, b, r.X + 12, r.Y + 8);
            top += 44;
        }

        // sticks (mode 2: left = yaw X / throttle Y, right = roll X / pitch Y)
        int barsH = 3 * 34 + 20, bottomReserve = 18 + 32 + 16;
        int stickArea = H - top - barsH - bottomReserve - 40;
        int S = Math.Max(140, Math.Min(stickArea, (W - 48 - 60) / 2));
        float gap = W - 48 - 2 * S;
        var left = new RectangleF(24 + (gap - 60) / 4f, top + 8, S, S);
        var right = new RectangleF(W - 24 - S - (gap - 60) / 4f, top + 8, S, S);
        var pl = StickPoint(left, P(3), P(2));
        var pr = StickPoint(right, P(0), P(1));
        trailL[trailPos] = pl; trailR[trailPos] = pr; trailPos = (trailPos + 1) % TrailLen;
        DrawStick(g, left, pl, trailL, "Газ / Рысканье", alive ? string.Format(CultureInfo.InvariantCulture, "газ {0:0}%   рыск. {1:0}%", P(2) * 100, P(3) * 100) : "газ —   рыск. —", alive);
        DrawStick(g, right, pr, trailR, "Тангаж / Крен", alive ? string.Format(CultureInfo.InvariantCulture, "танг. {0:0}%   крен {1:0}%", P(1) * 100, P(0) * 100) : "танг. —   крен —", alive);

        // switches between the sticks
        float midX = (left.Right + right.Left) / 2f;
        DrawSwitch(g, midX, left.Top + S * 0.30f, "A", P(4) > 0.5, alive && n > 4);
        DrawSwitch(g, midX, left.Top + S * 0.62f, "B", P(5) > 0.5, alive && n > 5);

        // channel bars: two columns x 3 rows
        float by = left.Bottom + 44;
        float colW = (W - 48 - 24) / 2f;
        for (int i = 0; i < 6; i++)
        {
            int col = i / 3, row = i % 3;
            DrawBar(g, 24 + col * (colW + 24), by + row * 34, colW, i, P(i), alive && i < n);
        }
    }

    PointF StickPoint(RectangleF r, double x, double y)
    {
        float pad = 14;
        return new PointF(r.Left + pad + (float)x * (r.Width - 2 * pad), r.Top + pad + (float)(1 - y) * (r.Height - 2 * pad));
    }

    void DrawStick(Graphics g, RectangleF r, PointF p, PointF[] trail, string title, string values, bool alive)
    {
        using (var b = new SolidBrush(Panel)) FillRound(g, b, r, 18);
        using (var pen = new Pen(PanelEdge, 1.5f)) DrawRound(g, pen, r, 18);
        // grid
        using (var pen = new Pen(Grid, 1f))
        {
            for (int k = 1; k < 4; k++)
            {
                float x = r.Left + r.Width * k / 4f, y = r.Top + r.Height * k / 4f;
                g.DrawLine(pen, x, r.Top + 10, x, r.Bottom - 10);
                g.DrawLine(pen, r.Left + 10, y, r.Right - 10, y);
            }
        }
        using (var pen = new Pen(Color.FromArgb(70, Cyan), 1f))
        {
            float c = Math.Min(r.Width, r.Height) * 0.36f;
            g.DrawEllipse(pen, r.X + r.Width / 2 - c, r.Y + r.Height / 2 - c, 2 * c, 2 * c);
        }
        // line from center to the dot
        var center = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
        Color dot = alive ? Cyan : Dim;
        using (var pen = new Pen(Color.FromArgb(90, dot), 2f)) g.DrawLine(pen, center, p);
        // trail
        for (int k = 0; k < TrailLen; k++)
        {
            int idx = (trailPos + k) % TrailLen; var tp = trail[idx];
            if (tp.IsEmpty) continue;
            int a = 10 + k * 8; float rr = 3 + k * 0.4f;
            using (var b = new SolidBrush(Color.FromArgb(Math.Min(a, 120), dot))) g.FillEllipse(b, tp.X - rr, tp.Y - rr, 2 * rr, 2 * rr);
        }
        // glow + dot
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(p.X - 26, p.Y - 26, 52, 52);
            using (var pg = new PathGradientBrush(path) { CenterColor = Color.FromArgb(alive ? 110 : 40, dot), SurroundColors = new[] { Color.FromArgb(0, dot) } })
                g.FillPath(pg, path);
        }
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, p.X - 9, p.Y - 9, 18, 18);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, p.X - 3.5f, p.Y - 3.5f, 7, 7);
        // captions
        using (var b = new SolidBrush(Fg)) g.DrawString(title, fValue, b, r.Left + 4, r.Bottom + 6);
        using (var b = new SolidBrush(Dim))
        {
            var sz = g.MeasureString(values, fLabel);
            g.DrawString(values, fLabel, b, r.Right - sz.Width - 2, r.Bottom + 7);
        }
    }

    void DrawSwitch(Graphics g, float cx, float cy, string name, bool on, bool alive)
    {
        var r = new RectangleF(cx - 26, cy - 14, 52, 28);
        Color c = !alive ? Dim : on ? Orange : PanelEdge;
        using (var b = new SolidBrush(Color.FromArgb(on && alive ? 70 : 255, on && alive ? Orange : Panel))) FillRound(g, b, r, 14);
        using (var p = new Pen(c, 1.5f)) DrawRound(g, p, r, 14);
        float kx = on ? r.Right - 25 : r.Left + 3;
        using (var b = new SolidBrush(on && alive ? Orange : Dim)) g.FillEllipse(b, kx, r.Top + 3, 22, 22);
        using (var b = new SolidBrush(Dim))
        {
            string t = "Тумблер " + name;
            var sz = g.MeasureString(t, fSub);
            g.DrawString(t, fSub, b, cx - sz.Width / 2, r.Bottom + 4);
        }
    }

    void DrawBar(Graphics g, float x, float y, float w, int ch, double p, bool alive)
    {
        using (var b = new SolidBrush(Dim)) g.DrawString("CH" + (ch + 1), fSub, b, x, y + 4);
        using (var b = new SolidBrush(Fg)) g.DrawString(ChName[ch], fLabel, b, x + 38, y + 3);
        float bx = x + 130, bw = w - 130 - 52, bh = 12, byy = y + 7;
        var track = new RectangleF(bx, byy, bw, bh);
        using (var b = new SolidBrush(Panel)) FillRound(g, b, track, 6);
        using (var pen = new Pen(PanelEdge)) DrawRound(g, pen, track, 6);
        if (alive)
        {
            float fw = Math.Max(bh, (float)(bw * p));
            var fill = new RectangleF(bx, byy, fw, bh);
            Color c = ch >= 4 ? Orange : Cyan;
            using (var lg = new LinearGradientBrush(new PointF(bx, 0), new PointF(bx + bw, 0), Color.FromArgb(120, c), c)) FillRound(g, lg, fill, 6);
        }
        if (ch == 0 || ch == 1 || ch == 3)
            using (var pen = new Pen(Color.FromArgb(90, Fg))) g.DrawLine(pen, bx + bw / 2, byy - 3, bx + bw / 2, byy + bh + 3);
        using (var b = new SolidBrush(alive ? Fg : Dim))
        {
            string v = alive ? string.Format(CultureInfo.InvariantCulture, "{0:0}%", p * 100) : "—";
            var sz = g.MeasureString(v, fValue);
            g.DrawString(v, fValue, b, x + w - sz.Width, y + 2);
        }
    }

    // a rounded "pill" right-aligned at x; returns the x where the next pill should end
    float Chip(Graphics g, float rightX, float y, string text, Color c)
    {
        var sz = g.MeasureString(text, fSub);
        var r = new RectangleF(rightX - sz.Width - 26, y, sz.Width + 26, 26);
        using (var b = new SolidBrush(Color.FromArgb(36, c))) FillRound(g, b, r, 13);
        using (var p = new Pen(Color.FromArgb(150, c))) DrawRound(g, p, r, 13);
        using (var b = new SolidBrush(c)) g.FillEllipse(b, r.X + 9, r.Y + 10, 6, 6);
        using (var b = new SolidBrush(Fg)) g.DrawString(text, fSub, b, r.X + 18, r.Y + 5);
        return r.X - 8;
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }
    static void FillRound(Graphics g, Brush b, RectangleF r, float rad) { using (var p = Round(r, rad)) g.FillPath(b, p); }
    static void DrawRound(Graphics g, Pen pen, RectangleF r, float rad) { using (var p = Round(r, rad)) g.DrawPath(pen, p); }
}
