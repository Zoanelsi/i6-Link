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
        var open = new ToolStripMenuItem("Открыть окно") { Font = new Font("Segoe UI", 9.75f, FontStyle.Bold), ForeColor = Theme.Fg };
        open.Click += (o, e) => ShowWindow();
        auto = new ToolStripMenuItem("Запускать вместе с Windows") { ForeColor = Theme.Fg };
        auto.Click += (o, e) => { Autostart = !Autostart; };
        var exit = new ToolStripMenuItem("Выход") { ForeColor = Theme.Fg };
        exit.Click += (o, e) => form.Close();
        var wiz = new ToolStripMenuItem("Мастер настройки…") { ForeColor = Theme.Fg };
        wiz.Click += (o, e) => { ShowWindow(); ((MainForm)f).OpenWizard(); };
        menu.Items.Add(open); menu.Items.Add(wiz); menu.Items.Add(auto); menu.Items.Add(new ToolStripSeparator()); menu.Items.Add(exit);
        menu.Opening += (o, e) => auto.Checked = Autostart;
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        if (Autostart) Autostart = true;   // program was moved: point autostart at the current copy
        timer.Interval = 1000; timer.Tick += (o, e) => UpdateText(); timer.Start();
    }

    void UpdateText()
    {
        string t = Program.AppName + " — " + (Program.SignalAlive ? "пульт на связи" : Program.inputOpen ? "нет сигнала" : "вход не подключён");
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
            icon.ShowBalloonTip(4000, Program.AppName, "Программа продолжает работать здесь. Нажмите на значок, чтобы открыть окно. Правая кнопка — меню.", ToolTipIcon.Info);
            Program.TrayTipShown = true; Program.SaveSettings();
        }
    }

    public void ShowWindow()
    {
        form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    public void Dispose() { timer.Stop(); icon.Visible = false; icon.Dispose(); menu.Dispose(); }
}
