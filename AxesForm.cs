// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// "Оси" window, made for a first-time user: one row per stick/switch of the remote, in plain words.
// Each row shows what the game gets and has one switch, "Наоборот". Fine tuning (softness in the center,
// dead zone, which game axis) sits in the side panel for the selected row and can be ignored.
// Changes work immediately; "Готово" saves, "Отмена" restores.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

class AxesForm : Form
{
    static readonly Color Bg = Theme.Bg, Panel = Theme.Panel, PanelHi = Theme.PanelHi, Edge = Theme.Edge, Grid = Theme.Grid;
    static readonly Color Fg = Theme.Fg, Dim = Theme.Dim, Faint = Theme.Faint, Cyan = Theme.Cyan, Orange = Theme.Orange;
    // where each channel is on the radio (mode 2), following the channel layout
    static string Hint(int ch)
    {
        if (ch == Program.RollCh) return L.T("правый стик, влево-вправо", "right stick, left-right");
        if (ch == Program.PitchCh) return L.T("правый стик, вверх-вниз", "right stick, up-down");
        if (ch == Program.ThrCh) return L.T("левый стик, вверх-вниз", "left stick, up-down");
        if (ch == Program.YawCh) return L.T("левый стик, влево-вправо", "left stick, left-right");
        return ch < 6 ? L.T("тумблер", "switch") : L.T("доп. канал", "extra channel");
    }
    float s = 1;
    const float W = 960, H = 630, RowY = 112, RowX = 24, RowW = 616, PX = 664, PW = 272;

    readonly Font fTitle = Theme.F(20, true), fText = Theme.F(13), fSmall = Theme.F(12), fName = Theme.F(15, true), fHead = Theme.F(16, true), fTiny = Theme.F(11);
    readonly Button ok = new Button(), cancel = new Button(), reset = new Button();
    readonly Timer timer = new Timer();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly Program.AxisCfg[] orig;
    Program.AxisCfg[] cfg;
    readonly int rows;
    readonly float RowH;   // rows stretch to fill the height
    float Ry(int r) { return RowY + r * RowH + (RowH - 52) / 2; }
    readonly double[] lastIn = new double[8], activity = new double[8];
    int sel = 0, hoverRow = -1, hoverPart = 0, dragPart = 0;   // parts: 2 "Наоборот", 3 softness, 4 dead zone, 5 game axis

    public AxesForm()
    {
        Text = L.T("Оси", "Axes");
        using (var g = CreateGraphics()) s = g.DpiX / 96f;
        ClientSize = new Size((int)(W * s), (int)(H * s));
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Bg;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Theme.DarkTitleBar(Handle);   // the handle already exists (CreateGraphics above made it)

        orig = Program.Axes; cfg = Program.Axes;
        rows = Math.Max(6, Math.Min(8, Program.Channels));
        RowH = (540 + 6 - RowY) / rows;

        Style(ok, L.T("Готово", "Done"), 140, true); Style(cancel, L.T("Отмена", "Cancel"), 110, false); Style(reset, L.T("Вернуть как было по умолчанию", "Reset to defaults"), 250, false);
        ok.Location = new Point((int)(ClientSize.Width - 24 * s - ok.Width), (int)(ClientSize.Height - 24 * s - ok.Height));
        cancel.Location = new Point((int)(ok.Left - 10 * s - cancel.Width), ok.Top);
        reset.Location = new Point((int)(24 * s), ok.Top);
        ok.Click += (o, e) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; Close(); };
        reset.Click += (o, e) => { cfg = Program.DefaultAxes(); Apply(); };
        Controls.Add(ok); Controls.Add(cancel); Controls.Add(reset);
        AcceptButton = ok; CancelButton = cancel;

        menu.Renderer = new MainForm.DarkMenuRenderer();
        menu.ShowImageMargin = false;
        menu.Font = new Font("Segoe UI", 9.75f);

        timer.Interval = 15; timer.Tick += (o, e) => Tick(); timer.Start();
    }

    void Style(Button b, string t, int w, bool accent)
    {
        b.Text = t; Theme.StyleButton(b, accent);
        b.Font = new Font(Theme.FontName, 10.5f); b.Size = new Size((int)(w * s), (int)(36 * s));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        if (DialogResult == DialogResult.Cancel) Program.Axes = orig;   // "Отмена" (or Esc): back to how it was
        Program.SaveSettings();
        base.OnFormClosed(e);
    }

    void Apply() { Program.Axes = cfg; Invalidate(); }

    // the row of a moved stick lights up, so it is obvious which row is which
    void Tick()
    {
        bool alive = Program.SignalAlive;
        for (int ch = 0; ch < rows; ch++)
        {
            double v = alive && ch < Program.Channels ? Program.Shown(ch) : 0.5;
            if (Math.Abs(v - lastIn[ch]) > 0.004) activity[ch] = 1; else activity[ch] *= 0.96;
            lastIn[ch] = v;
        }
        Invalidate();
    }

    // which game axis this channel drives (-1 = none)
    int AxisOf(int ch) { for (int a = 0; a < 8; a++) if (cfg[a].Src == ch) return a; return -1; }
    static string AxisLabel(int a) { return a < 0 ? L.T("не используется", "not used") : L.T("ось ", "axis ") + Program.AxisNames[a]; }

    // ---------------- layout ----------------
    RectangleF RowRect(int r) { return new RectangleF(RowX, RowY + r * RowH, RowW, RowH - 6); }
    RectangleF BarRect(int r) { return new RectangleF(250, Ry(r) + 17, 200, 12); }
    RectangleF InvRect(int r) { return new RectangleF(512, Ry(r) + 14, 34, 18); }
    static RectangleF SoftRect() { return new RectangleF(PX + 18, 370, PW - 36, 20); }
    static RectangleF DzRect() { return new RectangleF(PX + 18, 446, PW - 36, 20); }
    static RectangleF GameAxisRect() { return new RectangleF(PX + 112, 494, PW - 130, 30); }

    // ---------------- painting ----------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(s, s);
        using (var lg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, H), Theme.Bg2, Bg)) g.FillRectangle(lg, 0, 0, W, H);

        bool alive = Program.SignalAlive;
        Str(g, L.T("Оси", "Axes"), fTitle, Fg, 24, 14);
        Str(g, alive ? L.T("Подвигайте стиками — строка подсветится, а полоска покажет, что видит игра.", "Move the sticks: the row lights up and the bar shows what the game sees.")
                     : L.T("Включите пульт, чтобы видеть движение стиков. Настраивать можно и без него.", "Turn on the radio to see the sticks move. You can set things up without it too."), fText, Dim, 24, 50);
        Str(g, L.T("Если в игре что-то работает наоборот — включите «Наоборот» в этой строке.", "If something works backwards in the game, turn on “Reverse” in that row."), fText, Dim, 24, 72);

        for (int r = 0; r < rows; r++) DrawRow(g, r, alive);
        DrawPanel(g, alive);
    }

    void DrawRow(Graphics g, int ch, bool alive)
    {
        int a = AxisOf(ch); var c = a >= 0 ? cfg[a] : null;
        var rr = RowRect(ch);
        double act = activity[ch];
        Color bg = ch == sel ? Color.FromArgb(28, 38, 70) : ch == hoverRow ? Color.FromArgb(22, 29, 56) : Color.FromArgb(18, 24, 46);
        using (var b = new SolidBrush(Theme.Mix(bg, Color.FromArgb(0, 70, 95), act * 0.6))) Theme.FillRound(g, b, rr, 10);
        using (var p = new Pen(ch == sel ? Color.FromArgb(0, 150, 180) : Theme.Mix(Edge, Cyan, act * 0.7), ch == sel ? 1.4f : 1)) Theme.DrawRound(g, p, rr, 10);

        // name in plain words
        Str(g, MainForm.ChName[ch], fName, c != null ? Fg : Dim, rr.X + 16, Ry(ch) + 5);
        Str(g, Hint(ch), fTiny, Faint, rr.X + 16, Ry(ch) + 26);

        // what the game gets
        var br = BarRect(ch);
        bool centered = Program.CenteredChannel(ch);
        using (var b = new SolidBrush(Panel)) Theme.FillRound(g, b, br, 6);
        using (var p = new Pen(Edge)) Theme.DrawRound(g, p, br, 6);
        float mid = br.X + br.Width / 2;
        if (centered) using (var p = new Pen(Color.FromArgb(90, Fg))) g.DrawLine(p, mid, br.Y - 3, mid, br.Bottom + 3);
        if (c == null) Str(g, L.T("не используется", "not used"), fSmall, Faint, br.X + 8, br.Y - 3);
        else if (alive && ch < Program.Channels)
        {
            double v = Program.AxisOut(a);
            float x = br.X + (float)(br.Width * v);
            var fill = centered ? new RectangleF(Math.Min(mid, x), br.Y, Math.Max(3, Math.Abs(x - mid)), br.Height) : new RectangleF(br.X, br.Y, Math.Max(10, x - br.X), br.Height);
            using (var b = new SolidBrush(Color.FromArgb(180, ch >= 4 ? Orange : Cyan))) Theme.FillRound(g, b, fill, 6);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x - 4, br.Y + 2, 8, 8);
            Str(g, ((int)Math.Round(v * 100)) + "%", fSmall, Fg, br.Right + 10, br.Y - 3);
        }

        // "Наоборот"
        var iv = InvRect(ch); bool on = c != null && c.Inv, hi = hoverRow == ch && hoverPart == 2;
        using (var b = new SolidBrush(on ? Color.FromArgb(0, 105, 132) : Panel)) Theme.FillRound(g, b, iv, 9);
        using (var p = new Pen(on ? Color.FromArgb(0, 170, 200) : hi ? Dim : Edge, 1.2f)) Theme.DrawRound(g, p, iv, 9);
        using (var b = new SolidBrush(on ? Color.White : c != null ? Dim : Faint)) g.FillEllipse(b, (on ? iv.X + 25 : iv.X + 9) - 7, iv.Y + 2, 14, 14);
        Str(g, L.T("Наоборот", "Reverse"), fText, c == null ? Faint : on || hi ? Fg : Dim, iv.Right + 8, iv.Y);
    }

    // fine tuning of the selected row (optional)
    void DrawPanel(Graphics g, bool alive)
    {
        int ch = sel, a = AxisOf(ch); var c = a >= 0 ? cfg[a] : null;
        var pr = new RectangleF(PX, RowY, PW, 540 - RowY);
        using (var b = new SolidBrush(Color.FromArgb(18, 24, 46))) Theme.FillRound(g, b, pr, 12);
        using (var p = new Pen(Edge)) Theme.DrawRound(g, p, pr, 12);
        Str(g, MainForm.ChName[ch], fHead, Fg, PX + 18, RowY + 12);
        Str(g, L.T("тонкая настройка, можно не трогать", "fine tuning, optional"), fTiny, Faint, PX + 18, RowY + 36);

        // curve: across = stick, up = what the game gets
        float S = 150, cx = PX + (PW - S) / 2, cy = RowY + 62, pad = 10, w = S - 2 * pad;
        var r = new RectangleF(cx, cy, S, S);
        using (var b = new SolidBrush(Panel)) Theme.FillRound(g, b, r, 10);
        using (var p = new Pen(Edge)) Theme.DrawRound(g, p, r, 10);
        using (var p = new Pen(Grid)) for (int k = 1; k < 4; k++) { float t = S * k / 4; g.DrawLine(p, cx + t, cy + 8, cx + t, cy + S - 8); g.DrawLine(p, cx + 8, cy + t, cx + S - 8, cy + t); }
        using (var p = new Pen(Color.FromArgb(50, Fg)) { DashStyle = DashStyle.Dash }) g.DrawLine(p, cx + pad, cy + S - pad, cx + S - pad, cy + pad);
        if (c == null) StrC(g, L.T("не используется", "not used"), fSmall, Dim, r);
        else
        {
            var pts = new PointF[81];
            for (int k = 0; k <= 80; k++) { double p = k / 80.0, o = Program.Curve(c, p); pts[k] = new PointF(cx + pad + (float)(p * w), cy + S - pad - (float)(o * w)); }
            using (var pen = new Pen(Cyan, 2.2f)) g.DrawLines(pen, pts);
            if (alive && ch < Program.Channels)
            {
                double p = Program.Shown(ch), o = Program.Curve(c, p);
                float px = cx + pad + (float)(p * w), py = cy + S - pad - (float)(o * w);
                using (var b = new SolidBrush(Color.FromArgb(60, Cyan))) g.FillEllipse(b, px - 11, py - 11, 22, 22);
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, px - 4.5f, py - 4.5f, 9, 9);
            }
        }
        StrC(g, L.T("стик →   ·   ↑ игра", "stick →   ·   ↑ game"), fTiny, Faint, new RectangleF(PX, cy + S + 2, PW, 18));

        bool centered = Program.CenteredChannel(ch);
        SliderBlock(g, SoftRect(), L.T("Мягкость в центре", "Softer center"), c != null ? c.Expo : 0, c != null ? ((int)Math.Round(c.Expo * 100)) + "%" : "—",
            centered ? L.T("мелкие движения у центра точнее", "finer small moves near center") : L.T("мягче в середине хода", "softer in the middle of travel"), c != null, hoverPart == 3);
        SliderBlock(g, DzRect(), L.T("Мёртвая зона", "Dead zone"), c != null ? c.Dz / 0.3 : 0, c != null ? ((int)Math.Round(c.Dz * 100)) + "%" : "—",
            centered ? L.T("сколько хода у центра не учитывать", "how much travel near center to ignore") : L.T("сколько хода снизу не учитывать", "how much travel at the bottom to ignore"), c != null, hoverPart == 4);

        // which game axis (for advanced users; usually left as is)
        Str(g, L.T("Ось в игре", "Game axis"), fText, Dim, PX + 18, 500);
        var gr = GameAxisRect(); bool hg = hoverPart == 5;
        using (var b = new SolidBrush(hg ? PanelHi : Panel)) Theme.FillRound(g, b, gr, 7);
        using (var p = new Pen(hg ? Cyan : Edge)) Theme.DrawRound(g, p, gr, 7);
        Str(g, AxisLabel(a), fText, a >= 0 ? Fg : Dim, gr.X + 10, gr.Y + 6);
        float ax = gr.Right - 14, ay = gr.Y + gr.Height / 2;
        using (var p = new Pen(hg ? Fg : Dim, 1.6f)) { g.DrawLine(p, ax - 4, ay - 2, ax, ay + 2); g.DrawLine(p, ax, ay + 2, ax + 4, ay - 2); }
    }

    void SliderBlock(Graphics g, RectangleF r, string label, double v, string value, string hint, bool enabled, bool hover)
    {
        Str(g, label, fText, enabled ? Fg : Dim, r.X, r.Y - 22);
        var sz = g.MeasureString(value, fText);
        Str(g, value, fText, enabled && v > 0 ? Cyan : Dim, r.Right - sz.Width + 4, r.Y - 22);
        float ty = r.Y + r.Height / 2;
        var track = new RectangleF(r.X, ty - 3, r.Width, 6);
        using (var b = new SolidBrush(Panel)) Theme.FillRound(g, b, track, 3);
        using (var p = new Pen(Edge)) Theme.DrawRound(g, p, track, 3);
        float kx = r.X + (float)(r.Width * Math.Max(0, Math.Min(1, v)));
        if (kx - r.X > 1) using (var b = new SolidBrush(Color.FromArgb(150, enabled ? Cyan : Faint))) Theme.FillRound(g, b, new RectangleF(r.X, ty - 3, kx - r.X, 6), 3);
        float kr = hover ? 8 : 7;
        using (var b = new SolidBrush(enabled ? (hover ? Color.White : Fg) : Faint)) g.FillEllipse(b, kx - kr, ty - kr, kr * 2, kr * 2);
        Str(g, hint, fTiny, Faint, r.X, r.Bottom + 2);
    }

    static void Str(Graphics g, string t, Font f, Color c, float x, float y) { using (var b = new SolidBrush(c)) g.DrawString(t, f, b, x, y); }
    static void StrC(Graphics g, string t, Font f, Color c, RectangleF r)
    {
        using (var b = new SolidBrush(c)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(t, f, b, r, sf);
    }

    // ---------------- mouse ----------------
    int HitRow(float x, float y) { for (int r = 0; r < rows; r++) if (RowRect(r).Contains(x, y)) return r; return -1; }
    int HitPart(int row, float x, float y)
    {
        if (row >= 0) { var iv = InvRect(row); iv.Width += 80; iv.Inflate(6, 8); return iv.Contains(x, y) ? 2 : 0; }
        var sr = SoftRect(); sr.Inflate(8, 6); if (sr.Contains(x, y)) return 3;
        var dr = DzRect(); dr.Inflate(8, 6); if (dr.Contains(x, y)) return 4;
        if (GameAxisRect().Contains(x, y)) return 5;
        return 0;
    }

    void SetSlider(int part, float x)
    {
        int a = AxisOf(sel); if (a < 0) return;
        var rect = part == 3 ? SoftRect() : DzRect();
        double v = Math.Max(0, Math.Min(1, (x - rect.X) / rect.Width));
        if (part == 3) cfg[a].Expo = Math.Round(v, 2); else cfg[a].Dz = Math.Round(v * 0.3, 2);
        Apply();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        float x = e.X / s, y = e.Y / s;
        if (dragPart != 0) { SetSlider(dragPart, x); return; }
        hoverRow = HitRow(x, y); hoverPart = HitPart(hoverRow, x, y);
        Cursor = hoverRow >= 0 || hoverPart != 0 ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hoverRow = -1; hoverPart = 0; base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { base.OnMouseDown(e); return; }
        float x = e.X / s, y = e.Y / s;
        int r = HitRow(x, y), part = HitPart(r, x, y);
        if (r >= 0)
        {
            sel = r;
            int a = AxisOf(r);
            if (part == 2 && a >= 0) { cfg[a].Inv = !cfg[a].Inv; Apply(); }
        }
        else if ((part == 3 || part == 4) && AxisOf(sel) >= 0)
        {
            int a = AxisOf(sel);
            if (e.Clicks == 2) { if (part == 3) cfg[a].Expo = 0; else cfg[a].Dz = 0; Apply(); }
            else { dragPart = part; Capture = true; SetSlider(part, x); }
        }
        else if (part == 5) OpenAxisMenu();
        Invalidate();
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { dragPart = 0; Capture = false; base.OnMouseUp(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int a = AxisOf(sel);
        if (a >= 0 && (hoverPart == 3 || hoverPart == 4))
        {
            int d = Math.Sign(e.Delta);
            if (hoverPart == 3) cfg[a].Expo = Math.Max(0, Math.Min(1, Math.Round(cfg[a].Expo + d * 0.05, 2)));
            else cfg[a].Dz = Math.Max(0, Math.Min(0.3, Math.Round(cfg[a].Dz + d * 0.01, 2)));
            Apply();
        }
        base.OnMouseWheel(e);
    }

    // choose the game axis for the selected row; the two rows swap places (settings travel with the stick)
    void OpenAxisMenu()
    {
        menu.Items.Clear();
        int ch = sel, cur = AxisOf(ch);
        for (int t = 0; t < 8; t++)
        {
            int target = t;
            int other = cfg[t].Src;
            string busy = other >= 0 && other != ch && other < MainForm.ChName.Length ? L.T("   (сейчас: ", "   (now: ") + MainForm.ChName[other] + ")" : "";
            var it = new ToolStripMenuItem((t == cur ? "●  " : "    ") + L.T("ось ", "axis ") + Program.AxisNames[t] + busy);
            it.ForeColor = Program.AxisExists(t) || !Program.vjoyOk ? Fg : Dim;
            if (t == cur) it.Font = new Font(menu.Font, FontStyle.Bold);
            it.Click += (o, e) =>
            {
                if (cur == target) return;
                if (cur >= 0) { var tmp = cfg[cur]; cfg[cur] = cfg[target]; cfg[target] = tmp; }
                else cfg[target] = new Program.AxisCfg { Src = ch };
                Apply();
            };
            menu.Items.Add(it);
        }
        menu.Items.Add(new ToolStripSeparator());
        var off = new ToolStripMenuItem((cur < 0 ? "●  " : "    ") + L.T("не использовать", "don't use"));
        off.ForeColor = Dim;
        off.Click += (o, e) => { if (cur >= 0) { cfg[cur] = new Program.AxisCfg { Src = -1 }; Apply(); } };
        menu.Items.Add(off);
        var gr = GameAxisRect();
        menu.Show(this, new Point((int)(gr.X * s), (int)(gr.Bottom * s + 2)));
    }
}

