using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

// Makes vJoy look like a part of this program's driver instead of a separate app:
// hides it from "Apps" and the Start menu, and shows the virtual joystick as "FlySky FS-i6"
// in Device Manager, the Windows game controller panel and DirectInput games.
// Needs administrator rights (run as: FlySkyPPM.exe --brand).
static class Brand
{
    public const string DeviceName = "FlySky FS-i6";
    const string VJoyUninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8E31F76F-74C3-47F1-9550-E041EEDC5FBB}_is1";
    const string OemKey = @"SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_1234&PID_BEAD";

    public static int Apply()
    {
        var log = new StringBuilder();
        // 1. no separate "vJoy" entry in Settings > Apps (Windows still knows it; it is just a system component)
        try
        {
            using (var k = Registry.LocalMachine.OpenSubKey(VJoyUninstallKey, true))
                if (k != null) { k.SetValue("SystemComponent", 1, RegistryValueKind.DWord); log.AppendLine("apps entry hidden"); }
                else log.AppendLine("apps entry not found");
        }
        catch (Exception e) { log.AppendLine("apps entry: " + e.Message); }
        // 2. no vJoy folder in the Start menu
        try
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
        try { log.AppendLine("devices renamed: " + RenameDevices()); }
        catch (Exception e) { log.AppendLine("devices: " + e.Message); }

        try
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FlySky FPV");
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

    // ---- uninstall (Settings > Apps > FlySky FPV > Uninstall) ----
    const string AppKey = @"Software\FlySky FPV", AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FlySky FPV";
    static bool VJoyOurs()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(AppKey)) return k != null && Equals(k.GetValue("InstalledVJoy"), 1);
    }

    public static int Uninstall(bool quiet)
    {
        bool vjoy = VJoyOurs();
        if (!quiet && System.Windows.Forms.MessageBox.Show("Удалить FlySky FPV с этого компьютера?" +
                (vjoy ? "\n\nДрайвер джойстика, установленный вместе с программой, тоже будет удалён." : "") +
                "\nНастройки и калибровка сохранятся на случай повторной установки.",
                "Удаление FlySky FPV", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question)
            != System.Windows.Forms.DialogResult.Yes) return 1;

        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("FlySkyPPM"))
            if (p.Id != me) try { p.Kill(); p.WaitForExit(3000); } catch { }

        if (vjoy) RunElevated("--remove-vjoy");   // Windows asks for permission; if refused, the driver just stays
        try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("FlySky FPV", false); } catch { }
        foreach (var f in new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FlySky FPV.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FlySky FPV.lnk") })
            try { File.Delete(f); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(AppKey, false); } catch { }

        // remove the program folder after this process exits (only the real install folder, never a build folder)
        string dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        string inst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\FlySky FPV");
        if (string.Equals(dir.TrimEnd('\\'), inst, StringComparison.OrdinalIgnoreCase))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + inst + "\"") { CreateNoWindow = true, UseShellExecute = false });
        if (!quiet) System.Windows.Forms.MessageBox.Show("FlySky FPV удалена.", "Удаление FlySky FPV");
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
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cmd.Trim('"'), "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = false });
            p.WaitForExit();
            return 0;
        }
        catch { return 1; }
    }

    static bool RunElevated(string arg)
    {
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                System.Reflection.Assembly.GetExecutingAssembly().Location, arg) { Verb = "runas", UseShellExecute = true });
            p.WaitForExit();
            return p.ExitCode == 0;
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

    static int RenameDevices()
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
                var name = Encoding.Unicode.GetBytes(DeviceName + "\0");
                if (SetupDiSetDeviceRegistryPropertyW(set, ref d, SPDRP_FRIENDLYNAME, name, name.Length)) n++;
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return n;
    }
}
