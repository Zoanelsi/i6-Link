// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// i6 Link installer: one file with the program and the virtual joystick driver (vJoy) inside.
// Build: build-setup.ps1. Runs as administrator (the driver needs it); Windows asks once.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class SetupApp
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm());
    }
}

class SetupForm : Form
{
    static readonly Color Bg = Color.FromArgb(9, 17, 34), Panel = Color.FromArgb(16, 27, 50), Fg = Color.FromArgb(228, 234, 247),
        Dim = Color.FromArgb(140, 155, 185), Cyan = Color.FromArgb(0, 225, 255), AccentBg = Color.FromArgb(0, 86, 110),
        AccentEdge = Color.FromArgb(0, 150, 180), Good = Color.FromArgb(60, 220, 130), Bad = Color.FromArgb(255, 85, 95);
    const string AppName = "i6 Link", ExeName = "i6Link.exe";
    const string VJoyDll = @"C:\Program Files\vJoy\x64\vJoyInterface.dll";

    readonly string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    readonly string dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\i6 Link");
    readonly CheckBox desktop, autostart;
    readonly Label status;
    readonly Button main, cancel;
    bool done, busy;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

    public SetupForm()
    {
        Text = L.T("Установка ", "Install ") + AppName;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 330);
        BackColor = Bg; ForeColor = Fg; Font = new Font("Segoe UI", 10f);
        using (var s = Res("app.ico")) if (s != null) Icon = new Icon(s);

        var logo = new PictureBox { Location = new Point(28, 26), Size = new Size(52, 52), SizeMode = PictureBoxSizeMode.Zoom };
        if (Icon != null) logo.Image = new Icon(Icon, 64, 64).ToBitmap();
        Controls.Add(logo);
        Controls.Add(new Label { Text = AppName, Font = new Font("Segoe UI Semibold", 20f), Location = new Point(92, 22), AutoSize = true });
        Controls.Add(new Label { Text = L.T("версия ", "version ") + version, ForeColor = Dim, Location = new Point(95, 60), AutoSize = true });
        Controls.Add(new Label
        {
            Text = L.T("Пульт FlySky FS-i6 как джойстик для FPV-симуляторов.\nДрайвер джойстика установится вместе с программой — отдельно ничего скачивать не нужно.", "Your FlySky FS-i6 radio as a joystick for FPV simulators.\nThe joystick driver is installed together with the program, nothing else to download."),
            Location = new Point(28, 100), Size = new Size(510, 48)
        });
        desktop = Check(L.T("Ярлык на рабочем столе", "Desktop shortcut"), 160, true);
        autostart = Check(L.T("Запускать вместе с Windows (в трее, рядом с часами)", "Start with Windows (in the tray, next to the clock)"), 188, HadAutostart());
        status = new Label { Location = new Point(28, 232), Size = new Size(510, 40), ForeColor = Dim, Text = L.T("Установка в: ", "Install to: ") + dst };
        Controls.Add(status);
        Controls.Add(new Label { Text = Credits.Copyright + " · " + Credits.License + "\n" + L.T("код: Claude (Anthropic)", "code: Claude (Anthropic)"),
            ForeColor = Dim, Font = new Font("Segoe UI", 8.5f), Location = new Point(28, 284), Size = new Size(262, 36) });

        main = Btn(L.T("Установить", "Install"), 412, true); main.Click += (o, e) => OnMain();
        cancel = Btn(L.T("Отмена", "Cancel"), 296, false); cancel.Click += (o, e) => Close();
        AcceptButton = main;
        FormClosing += (o, e) => { if (busy) e.Cancel = true; };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1, cap = 0x00221109, txt = 0x00F7EAE4;   // dark title bar like the program
        DwmSetWindowAttribute(Handle, 20, ref on, 4); DwmSetWindowAttribute(Handle, 35, ref cap, 4); DwmSetWindowAttribute(Handle, 36, ref txt, 4);
    }

    CheckBox Check(string text, int y, bool on)
    {
        var c = new CheckBox { Text = text, Checked = on, Location = new Point(30, y), AutoSize = true, ForeColor = Fg, FlatStyle = FlatStyle.Flat };
        c.FlatAppearance.BorderColor = AccentEdge; c.FlatAppearance.CheckedBackColor = AccentBg;
        Controls.Add(c); return c;
    }

    Button Btn(string text, int x, bool accent)
    {
        var b = new Button { Text = text, Location = new Point(x, 282), Size = new Size(124, 34), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = accent ? AccentBg : Panel, ForeColor = Fg };
        b.FlatAppearance.BorderColor = accent ? AccentEdge : Color.FromArgb(45, 60, 90);
        b.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(0, 105, 132) : Color.FromArgb(26, 40, 70);
        Controls.Add(b); return b;
    }

    static Stream Res(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

    void Say(string text, Color c) { BeginInvoke((Action)(() => { status.Text = text; status.ForeColor = c; })); }

    // ---- the program was called "FlySky FPV" (FlySkyPPM.exe) up to version 1.6 ----
    const string OldName = "FlySky FPV", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool HadAutostart()
    {
        try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue(OldName) != null || k.GetValue(AppName) != null); }
        catch { return false; }
    }
    void MigrateOldName()
    {
        foreach (var p in Process.GetProcessesByName("FlySkyPPM")) try { p.Kill(); p.WaitForExit(3000); } catch { }
        // settings, calibration, profiles: moved, only if the new name has none yet
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string oldData = Path.Combine(appData, OldName), newData = Path.Combine(appData, AppName);
        try { if (Directory.Exists(oldData) && !Directory.Exists(newData)) { Say(L.T("Переношу настройки…", "Moving the settings…"), Dim); Directory.Move(oldData, newData); } } catch { }
        // "the driver was installed by us" (so uninstall knows whether to remove it)
        try
        {
            using (var o = Registry.CurrentUser.OpenSubKey(@"Software\" + OldName))
                if (o != null && o.GetValue("InstalledVJoy") != null)
                    using (var n = Registry.CurrentUser.CreateSubKey(@"Software\" + AppName)) n.SetValue("InstalledVJoy", o.GetValue("InstalledVJoy"));
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\" + OldName, false);
        }
        catch { }
        try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(OldName, false); } catch { }   // re-added below if ticked
        foreach (var f in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldName + ".lnk"),
                                  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldName + ".lnk") })
            try { File.Delete(f); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName, false); } catch { }
        try
        {
            string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\" + OldName);
            if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);
        }
        catch { }
    }

    void OnMain()
    {
        if (done)
        {
            // start the program as the normal user (not as administrator, like this installer)
            try { Process.Start("explorer.exe", "\"" + Path.Combine(dst, ExeName) + "\""); } catch { }
            Close(); return;
        }
        busy = true; main.Enabled = cancel.Enabled = desktop.Enabled = autostart.Enabled = false;
        bool wantDesktop = desktop.Checked, wantAuto = autostart.Checked;
        new Thread(() => Install(wantDesktop, wantAuto)) { IsBackground = true }.Start();
    }

    void Install(bool wantDesktop, bool wantAuto)
    {
        string step = "";
        try
        {
            // 0. upgrade from "FlySky FPV" (the name up to version 1.6): its settings, driver mark, Apps entry, shortcuts, folder
            step = L.T("перенос со старой версии", "upgrade from the old version");
            MigrateOldName();

            // 1. virtual joystick driver (only if it is not there yet)
            step = L.T("драйвер джойстика", "joystick driver");
            if (!File.Exists(VJoyDll))
            {
                Say(L.T("Устанавливаю драйвер джойстика… (до минуты)", "Installing the joystick driver… (up to a minute)"), Dim);
                string tmp = Path.Combine(Path.GetTempPath(), "i6Link-driver");
                Directory.CreateDirectory(tmp);
                string vj = Path.Combine(tmp, "vjoy-setup.exe");
                Extract("vjoy.exe", vj);
                var p = Process.Start(new ProcessStartInfo(vj, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS") { UseShellExecute = false });
                p.WaitForExit();
                try { Directory.Delete(tmp, true); } catch { }
                if (!File.Exists(VJoyDll)) throw new Exception(L.T("драйвер не установился", "the driver was not installed"));
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\i6 Link")) k.SetValue("InstalledVJoy", 1);
            }

            // 2. the program
            step = L.T("программа", "program");
            Say(L.T("Копирую программу…", "Copying the program…"), Dim);
            foreach (var p in Process.GetProcessesByName("i6Link")) try { p.Kill(); p.WaitForExit(3000); } catch { }
            Directory.CreateDirectory(dst);
            string exe = Path.Combine(dst, ExeName), ico = Path.Combine(dst, "fpv.ico");
            Extract("app.exe", exe); Extract("app.ico", ico);
            // compiled ahead of time: starts faster on slow PCs (.NET doesn't compile it again at every start)
            try
            {
                string ngen = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\ngen.exe");
                if (File.Exists(ngen)) Process.Start(new ProcessStartInfo(ngen, "install \"" + exe + "\" /nologo /silent") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(60000);
            }
            catch { }

            // 3. the driver becomes part of the program: no separate vJoy app, the joystick is called "i6 Link"
            step = L.T("настройка драйвера", "driver setup");
            Say(L.T("Настраиваю драйвер…", "Setting up the driver…"), Dim);
            Process.Start(new ProcessStartInfo(exe, "--brand") { UseShellExecute = false }).WaitForExit();

            // 3b. settings and calibration from the archive ("Settings" folder next to the installer), only if this PC has none.
            // The input is chosen anew on this PC, so the first-run wizard opens.
            try
            {
                string src = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Settings");
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "i6 Link");
                if (Directory.Exists(src) && !File.Exists(Path.Combine(data, "settings.txt")))
                {
                    Directory.CreateDirectory(data);
                    string s = Path.Combine(src, "settings.txt"), c = Path.Combine(src, "calibration.txt");
                    if (File.Exists(s))
                    {
                        var lines = new System.Collections.Generic.List<string>();
                        foreach (var l in File.ReadAllLines(s)) if (!l.StartsWith("input=") && !l.StartsWith("wizard=") && !l.StartsWith("window=")) lines.Add(l);
                        lines.Add("wizard=0");
                        File.WriteAllLines(Path.Combine(data, "settings.txt"), lines.ToArray());
                    }
                    if (File.Exists(c)) File.Copy(c, Path.Combine(data, "calibration.txt"), false);
                }
            }
            catch { }

            // 4. shortcuts, autostart
            step = L.T("ярлыки", "shortcuts");
            Say(L.T("Создаю ярлыки…", "Creating shortcuts…"), Dim);
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"), exe, ico);
            string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
            if (wantDesktop) Shortcut(desk, exe, ico);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                if (wantAuto) k.SetValue(AppName, "\"" + exe + "\" --tray");

            // 5. entry in Settings > Apps, with "Uninstall"
            step = L.T("запись в списке приложений", "Apps list entry");
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\i6 Link"))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", Credits.Author);
                k.SetValue("DisplayIcon", ico);
                k.SetValue("InstallLocation", dst);
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)((new FileInfo(exe).Length + 6000000) / 1024), RegistryValueKind.DWord);
            }

            Say(L.T("Готово! ", "Done! ") + AppName + L.T(" установлена. Подключите кабель от пульта и запустите программу.", " is installed. Plug in the radio cable and start the program."), Good);
            BeginInvoke((Action)(() => { done = true; busy = false; main.Text = L.T("Запустить", "Launch"); main.Enabled = true; cancel.Text = L.T("Закрыть", "Close"); cancel.Enabled = true; main.Focus(); }));
        }
        catch (Exception e)
        {
            Say(L.T("Не получилось (", "Failed (") + step + "): " + e.Message, Bad);
            BeginInvoke((Action)(() => { busy = false; cancel.Text = L.T("Закрыть", "Close"); cancel.Enabled = true; }));
        }
    }

    static void Extract(string res, string path)
    {
        using (var s = Res(res))
        {
            if (s == null) throw new Exception(L.T("установщик повреждён (нет ", "the installer is damaged (missing ") + res + ")");
            using (var f = File.Create(path)) s.CopyTo(f);
        }
    }

    static void Shortcut(string lnk, string target, string icon)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        object s = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
        var st = s.GetType();
        st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, s, new object[] { target });
        st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, s, new object[] { Path.GetDirectoryName(target) });
        st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, s, new object[] { icon });
        st.InvokeMember("Save", BindingFlags.InvokeMethod, null, s, null);
    }
}
