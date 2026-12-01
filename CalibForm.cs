// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Step-by-step calibration: centers -> stick extremes -> switches -> save.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

class CalibForm : Form
{
    static readonly Color Bg = Theme.Bg, Panel = Theme.Panel, Edge = Theme.Edge, Fg = Theme.Fg, Dim = Theme.Dim;
    static readonly Color Cyan = Theme.Cyan, Orange = Theme.Orange, Good = Theme.Good, Bad = Theme.Bad;
    float s = 1;   // dpi scale; painting is done in 96-dpi units
    static string[] ChName { get { return MainForm.ChName; } }

    readonly Font fTitle = Theme.F(20, true), fText = Theme.F(14), fSmall = Theme.F(12), fVal = Theme.F(13, true);
    readonly Button next = new Button(), back = new Button(), cancel = new Button();
    readonly Timer timer = new Timer();

    int step;                 // 0 intro, 1 center, 2 sticks, 3 switches, 4 done
    int n;                    // channel count
    double[] min = new double[8], max = new double[8], center = new double[8];
    double[] sum = new double[8]; int sumCount;
    DateTime measureStart; bool measuring;

    public CalibForm()
    {
        Text = L.T("Калибровка пульта", "Radio calibration");
        using (var g = CreateGraphics()) s = g.DpiX / 96f;
        ClientSize = new Size((int)(600 * s), (int)(470 * s));
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Bg; DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        Style(next, L.T("Начать", "Start"), 150, true); Style(back, L.T("Назад", "Back"), 110, false); Style(cancel, L.T("Отмена", "Cancel"), 110, false);
        next.Location = new Point((int)(ClientSize.Width - 24 * s - next.Width), (int)(ClientSize.Height - 24 * s - next.Height));
        back.Location = new Point((int)(next.Left - 10 * s - back.Width), next.Top);
        cancel.Location = new Point((int)(24 * s), next.Top);
        next.Click += (o, e) => Next();
        back.Click += (o, e) => { if (step > 0) { step--; measuring = false; EnterStep(); } };
        cancel.Click += (o, e) => Close();
        Controls.Add(next); Controls.Add(back); Controls.Add(cancel);

        Theme.DarkTitleBar(Handle);   // the handle already exists (CreateGraphics above made it)
        Program.calibrating = true;
        timer.Interval = 15; timer.Tick += (o, e) => Tick(); timer.Start();
        EnterStep();
    }

    void Style(Button b, string t, int w, bool accent)
    {
        b.Text = t; Theme.StyleButton(b, accent);
        b.Font = new Font(Theme.FontName, 10.5f); b.Size = new Size((int)(w * s), (int)(36 * s));
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { timer.Stop(); Program.calibrating = false; base.OnFormClosed(e); }

    bool Alive { get { return Program.SignalAlive && Program.Channels >= 4; } }

    // called when a step is entered
    void EnterStep()
    {
        back.Visible = step > 0 && step < 4;
        switch (step)
        {
            case 0: next.Text = L.T("Начать", "Start"); break;
            case 1: next.Text = L.T("Замерить", "Measure"); measuring = false; break;
            case 2:
                next.Text = L.T("Дальше", "Next");
                for (int i = 0; i < 8; i++) { min[i] = 9999; max[i] = 0; }
                break;
            case 3: next.Text = L.T("Дальше", "Next"); for (int i = 4; i < 8; i++) { min[i] = 9999; max[i] = 0; } break;
            case 4: next.Text = L.T("Сохранить", "Save"); break;
        }
        Invalidate();
    }

    void Next()
    {
        if (step == 0) { if (!Alive) return; n = Math.Min(Program.Channels, 8); step = 1; EnterStep(); return; }
        if (step == 1)
        {
            // start a 2 s measurement of centers
            for (int i = 0; i < 8; i++) sum[i] = 0; sumCount = 0;
            measureStart = DateTime.Now; measuring = true; next.Enabled = false;
            return;
        }
        if (step == 2) { if (!SticksDone() && MessageBox.Show(this, L.T("Похоже, не все стики довели до упора. Всё равно продолжить?", "Looks like not all sticks reached their ends. Continue anyway?"), L.T("Калибровка", "Calibration"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return; step = 3; EnterStep(); return; }
        if (step == 3) { step = 4; EnterStep(); return; }
        if (step == 4)
        {
            var mn = new double[8]; var mx = new double[8]; var ce = new double[8];
            for (int i = 0; i < n; i++)
            {
                bool measured = max[i] - min[i] > 300;
                mn[i] = measured ? min[i] : 1000; mx[i] = measured ? max[i] : 2000;
                ce[i] = Program.CenteredChannel(i) ? center[i] : (mn[i] + mx[i]) / 2;
            }
            Program.ApplyCalibration(mn, mx, ce, n);
            DialogResult = DialogResult.OK; Close();
        }
    }

    void Tick()
    {
        if (Alive)
        {
            int c = Math.Min(Program.Channels, 8);
            if (step == 1 && measuring)
            {
                for (int i = 0; i < c; i++) sum[i] += Program.RawUs(i);
                sumCount++;
                if ((DateTime.Now - measureStart).TotalSeconds >= 2)
                {
                    measuring = false; next.Enabled = true;
                    for (int i = 0; i < c; i++) center[i] = sum[i] / Math.Max(1, sumCount);
                    step = 2; EnterStep();
                }
            }
            if (step == 2) for (int i = 0; i < 4 && i < c; i++) { double v = Program.RawUs(i); if (v > 700 && v < 2300) { min[i] = Math.Min(min[i], v); max[i] = Math.Max(max[i], v); } }
            if (step == 3) for (int i = 4; i < c; i++) { double v = Program.RawUs(i); if (v > 700 && v < 2300) { min[i] = Math.Min(min[i], v); max[i] = Math.Max(max[i], v); } }
        }
        if (step == 0) next.Enabled = Alive;
        Invalidate();
    }

    // a stick is "done" when it went at least ~85% of the way to both ends from its center (throttle: 85% of its travel)
    bool ChannelDone(int i)
    {
        if (max[i] < min[i]) return false;
        if (Program.IsThrottle(i)) return max[i] - min[i] > 850;
        return center[i] - min[i] > 400 && max[i] - center[i] > 400;
    }
    bool SticksDone() { for (int i = 0; i < 4; i++) if (!ChannelDone(i)) return false; return true; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(s, s);
        using (var lg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, ClientSize.Height / s), Theme.Bg2, Theme.Bg)) g.FillRectangle(lg, 0, 0, ClientSize.Width / s, ClientSize.Height / s);
        int W = (int)(ClientSize.Width / s);
        // step dots
        string[] names = { L.T("Начало", "Start"), L.T("Центр", "Center"), L.T("Стики", "Sticks"), L.T("Тумблеры", "Switches"), L.T("Готово", "Done") };
        float sx = 24, sw = (W - 48) / 5f;
        for (int i = 0; i < 5; i++)
        {
            Color c = i < step ? Good : i == step ? Cyan : Edge;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, sx + i * sw, 20, 12, 12);
            using (var b = new SolidBrush(i == step ? Fg : Dim)) g.DrawString(names[i], fSmall, b, sx + i * sw + 16, 16);
        }
        using (var p = new Pen(Edge)) g.DrawLine(p, 24, 46, W - 24, 46);

        float y = 62;
        Func<string, float> title = t => { using (var b = new SolidBrush(Fg)) g.DrawString(t, fTitle, b, 24, y); return y += 40; };
        Func<string, float> text = t =>
        {
            var r = new RectangleF(24, y, W - 48, 200);
            var sz = g.MeasureString(t, fText, (int)r.Width);
            using (var b = new SolidBrush(Dim)) g.DrawString(t, fText, b, r);
            return y += sz.Height + 12;
        };

        if (step == 0)
        {
            title(L.T("Калибровка стиков и тумблеров", "Stick and switch calibration"));
            text(L.T("Мастер по шагам запомнит центр стиков и их крайние положения. После этого каждая ось будет ходить ровно от 0% до 100%, а центр будет ровно 50%.", "Step by step, the wizard records the stick centers and end points. After that every axis goes exactly from 0% to 100%, with the center at exactly 50%."));
            text(Alive ? L.T("Пульт на связи. Нажмите «Начать».", "Radio connected. Press “Start”.") : L.T("Нет сигнала с пульта. Включите пульт и проверьте кабель, затем можно начинать.", "No signal from the radio. Turn it on and check the cable, then you can start."));
            DrawSignal(g, y);
        }
        else if (step == 1)
        {
            title(L.T("Шаг 1. Центр", "Step 1. Center"));
            text(L.T("Отпустите оба стика, чтобы они встали в центр. Газ опустите полностью вниз. Не трогайте пульт и нажмите «Замерить».", "Let go of both sticks so they center. Put the throttle all the way down. Don't touch the radio and press “Measure”."));
            if (measuring)
            {
                double t = Math.Min(1, (DateTime.Now - measureStart).TotalSeconds / 2);
                var r = new RectangleF(24, y + 10, W - 48, 16);
                using (var b = new SolidBrush(Panel)) FillRound(g, b, r, 8);
                using (var b = new SolidBrush(Cyan)) FillRound(g, b, new RectangleF(r.X, r.Y, Math.Max(16, (float)(r.Width * t)), r.Height), 8);
                using (var b = new SolidBrush(Fg)) g.DrawString(L.T("Замеряю... не трогайте стики", "Measuring... don't touch the sticks"), fText, b, 24, y + 36);
            }
        }
        else if (step == 2)
        {
            title(L.T("Шаг 2. Крайние положения", "Step 2. End points"));
            text(L.T("Медленно покрутите оба стика по кругу до упора, 2–3 раза. Полоска станет зелёной, когда ось дойдёт до обоих краёв.", "Slowly move both sticks around in full circles, 2–3 times. A bar turns green when its axis has reached both ends."));
            for (int i = 0; i < 4 && i < n; i++) DrawRange(g, 24, y + i * 46, W - 48, i);
        }
        else if (step == 3)
        {
            title(L.T("Шаг 3. Тумблеры", "Step 3. Switches"));
            text(L.T("Пощёлкайте тумблерами туда-обратно. Если тумблеров нет или они не нужны, просто нажмите «Дальше».", "Flip the switches back and forth. If you have none or don't need them, just press “Next”."));
            for (int i = 4; i < n; i++) DrawRange(g, 24, y + (i - 4) * 46, W - 48, i);
        }
        else if (step == 4)
        {
            title(L.T("Готово", "Done"));
            text(L.T("Проверьте результат и нажмите «Сохранить». Новая калибровка начнёт работать сразу.", "Check the result and press “Save”. The new calibration works right away."));
            for (int i = 0; i < n; i++)
            {
                bool measured = max[i] - min[i] > 300;
                string v = measured
                    ? ((i == 0 || i == 1 || i == 3) ? string.Format(CultureInfo.InvariantCulture, L.T("{0:0} … {1:0} … {2:0} мкс", "{0:0} … {1:0} … {2:0} µs"), min[i], center[i], max[i]) : string.Format(CultureInfo.InvariantCulture, L.T("{0:0} … {1:0} мкс", "{0:0} … {1:0} µs"), min[i], max[i]))
                    : L.T("не замерено, будет 1000 … 2000 мкс", "not measured, will be 1000 … 2000 µs");
                using (var b = new SolidBrush(Fg)) g.DrawString(ChName[i], fText, b, 24, y + i * 26);
                using (var b = new SolidBrush(measured ? Good : Dim)) g.DrawString(v, fText, b, 180, y + i * 26);
            }
        }
    }

    void DrawSignal(Graphics g, float y)
    {
        Color c = Alive ? Good : Bad;
        var r = new RectangleF(24, y, 170, 28);
        using (var b = new SolidBrush(Color.FromArgb(36, c))) FillRound(g, b, r, 14);
        using (var b = new SolidBrush(c)) g.FillEllipse(b, r.X + 12, r.Y + 11, 7, 7);
        using (var b = new SolidBrush(Fg)) g.DrawString(Alive ? L.T("Сигнал есть", "Signal OK") : L.T("Нет сигнала", "No signal"), fText, b, r.X + 26, r.Y + 3);
    }

    // a bar showing the reached range (and the live position) of one channel
    void DrawRange(Graphics g, float x, float y, float w, int i)
    {
        bool done = ChannelDone(i) || (i >= 4 && max[i] - min[i] > 600);
        using (var b = new SolidBrush(Fg)) g.DrawString(ChName[i], fText, b, x, y + 4);
        using (var b = new SolidBrush(done ? Good : Dim)) g.DrawString(done ? L.T("✓ готово", "✓ done") : L.T("двигайте до упора", "move to the end"), fSmall, b, x + w - 120, y + 6);
        float bx = x + 120, bw = w - 120 - 130; var track = new RectangleF(bx, y + 8, bw, 16);
        using (var b = new SolidBrush(Panel)) FillRound(g, b, track, 8);
        using (var p = new Pen(Edge)) DrawRound(g, p, track, 8);
        Func<double, float> X = us => bx + (float)((Math.Max(900, Math.Min(2100, us)) - 900) / 1200.0 * bw);
        if (max[i] >= min[i])
        {
            Color c = done ? Good : (i >= 4 ? Orange : Cyan);
            using (var b = new SolidBrush(Color.FromArgb(150, c))) FillRound(g, b, new RectangleF(X(min[i]), track.Y, Math.Max(8, X(max[i]) - X(min[i])), track.Height), 8);
        }
        if (i == 0 || i == 1 || i == 3) using (var p = new Pen(Color.FromArgb(160, Fg))) g.DrawLine(p, X(center[i]), track.Y - 4, X(center[i]), track.Bottom + 4);
        if (Alive && i < Program.Channels)
        {
            float px = X(Program.RawUs(i));
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, px - 6, track.Y + 2, 12, 12);
        }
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
