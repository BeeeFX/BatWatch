using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace BatWatch
{
    /// <summary>The name of BatWatch up to version 1.2. It installed itself, so no MSI removes it: this takes over its settings and does.</summary>
    public static class PowerTracker
    {
        private const string Name = "PowerTracker", Windows = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
        private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name);
        private static readonly string Program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
        private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name + ".lnk");

        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DeleteService(IntPtr service);

        public static Config Settings => Config.Load(Path.Combine(Data, "config.json"));
        public static Codes Codes
        {
            get
            {
                var file = Path.Combine(Data, "codes.json");
                return File.Exists(file) ? new JavaScriptSerializer().Deserialize<Codes>(File.ReadAllText(file)) : null;
            }
        }

        private static bool HasService => Array.Exists(ServiceController.GetServices(), s => s.ServiceName == Name);

        /// <summary>For what version 1.4.0 left, or a PowerTracker that was installed again. Not before this PC is linked: until then the settings here are the only ones.</summary>
        public static void RemoveLeftovers()
        {
            if (Config.Load() != null && (HasService || Directory.Exists(Program) || Directory.Exists(Data))) Remove();
        }

        public static void Stop()
        {
            if (!HasService) return;
            using (var s = new ServiceController(Name))
            {
                if (s.Status == ServiceControllerStatus.Stopped) return;
                s.Stop();
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            }
        }

        public static void Remove()
        {
            Stop();
            // Installed again beside BatWatch, it has a key of its own, and this PC shows twice.
            var old = Settings;
            if (old != null && old.Key != Config.Load()?.Key) Pairing.Leave(old);
            if (HasService)
                using (var s = new ServiceController(Name))
                using (var handle = s.ServiceHandle)
                    if (!DeleteService(handle.DangerousGetHandle())) throw new Win32Exception();
            RemoveTask();
            using (var run = Registry.LocalMachine.OpenSubKey(Windows + "Run", true)) run?.DeleteValue(Name, false);
            Registry.LocalMachine.DeleteSubKeyTree(Windows + @"Uninstall\" + Name, false);
            File.Delete(Shortcut);
            CloseIcons();
            foreach (var folder in new[] { Data, Program })
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        /// <summary>Its icon by the clock runs from the folder that has to go, for each person who is signed in.</summary>
        private static void CloseIcons()
        {
            foreach (var p in Process.GetProcessesByName(Name))
                using (p)
                    try
                    {
                        if (!p.MainModule.FileName.StartsWith(Program + @"\", StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Win32Exception) { } // leaving already
                    catch (InvalidOperationException) { }
        }

        private static void RemoveTask()
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return;
            dynamic scheduler = Activator.CreateInstance(type);
            scheduler.Connect();
            try { scheduler.GetFolder(@"\").DeleteTask(Name + " Update", 0); }
            catch (IOException) { } // there is none
        }
    }
}
