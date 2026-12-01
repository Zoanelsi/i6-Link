// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Icon next to the clock: the program keeps working there when the window is minimized.
// Menu: open, start with Windows, exit. Autostart = a value in HKCU\...\Run that launches the program
// straight into the tray (--tray).
using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

class Tray : IDisposable
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon icon = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolStripMenuItem auto;
    readonly Timer timer = new Timer();
    readonly Form form;

    public Tray(Form f)
    {
        form = f;
        icon.Icon = f.Icon; icon.Text = Program.AppName; icon.Visible = true;
        menu.Renderer = new MainForm.DarkMenuRenderer();
        menu.Font = new Font("Segoe UI", 9.75f);
        var open = new ToolStripMenuItem(L.T("Открыть окно", "Open window")) { Font = new Font("Segoe UI", 9.75f, FontStyle.Bold), ForeColor = Theme.Fg };
        open.Click += (o, e) => ShowWindow();
        auto = new ToolStripMenuItem(L.T("Запускать вместе с Windows", "Start with Windows")) { ForeColor = Theme.Fg };
        auto.Click += (o, e) => { Autostart = !Autostart; };
        var exit = new ToolStripMenuItem(L.T("Выход", "Exit")) { ForeColor = Theme.Fg };
        exit.Click += (o, e) => form.Close();
        var wiz = new ToolStripMenuItem(L.T("Мастер настройки…", "Setup wizard…")) { ForeColor = Theme.Fg };
        wiz.Click += (o, e) => { ShowWindow(); ((MainForm)f).OpenWizard(); };
        // language: the other one is offered, written in that language; the program restarts in it
        var lang = new ToolStripMenuItem(L.En ? "Русский язык" : "English") { ForeColor = Theme.Fg };
        lang.Click += (o, e) => { Program.LangSetting = L.En ? "ru" : "en"; Program.SaveSettings(); Program.RestartAfterExit = true; form.Close(); };
        menu.Items.Add(open); menu.Items.Add(wiz); menu.Items.Add(auto); menu.Items.Add(lang); menu.Items.Add(new ToolStripSeparator()); menu.Items.Add(exit);
        menu.Opening += (o, e) => auto.Checked = Autostart;
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        if (Autostart) Autostart = true;   // program was moved: point autostart at the current copy
        timer.Interval = 1000; timer.Tick += (o, e) => UpdateText(); timer.Start();
    }

    void UpdateText()
    {
        string t = Program.AppName + " — " + (Program.SignalAlive ? L.T("пульт на связи", "radio connected") : Program.inputOpen ? L.T("нет сигнала", "no signal") : L.T("вход не подключён", "input not connected"));
        if (icon.Text != t) icon.Text = t;
    }

    public static bool Autostart
    {
        get { try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Program.AppName) != null; } catch { return false; } }
        set
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(Program.AppName, "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue(Program.AppName, false);
            }
            catch { }
        }
    }

    // minimized: hide the window, keep working; the first time, say where the program went
    public void HideToTray()
    {
        form.Hide();
        if (!Program.TrayTipShown)
        {
            icon.ShowBalloonTip(4000, Program.AppName, L.T("Программа продолжает работать здесь. Нажмите на значок, чтобы открыть окно. Правая кнопка — меню.", "The program keeps running here. Click the icon to open the window. Right-click for the menu."), ToolTipIcon.Info);
            Program.TrayTipShown = true; Program.SaveSettings();
        }
    }

    public void ShowWindow()
    {
        form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
        // first run that started hidden (autostart): the setup wizard comes when the window is first opened
        if (!Program.WizardDone) form.BeginInvoke(new Action(((MainForm)form).OpenWizard));
    }

    public void Dispose() { timer.Stop(); icon.Visible = false; icon.Dispose(); menu.Dispose(); }
}
