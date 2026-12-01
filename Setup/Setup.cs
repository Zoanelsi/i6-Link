// FlySky FPV installer: one file with the program and the virtual joystick driver (vJoy) inside.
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
    const string AppName = "FlySky FPV", ExeName = "FlySkyPPM.exe";
    const string VJoyDll = @"C:\Program Files\vJoy\x64\vJoyInterface.dll";

    readonly string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    readonly string dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\FlySky FPV");
    readonly CheckBox desktop, autostart;
    readonly Label status;
    readonly Button main, cancel;
    bool done, busy;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

    public SetupForm()
    {
        Text = "Установка " + AppName;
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
        Controls.Add(new Label { Text = "версия " + version, ForeColor = Dim, Location = new Point(95, 60), AutoSize = true });
        Controls.Add(new Label
        {
            Text = "Пульт FlySky FS-i6 как джойстик для FPV-симуляторов.\nДрайвер джойстика установится вместе с программой — отдельно ничего скачивать не нужно.",
            Location = new Point(28, 100), Size = new Size(510, 48)
        });
        desktop = Check("Ярлык на рабочем столе", 160, true);
        autostart = Check("Запускать вместе с Windows (в трее, рядом с часами)", 188, false);
        status = new Label { Location = new Point(28, 232), Size = new Size(510, 40), ForeColor = Dim, Text = "Установка в: " + dst };
        Controls.Add(status);

        main = Btn("Установить", 412, true); main.Click += (o, e) => OnMain();
        cancel = Btn("Отмена", 296, false); cancel.Click += (o, e) => Close();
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
            // 1. virtual joystick driver (only if it is not there yet)
            step = "драйвер джойстика";
            if (!File.Exists(VJoyDll))
            {
                Say("Устанавливаю драйвер джойстика… (до минуты)", Dim);
                string tmp = Path.Combine(Path.GetTempPath(), "FlySkyFPV-driver");
                Directory.CreateDirectory(tmp);
                string vj = Path.Combine(tmp, "vjoy-setup.exe");
                Extract("vjoy.exe", vj);
                var p = Process.Start(new ProcessStartInfo(vj, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS") { UseShellExecute = false });
                p.WaitForExit();
                try { Directory.Delete(tmp, true); } catch { }
                if (!File.Exists(VJoyDll)) throw new Exception("драйвер не установился");
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\FlySky FPV")) k.SetValue("InstalledVJoy", 1);
            }

            // 2. the program
            step = "программа";
            Say("Копирую программу…", Dim);
            foreach (var p in Process.GetProcessesByName("FlySkyPPM")) try { p.Kill(); p.WaitForExit(3000); } catch { }
            Directory.CreateDirectory(dst);
            string exe = Path.Combine(dst, ExeName), ico = Path.Combine(dst, "fpv.ico");
            Extract("app.exe", exe); Extract("app.ico", ico);

            // 3. the driver becomes part of the program: no separate vJoy app, the joystick is called "FlySky FS-i6"
            step = "настройка драйвера";
            Say("Настраиваю драйвер…", Dim);
            Process.Start(new ProcessStartInfo(exe, "--brand") { UseShellExecute = false }).WaitForExit();

            // 4. shortcuts, autostart
            step = "ярлыки";
            Say("Создаю ярлыки…", Dim);
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"), exe, ico);
            string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
            if (wantDesktop) Shortcut(desk, exe, ico);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                if (wantAuto) k.SetValue(AppName, "\"" + exe + "\" --tray");

            // 5. entry in Settings > Apps, with "Uninstall"
            step = "запись в списке приложений";
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FlySky FPV"))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", AppName);
                k.SetValue("DisplayIcon", ico);
                k.SetValue("InstallLocation", dst);
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)((new FileInfo(exe).Length + 6000000) / 1024), RegistryValueKind.DWord);
            }

            Say("Готово! " + AppName + " установлена. Подключите кабель от пульта и запустите программу.", Good);
            BeginInvoke((Action)(() => { done = true; busy = false; main.Text = "Запустить"; main.Enabled = true; cancel.Text = "Закрыть"; cancel.Enabled = true; main.Focus(); }));
        }
        catch (Exception e)
        {
            Say("Не получилось (" + step + "): " + e.Message, Bad);
            BeginInvoke((Action)(() => { busy = false; cancel.Text = "Закрыть"; cancel.Enabled = true; }));
        }
    }

    static void Extract(string res, string path)
    {
        using (var s = Res(res))
        {
            if (s == null) throw new Exception("установщик повреждён (нет " + res + ")");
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
