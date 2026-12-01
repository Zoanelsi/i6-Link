// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

// Makes vJoy look like a part of this program's driver instead of a separate app:
// hides it from "Apps" and the Start menu, and shows the virtual joystick as "i6 Link"
// in Device Manager, the Windows game controller panel and DirectInput games.
// Needs administrator rights (run as: i6Link.exe --brand).
static class Brand
{
    public const string DeviceName = "i6 Link";
    const string VJoyUninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8E31F76F-74C3-47F1-9550-E041EEDC5FBB}_is1";
    const string OemKey = @"SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_1234&PID_BEAD";

    public static int Apply()
    {
        var log = new StringBuilder();
        // 1-2 only for a vJoy that our installer put there: a vJoy the user had before stays visible
        // (other programs may use it, and the user must be able to remove it)
        bool ours = VJoyOurs();
        log.AppendLine(ours ? "vJoy installed by us" : "vJoy was already there: only renaming");
        // 1. no separate "vJoy" entry in Settings > Apps (Windows still knows it; it is just a system component)
        if (ours) try
        {
            using (var k = Registry.LocalMachine.OpenSubKey(VJoyUninstallKey, true))
                if (k != null) { k.SetValue("SystemComponent", 1, RegistryValueKind.DWord); log.AppendLine("apps entry hidden"); }
                else log.AppendLine("apps entry not found");
        }
        catch (Exception e) { log.AppendLine("apps entry: " + e.Message); }
        // 2. no vJoy folder in the Start menu
        if (ours) try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "vJoy");
            if (Directory.Exists(dir)) { Directory.Delete(dir, true); log.AppendLine("start menu folder removed"); }
        }
        catch (Exception e) { log.AppendLine("start menu: " + e.Message); }
        // 3. name in the game controller panel and DirectInput games
        try
        {
            using (var k = Registry.LocalMachine.CreateSubKey(OemKey)) k.SetValue("OEMName", DeviceName);
            log.AppendLine("OEMName set");
            SetUserName();
        }
        catch (Exception e) { log.AppendLine("OEMName: " + e.Message); }
        // 4. name in Device Manager / Settings > Devices
        try { log.AppendLine("devices renamed: " + RenameDevices(DeviceName)); }
        catch (Exception e) { log.AppendLine("devices: " + e.Message); }

        try
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "i6 Link");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "brand.txt"), log.ToString());
        }
        catch { }
        return 0;
    }

    // Windows keeps its own per-user copy of the name (the one the game controller panel shows);
    // no admin rights needed, so the program also does this at every start (covers new Windows users)
    public static void SetUserName()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_1234&PID_BEAD", true))
                if (k != null && (k.GetValue("OEMName") as string) != DeviceName) k.SetValue("OEMName", DeviceName);
        }
        catch { }
    }

    // ---- uninstall (Settings > Apps > i6 Link > Uninstall) ----
    const string AppKey = @"Software\i6 Link", AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\i6 Link";
    static bool VJoyOurs()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(AppKey)) return k != null && Equals(k.GetValue("InstalledVJoy"), 1);
    }

    public static int Uninstall(bool quiet)
    {
        bool vjoy = VJoyOurs();
        if (!quiet && System.Windows.Forms.MessageBox.Show(L.T("Удалить i6 Link с этого компьютера?", "Remove i6 Link from this computer?") +
                (vjoy ? L.T("\n\nДрайвер джойстика, установленный вместе с программой, тоже будет удалён.", "\n\nThe joystick driver installed with the program will be removed too.") : "") +
                L.T("\nНастройки и калибровка сохранятся на случай повторной установки.", "\nSettings and calibration are kept in case you install it again."),
                L.T("Удаление i6 Link", "Uninstall i6 Link"), System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question)
            != System.Windows.Forms.DialogResult.Yes) return 1;

        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("i6Link"))
            if (p.Id != me) try { p.Kill(); p.WaitForExit(3000); } catch { }

        // Windows asks for permission once: remove the driver we installed, or give a driver that was there before
        // its own name and its place in Apps / Start menu back. If refused, nothing is removed: otherwise our driver
        // would stay hidden from Apps with no program left to remove it.
        if (!RunElevated(vjoy ? "--remove-vjoy" : "--unbrand"))
        {
            if (!quiet) System.Windows.Forms.MessageBox.Show(L.T("Удаление отменено: без разрешения администратора нельзя ", "Uninstall cancelled: without administrator permission it is not possible to ") +
                (vjoy ? L.T("удалить драйвер джойстика.", "remove the joystick driver.") : L.T("вернуть драйверу джойстика его прежнее имя.", "give the joystick driver its original name back.")) +
                L.T("\nПрограмма осталась установленной.", "\nThe program is still installed."), L.T("Удаление i6 Link", "Uninstall i6 Link"));
            return 1;
        }
        try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("i6 Link", false); } catch { }
        foreach (var f in new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "i6 Link.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "i6 Link.lnk") })
            try { File.Delete(f); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(AppKey, false); } catch { }

        // remove the program folder after this process exits (only the real install folder, never a build folder)
        string dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        string inst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\i6 Link");
        // (the message comes first: while it is open this exe is still running and its folder could not be deleted)
        if (!quiet) System.Windows.Forms.MessageBox.Show(L.T("i6 Link удалена.", "i6 Link has been removed."), L.T("Удаление i6 Link", "Uninstall i6 Link"));
        if (string.Equals(dir.TrimEnd('\\'), inst, StringComparison.OrdinalIgnoreCase))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + inst + "\"") { CreateNoWindow = true, UseShellExecute = false });
        return 0;
    }

    // undoes Apply (administrator): vJoy visible in Apps again, its own name back
    public static int Unbrand()
    {
        // the ahead-of-time compiled copy made by the installer (runs elevated, like the rest of this)
        try
        {
            string ngen = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\ngen.exe");
            if (System.IO.File.Exists(ngen)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ngen, "uninstall \"" + System.Windows.Forms.Application.ExecutablePath + "\" /nologo /silent") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit(30000);
        }
        catch { }
        try { using (var k = Registry.LocalMachine.OpenSubKey(VJoyUninstallKey, true)) if (k != null) k.DeleteValue("SystemComponent", false); } catch { }
        try { using (var k = Registry.LocalMachine.OpenSubKey(OemKey, true)) if (k != null) k.DeleteValue("OEMName", false); } catch { }
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_1234&PID_BEAD", true))
                if (k != null) k.SetValue("OEMName", "vJoy Device");
        }
        catch { }
        try { RenameDevices(null); } catch { }
        return 0;
    }

    // runs vJoy's own uninstaller silently (administrator; started by Uninstall)
    public static int RemoveVJoy()
    {
        try
        {
            string cmd;
            using (var k = Registry.LocalMachine.OpenSubKey(VJoyUninstallKey)) cmd = k == null ? null : k.GetValue("UninstallString") as string;
            if (string.IsNullOrEmpty(cmd)) return 0;
            Unbrand();   // so a later vJoy install does not inherit our name
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cmd.Trim('"'), "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = false });
            p.WaitForExit();
            return 0;
        }
        catch { return 1; }
    }

    // false only if it could not run (the permission request was refused); a failure inside doesn't block the uninstall
    static bool RunElevated(string arg)
    {
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                System.Reflection.Assembly.GetExecutingAssembly().Location, arg) { Verb = "runas", UseShellExecute = true });
            p.WaitForExit();
            return true;
        }
        catch { return false; }
    }

    // starts this program with administrator rights to apply the above (Windows asks once)
    public static bool RequestElevated()
    {
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                System.Reflection.Assembly.GetExecutingAssembly().Location, "--brand") { Verb = "runas", UseShellExecute = true });
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    // ---- SetupAPI: friendly name of the vJoy devices ----
    [StructLayout(LayoutKind.Sequential)] struct DEVINFO { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, string enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int i, ref DEVINFO d);
    [DllImport("setupapi.dll")] static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref DEVINFO d, int prop, out int type, byte[] buf, int size, out int need);
    [DllImport("setupapi.dll")] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref DEVINFO d, int prop, byte[] buf, int size);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    const int SPDRP_DEVICEDESC = 0, SPDRP_HARDWAREID = 1, SPDRP_FRIENDLYNAME = 12;

    static string Prop(IntPtr set, ref DEVINFO d, int prop)
    {
        var buf = new byte[2048]; int type, need;
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out type, buf, buf.Length, out need)) return "";
        return Encoding.Unicode.GetString(buf, 0, Math.Max(0, need)).Replace('\0', '|');
    }

    // newName null = remove our name (Windows shows the driver's own name again)
    static int RenameDevices(string newName)
    {
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, 0x2 /*PRESENT*/ | 0x4 /*ALLCLASSES*/);
        if (set == new IntPtr(-1)) return 0;
        int n = 0;
        try
        {
            var d = new DEVINFO { cbSize = Marshal.SizeOf(typeof(DEVINFO)) };
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                string hw = Prop(set, ref d, SPDRP_HARDWAREID).ToUpperInvariant(), desc = Prop(set, ref d, SPDRP_DEVICEDESC);
                // the virtual joystick itself and its "HID-compliant game controller" (not the hidden "vJoy Driver" helper)
                if (!hw.Contains("VID_1234&PID_BEAD") && !desc.StartsWith("vJoy Device")) continue;
                var name = newName == null ? null : Encoding.Unicode.GetBytes(newName + "\0");
                if (SetupDiSetDeviceRegistryPropertyW(set, ref d, SPDRP_FRIENDLYNAME, name, name == null ? 0 : name.Length)) n++;
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return n;
    }
}
