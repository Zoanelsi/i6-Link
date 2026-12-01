// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Settings window: "Radio" (how the sticks feel: smoothing, responsiveness, prediction; calibration, axes)
// and "Program" (language, autostart, always on top, setup wizard). Everything applies at once.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class SettingsForm : Form
{
    readonly MainForm main;
    readonly Panel radio = new Panel(), buttons = new Panel(), profiles = new Panel(), program = new Panel();
    Panel[] pages; readonly Button[] tabs = new Button[4];
    readonly ToolTip tips = new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 };
    DarkSlider smooth, resp, predict, fluid;

    public SettingsForm(MainForm main)
    {
        this.main = main;
        Text = L.T("Настройки — i6 Link", "Settings — i6 Link");
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96f, 96f); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(780, 620);
        BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = new Font("Segoe UI", 10f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // left: sections
        var side = new Panel { Location = new Point(0, 0), Size = new Size(190, 620), BackColor = Theme.Bg2 };
        Controls.Add(side);
        side.Controls.Add(new Label { Text = L.T("Настройки", "Settings"), Font = new Font("Segoe UI Semibold", 15f), Location = new Point(20, 20), AutoSize = true });
        string[] names = { L.T("Пульт", "Radio"), L.T("Кнопки", "Buttons"), L.T("Профили", "Profiles"), L.T("Программа", "Program") };
        for (int i = 0; i < 4; i++) { int k = i; tabs[i] = Tab(side, names[i], 76 + 44 * i); tabs[i].Click += (o, e) => ShowTab(k); }
        side.Controls.Add(new Label { Text = Program.AppName + " v" + Program.Version, ForeColor = Theme.Faint, Location = new Point(20, 586), AutoSize = true });

        pages = new[] { radio, buttons, profiles, program };
        foreach (var p in pages) { p.Location = new Point(190, 0); p.Size = new Size(590, 620); p.BackColor = Theme.Bg; Controls.Add(p); }
        BuildRadio(); BuildButtons(); BuildProfiles(); BuildProgram();

        var done = new Button { Text = L.T("Готово", "Done"), Size = new Size(120, 36), Location = new Point(780 - 24 - 120, 620 - 22 - 36), DialogResult = DialogResult.OK };
        Theme.StyleButton(done, true); Controls.Add(done); done.BringToFront();
        AcceptButton = CancelButton = done;
        ShowTab(0);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }

    Button Tab(Panel side, string text, int y)
    {
        var b = new Button { Text = "   " + text, TextAlign = ContentAlignment.MiddleLeft, Location = new Point(12, y), Size = new Size(166, 38), Font = new Font("Segoe UI", 11f) };
        Theme.StyleButton(b, false); b.FlatAppearance.BorderSize = 0; side.Controls.Add(b); return b;
    }
    void ShowTab(int t)
    {
        for (int i = 0; i < 4; i++) { pages[i].Visible = i == t; tabs[i].BackColor = i == t ? Color.FromArgb(0, 86, 110) : Theme.Bg2; }
    }

    // ---------------- Buttons: switches CH5..CH8 as joystick buttons ----------------
    readonly Label[] btnState = new Label[4];
    readonly ComboBox[] btnCombo = new ComboBox[4];
    void BuildButtons()
    {
        var p = buttons;
        Lbl(p, L.T("Кнопки", "Buttons"), 28, 20, 540, 32, Theme.Fg, 15f, true);
        Lbl(p, L.T("Тумблер может работать как кнопка джойстика: например, перезапуск дрона в игре. В игре назначьте действие и щёлкните тумблером.",
                   "A switch can act as a joystick button, e.g. to reset the drone in the game. Assign the action in the game and flip the switch."), 28, 56, 540, 40, Theme.Dim, 9.5f);
        string[] modes = { L.T("Выкл", "Off"), L.T("Держать — нажата, пока тумблер там", "Hold — pressed while the switch is there"), L.T("Нажатие — короткое нажатие при щелчке", "Pulse — short press on each flip") };
        for (int c = 0; c < 4; c++)
        {
            int k = c, y = 112 + c * 76;
            Lbl(p, "CH" + (c + 5) + (c < 2 ? "  ·  " + (c == 0 ? L.T("Тумблер A", "Switch A") : L.T("Тумблер B", "Switch B")) : ""), 28, y, 220, 24, Theme.Fg, 10.5f, true);
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(250, y - 2), Width = 310, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Fg };
            cb.Items.AddRange(modes); cb.SelectedIndex = Program.BtnMode[c];
            cb.SelectedIndexChanged += (o, e) => { Program.BtnMode[k] = cb.SelectedIndex; Program.SaveSettings(); };
            p.Controls.Add(cb); btnCombo[c] = cb;
            Lbl(p, L.T("вверх → кнопка ", "up → button ") + (c * 2 + 1) + L.T(",  вниз → кнопка ", ",  down → button ") + (c * 2 + 2), 28, y + 28, 300, 20, Theme.Faint, 9f);
            btnState[c] = Lbl(p, "", 330, y + 28, 230, 20, Theme.Good, 9f);
        }
        Lbl(p, Program.vjoyOk && Program.VJoyButtons < 8
                ? L.T("В драйвере джойстика кнопок: " + Program.VJoyButtons + ". Лишние кнопки работать не будут.", "The joystick driver has " + Program.VJoyButtons + " buttons. Extra ones won't work.") : "",
            28, 420, 540, 20, Theme.Warn, 9f);
        var timer = new Timer { Interval = 100 };
        timer.Tick += (o, e) =>
        {
            int m = Program.ButtonsDown;
            for (int c = 0; c < 4; c++)
            {
                string t = ((m >> (c * 2)) & 1) != 0 ? L.T("нажата кнопка ", "button pressed: ") + (c * 2 + 1) : ((m >> (c * 2 + 1)) & 1) != 0 ? L.T("нажата кнопка ", "button pressed: ") + (c * 2 + 2) : "";
                if (btnState[c].Text != t) btnState[c].Text = t;
            }
        };
        timer.Start(); FormClosed += (o, e) => timer.Dispose();
    }

    // ---------------- Profiles: axes + stick feel + buttons ----------------
    ListBox profList; TextBox profName;
    void BuildProfiles()
    {
        var p = profiles;
        Lbl(p, L.T("Профили", "Profiles"), 28, 20, 540, 32, Theme.Fg, 15f, true);
        Lbl(p, L.T("Профиль хранит оси, сглаживание, предугадывание и кнопки. Удобно держать свой под каждую игру.",
                   "A profile keeps the axes, smoothing, prediction and buttons. Handy to keep one per game."), 28, 56, 540, 40, Theme.Dim, 9.5f);
        profList = new ListBox { Location = new Point(28, 106), Size = new Size(330, 230), BackColor = Theme.Panel, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11f) };
        p.Controls.Add(profList);
        profList.DoubleClick += (o, e) => LoadProfile();
        Btn(p, L.T("Загрузить", "Load"), 374, 106, 180, true).Click += (o, e) => LoadProfile();
        Btn(p, L.T("Удалить", "Delete"), 374, 148, 180).Click += (o, e) =>
        {
            string n = profList.SelectedItem as string; if (n == null) return;
            if (MessageBox.Show(this, L.T("Удалить профиль «" + n + "»?", "Delete profile “" + n + "”?"), Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try { System.IO.File.Delete(ProfilePath(n)); } catch { }
            FillProfiles();
        };
        Lbl(p, L.T("Сохранить текущие настройки как:", "Save current settings as:"), 28, 350, 330, 20, Theme.Dim, 9.5f);
        profName = new TextBox { Location = new Point(28, 374), Width = 330, BackColor = Theme.Panel, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11f) };
        p.Controls.Add(profName);
        Btn(p, L.T("Сохранить", "Save"), 374, 372, 180).Click += (o, e) =>
        {
            string n = profName.Text.Trim();
            foreach (char ch in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(ch.ToString(), "");
            if (n == "") { profName.Focus(); return; }
            if (System.IO.File.Exists(ProfilePath(n)) && MessageBox.Show(this, L.T("Профиль «" + n + "» уже есть. Заменить?", "Profile “" + n + "” already exists. Replace it?"), Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try { System.IO.Directory.CreateDirectory(Program.ProfilesDir); System.IO.File.WriteAllText(ProfilePath(n), Program.ProfileText()); }
            catch (Exception ex) { MessageBox.Show(this, L.T("Не удалось сохранить: ", "Could not save: ") + ex.Message, Text); return; }
            profName.Text = ""; FillProfiles(); profList.SelectedItem = n;
        };
        FillProfiles();
    }
    static string ProfilePath(string n) { return System.IO.Path.Combine(Program.ProfilesDir, n + ".txt"); }
    void FillProfiles()
    {
        profList.Items.Clear();
        try { foreach (var f in System.IO.Directory.GetFiles(Program.ProfilesDir, "*.txt")) profList.Items.Add(System.IO.Path.GetFileNameWithoutExtension(f)); } catch { }
    }
    void LoadProfile()
    {
        string n = profList.SelectedItem as string; if (n == null) return;
        try { Program.ApplyProfile(System.IO.File.ReadAllLines(ProfilePath(n))); } catch { return; }
        for (int c = 0; c < 4; c++) btnCombo[c].SelectedIndex = Program.BtnMode[c];   // the Buttons section shows the profile too
        smooth.Value = Program.TuneSmooth; resp.Value = Program.TuneResp; predict.Value = Program.TunePredict; fluid.Value = Program.TuneFluid;
        main.MarkDirty();
        MessageBox.Show(this, L.T("Профиль «" + n + "» загружен.", "Profile “" + n + "” loaded."), Text);
    }

    static Label Lbl(Panel p, string s, int x, int y, int w, int h, Color c, float pt, bool semibold = false)
    {
        var l = new Label { Text = s, Location = new Point(x, y), Size = new Size(w, h), ForeColor = c, Font = new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", pt) };
        p.Controls.Add(l); return l;
    }
    static Button Btn(Panel p, string s, int x, int y, int w, bool accent = false)
    {
        var b = new Button { Text = s, Location = new Point(x, y), Size = new Size(w, 34) };
        Theme.StyleButton(b, accent); p.Controls.Add(b); return b;
    }

    // ---------------- Radio ----------------
    void BuildRadio()
    {
        var p = radio;
        Lbl(p, L.T("Пульт", "Radio"), 28, 20, 540, 32, Theme.Fg, 15f, true);
        Lbl(p, L.T("Как стики ощущаются в игре. Всё меняется сразу — можно подвигать ползунки и тут же попробовать.",
                    "How the sticks feel in the game. Changes apply at once, so you can try them right away."), 28, 56, 540, 40, Theme.Dim, 9.5f);

        // channel layout of the radio
        Lbl(p, L.T("Раскладка каналов:", "Channel layout:"), 28, 104, 148, 22, Theme.Dim, 9.5f);
        var lay = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(180, 101), Width = 380, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Fg };
        lay.Items.Add(L.T("AETR — газ на 3-м канале (FlySky, Futaba)", "AETR — throttle on CH3 (FlySky, Futaba)"));
        lay.Items.Add(L.T("TAER — газ на 1-м канале (Spektrum, JR)", "TAER — throttle on CH1 (Spektrum, JR)"));
        lay.SelectedIndex = Program.Layout;
        lay.SelectedIndexChanged += (o, e) =>
        {
            if (lay.SelectedIndex == Program.Layout) return;
            Program.SetLayout(lay.SelectedIndex); main.MarkDirty();
            MessageBox.Show(this, L.T("Раскладка изменена. Пройдите калибровку, чтобы центр и края стиков записались заново.", "Layout changed. Run the calibration so the stick centers and ends are recorded again."), Text);
        };
        p.Controls.Add(lay);
        tips.SetToolTip(lay, L.T("Каким каналом пульт передаёт газ. Посмотрите в меню пульта или в инструкции. Если стик газа в окне двигает «Крен» — выберите другой вариант.", "Which channel carries the throttle. See the radio's menu or manual. If the throttle stick moves “Roll” in the window, choose the other one."));

        Lbl(p, L.T("Готовые варианты:", "Presets:"), 28, 144, 150, 22, Theme.Dim, 9.5f);
        var b1 = Btn(p, L.T("Плавно", "Smooth"), 28, 168, 160); b1.Click += (o, e) => Set(70, 20, 50, 70);
        var b2 = Btn(p, L.T("Сбалансированно", "Balanced"), 198, 168, 160); b2.Click += (o, e) => Set(Program.DefSmooth, Program.DefResp, Program.DefPredict, Program.DefFluid);
        var b3 = Btn(p, L.T("Быстро", "Fast"), 368, 168, 160); b3.Click += (o, e) => Set(20, 60, 70, 0);
        tips.SetToolTip(b1, L.T("Мягкие, спокойные стики. Для съёмочных и плавных полётов.", "Soft, calm sticks. For cinematic, smooth flying."));
        tips.SetToolTip(b2, L.T("Настройка по умолчанию: баланс плавности и отклика.", "The default: a balance of smoothness and response."));
        tips.SetToolTip(b3, L.T("Минимальная задержка. Для фристайла и гонок.", "Minimum delay. For freestyle and racing."));

        smooth = Slider(p, 214, L.T("Сглаживание", "Smoothing"),
            L.T("Убирает дрожание стиков. Больше — спокойнее, но стики чуть запаздывают.", "Removes stick jitter. Higher is calmer but slightly delayed."), Program.TuneSmooth);
        resp = Slider(p, 284, L.T("Отзывчивость", "Responsiveness"),
            L.T("Как быстро сглаживание отпускает при резком движении. Больше — резче отклик.", "How quickly smoothing lets go on fast moves. Higher is snappier."), Program.TuneResp);
        predict = Slider(p, 354, L.T("Предугадывание", "Prediction"),
            L.T("Дорисовывает движение между кадрами. Больше — меньше задержка, но может проскакивать.", "Fills in motion between radio frames. Higher means less delay but may overshoot."), Program.TunePredict);
        fluid = Slider(p, 424, L.T("Плавность движения", "Motion fluidity"),
            L.T("Больше — плавнее, но с задержкой. Меньше — быстрее, но ступеньками.", "Higher is smoother but delayed. Lower is faster but steppy."), Program.TuneFluid);

        Btn(p, L.T("Калибровка…", "Calibration…"), 28, 506, 150).Click += (o, e) => { using (var f = new CalibForm()) f.ShowDialog(this); main.MarkDirty(); };
        Btn(p, L.T("Оси…", "Axes…"), 188, 506, 110).Click += (o, e) => { using (var f = new AxesForm()) f.ShowDialog(this); main.MarkDirty(); };
        Btn(p, L.T("По умолчанию", "Defaults"), 308, 506, 130).Click += (o, e) => Set(Program.DefSmooth, Program.DefResp, Program.DefPredict, Program.DefFluid);
    }

    DarkSlider Slider(Panel p, int y, string name, string hint, int value)
    {
        Lbl(p, name, 28, y, 300, 24, Theme.Fg, 10.5f, true);
        var s = new DarkSlider { Location = new Point(28, y + 26), Size = new Size(470, 22), Value = value };
        var v = Lbl(p, value.ToString(), 506, y + 26, 50, 22, Theme.Cyan, 10.5f, true);
        Lbl(p, hint, 28, y + 48, 540, 20, Theme.Faint, 9f);
        s.ValueChanged += () => { v.Text = s.Value.ToString(); Apply(false); };
        s.Released += () => Apply(true);
        p.Controls.Add(s); return s;
    }

    void Set(int a, int b, int c, int d) { smooth.Value = a; resp.Value = b; predict.Value = c; fluid.Value = d; Apply(true); }
    void Apply(bool save)
    {
        Program.TuneSmooth = smooth.Value; Program.TuneResp = resp.Value; Program.TunePredict = predict.Value; if (fluid != null) Program.TuneFluid = fluid.Value;
        Program.ApplyTuning();
        if (save) Program.SaveSettings();
    }

    // ---------------- Program ----------------
    void BuildProgram()
    {
        var p = program;
        Lbl(p, L.T("Программа", "Program"), 28, 20, 540, 32, Theme.Fg, 15f, true);

        Lbl(p, L.T("Язык", "Language"), 28, 70, 300, 24, Theme.Fg, 10.5f, true);
        var ru = Btn(p, "Русский", 28, 98, 130, !L.En); var en = Btn(p, "English", 168, 98, 130, L.En);
        ru.Click += (o, e) => Lang("ru"); en.Click += (o, e) => Lang("en");

        Lbl(p, L.T("Окно", "Window"), 28, 156, 300, 24, Theme.Fg, 10.5f, true);
        var auto = Check(p, L.T("Запускать вместе с Windows (в трее, рядом с часами)", "Start with Windows (in the tray, next to the clock)"), 186, Tray.Autostart);
        auto.CheckedChanged += (o, e) => Tray.Autostart = auto.Checked;
        var top = Check(p, L.T("Поверх всех окон", "Always on top"), 216, main.TopMost);
        top.CheckedChanged += (o, e) => { main.TopMost = top.Checked; Program.AlwaysOnTop = top.Checked; Program.SaveSettings(); };

        Lbl(p, L.T("Помощь", "Help"), 28, 270, 300, 24, Theme.Fg, 10.5f, true);
        var wiz = Btn(p, L.T("Мастер настройки…", "Setup wizard…"), 28, 300, 190);
        wiz.Click += (o, e) => { Close(); main.BeginInvoke(new Action(main.OpenWizard)); };
        var rep = Btn(p, L.T("Сохранить отчёт", "Save report"), 228, 300, 190);
        rep.Click += (o, e) =>
        {
            try
            {
                string f = Program.SaveReport();
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + f + "\"");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        };
        tips.SetToolTip(wiz, L.T("Пошагово: подключение пульта, поиск входа, калибровка.", "Step by step: connecting the radio, finding the input, calibration."));
        tips.SetToolTip(rep, L.T("Файл на рабочем столе с описанием системы и настроек. Приложите его, если просите помощи.", "A file on the desktop describing your system and settings. Attach it when asking for help."));

        // about
        Lbl(p, L.T("О программе", "About"), 28, 368, 300, 24, Theme.Fg, 10.5f, true);
        Lbl(p, Program.AppName + " " + Program.Version + "\n" +
               L.T("Пульт с выходом PPM как джойстик для симуляторов (через vJoy).",
                   "A radio with a PPM output as a joystick for simulators (via vJoy).") + "\n" +
               L.T("Настройки и калибровка: ", "Settings and calibration: ") + Program.DataDir + "\n\n" +
               Credits.Text, 28, 396, 700, 120, Theme.Dim, 9f);
    }

    static CheckBox Check(Panel p, string text, int y, bool on)
    {
        var c = new CheckBox { Text = text, Checked = on, Location = new Point(30, y), AutoSize = true, ForeColor = Theme.Fg, FlatStyle = FlatStyle.Flat };
        c.FlatAppearance.BorderColor = Color.FromArgb(0, 150, 180); c.FlatAppearance.CheckedBackColor = Color.FromArgb(0, 86, 110);
        p.Controls.Add(c); return c;
    }

    void Lang(string code)
    {
        if ((code == "en") == L.En) return;
        Program.LangSetting = code; Program.SaveSettings(); Program.RestartAfterExit = true;
        Close(); main.BeginInvoke(new Action(main.Close));   // the program restarts in the new language
    }
}

// flat dark slider 0..100
class DarkSlider : Control
{
    int value; bool drag;
    public event Action ValueChanged, Released;
    public int Value
    {
        get { return value; }
        set { int v = Math.Max(0, Math.Min(100, value)); if (v == this.value) return; this.value = v; Invalidate(); if (ValueChanged != null) ValueChanged(); }
    }
    public DarkSlider() { DoubleBuffered = true; Cursor = Cursors.Hand; BackColor = Theme.Bg; }
    float Knob { get { return 9 + (Width - 18) * value / 100f; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        float cy = Height / 2f, k = Knob;
        using (var b = new SolidBrush(Theme.Panel)) Theme.FillRound(g, b, new RectangleF(9, cy - 3, Width - 18, 6), 3);
        using (var b = new SolidBrush(Color.FromArgb(0, 170, 200))) Theme.FillRound(g, b, new RectangleF(9, cy - 3, k - 9, 6), 3);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, k - 8, cy - 8, 16, 16);
    }
    void At(int x) { Value = (int)Math.Round((x - 9) * 100.0 / Math.Max(1, Width - 18)); }
    protected override void OnMouseDown(MouseEventArgs e) { drag = true; At(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (drag) At(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { if (drag && Released != null) Released(); drag = false; }
}
