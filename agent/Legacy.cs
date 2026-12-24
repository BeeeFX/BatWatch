using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace BatWatch
{
    /// <summary>BatWatch was called PowerTracker up to version 1.2. This takes over its settings, then removes it.</summary>
    public static class Legacy
    {
        private const string Old = "PowerTracker";
        private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Old);
        private static readonly string Program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Old);

        public static bool IsInstalled => Array.Exists(ServiceController.GetServices(), s => s.ServiceName == Old);

        public static Config LoadConfig() => Config.Load(Path.Combine(Data, "config.json"));

        public static Codes LoadCodes()
        {
            var file = Path.Combine(Data, "codes.json");
            return File.Exists(file) ? new JavaScriptSerializer().Deserialize<Codes>(File.ReadAllText(file)) : null;
        }

        /// <summary>Both would report with the same key, so the old one stops first. Start puts it back if the new one fails.</summary>
        public static void Stop() { if (IsInstalled) Installer.StopService(Old); }
        public static void Start() { if (IsInstalled) Installer.StartService(Old); }

        public static void Remove()
        {
            if (!IsInstalled) return;
            Installer.Tool("sc.exe", "delete " + Old);
            try { Installer.Tool("schtasks.exe", $"/delete /f /tn \"{Old} Update\""); }
            catch (InvalidOperationException) { } // versions before 1.1 had none
            using (var run = Registry.LocalMachine.OpenSubKey(Installer.RunKey, true)) run?.DeleteValue(Old, false);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Old, false);
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Old + ".lnk"));
            if (Directory.Exists(Data)) Directory.Delete(Data, true);
            // Its icon by the clock needs a few seconds to notice and leave.
            Installer.RemoveLater(Program);
        }
    }
}
