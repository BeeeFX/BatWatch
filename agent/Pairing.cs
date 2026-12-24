using System;
using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;

namespace BatWatch
{
    /// <summary>
    /// Links this PC to a relay. The MSI puts the program, the service and the shortcuts in place; this only writes the
    /// settings that the service reads. Needs administrator rights.
    /// </summary>
    public static class Pairing
    {
        /// <summary>BatWatch was called PowerTracker up to version 1.2. Its settings are taken over once.</summary>
        private static readonly string OldFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PowerTracker");

        /// <summary>True for any person on this PC, also without the right to read the settings.</summary>
        public static bool IsPaired => File.Exists(Status.FilePath);
        public static Config Previous => Directory.Exists(OldFolder) ? Config.Load(Path.Combine(OldFolder, "config.json")) : null;

        /// <param name="installCode">Null keeps the relay and the key that this PC has.</param>
        /// <param name="choose">Sets the choices of the person. Null keeps them.</param>
        public static void Save(string name, string installCode, Action<Config> choose = null)
        {
            var before = Config.Load() ?? Previous;
            var codes = Codes.Load();
            Config config;
            if (installCode == null)
            {
                config = before ?? throw new InvalidOperationException("Colle le code d'installation.");
                config.Name = name;
            }
            else
            {
                if (!Config.TryParseInstallCode(installCode, out var relay, out var code))
                    throw new InvalidOperationException("Ce code d'installation n'est pas complet. Il commence par https://");
                config = Enroll(relay, code, name, out var view);
                codes = new Codes { Install = installCode.Trim(), View = view };
                if (before != null) Leave(before); // else this PC would show twice
            }
            choose?.Invoke(config);
            PrepareFolder();
            config.Save();
            codes?.Save();
            RemovePrevious();
            StartMode.WithWindows = config.WithWindows;
            RestartService();
        }

        /// <summary>With "start with Windows" off, opening BatWatch is what starts it.</summary>
        public static void StartIfStopped()
        {
            using (var s = new ServiceController(TrackerService.Id))
                if (s.Status == ServiceControllerStatus.Stopped) s.Start();
        }

        /// <summary>What PowerTracker, which installed itself, can have left behind.</summary>
        private static void RemovePrevious()
        {
            const string old = "PowerTracker", windows = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
            var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), old);
            foreach (var folder in new[] { OldFolder, program })
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (IOException) { } // still running
                catch (UnauthorizedAccessException) { }
            using (var run = Registry.LocalMachine.OpenSubKey(windows + "Run", true)) run?.DeleteValue(old, false);
            Registry.LocalMachine.DeleteSubKeyTree(windows + @"Uninstall\" + old, false);
        }

        /// <summary>Takes a relay that was just put online and belongs to nobody yet. Returns its install code.</summary>
        public static string Claim(string relay)
        {
            using (var client = new RelayClient(relay, "none"))
            {
                var (status, body) = client.Post("/v1/claim", new { }, 20000);
                if (status == HttpStatusCode.Conflict) throw new InvalidOperationException("Ce relais est déjà relié. Reviens en arrière et utilise son code d'installation.");
                if (status != HttpStatusCode.OK || body == null || !(body.TryGetValue("INSTALL_CODE", out var code)))
                    throw new InvalidOperationException("Cette adresse ne répond pas comme un relais BatWatch (" + (int)status + "). S'il vient d'être créé, attends une minute et réessaie.");
                return relay + "/#" + code;
            }
        }

        /// <summary>The MSI calls this on an uninstall: the PC leaves the widget, and its settings go.</summary>
        public static void Forget()
        {
            var config = Config.Load();
            if (config != null) Leave(config);
            if (Directory.Exists(Config.Folder)) Directory.Delete(Config.Folder, true);
        }

        private static Config Enroll(string relay, string code, string name, out string view)
        {
            using (var client = new RelayClient(relay, code))
            {
                var (status, body) = client.Post("/v1/enroll", new { name }, 20000);
                if (status == HttpStatusCode.Unauthorized) throw new InvalidOperationException("Le relais refuse ce code d'installation.");
                if (status != HttpStatusCode.OK || body == null || !(body["key"] is string key))
                    throw new InvalidOperationException("Le relais a répondu une erreur (" + (int)status + ").");
                view = body.TryGetValue("viewId", out var id) && id is string ? relay + "/s/" + id : null;
                return new Config { Relay = relay, Key = key, Name = name };
            }
        }

        private static void Leave(Config config)
        {
            try { using (var client = new RelayClient(config.Relay, config.Key)) client.Post("/v1/leave", new { }, 5000); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException || e is OperationCanceledException) { } // offline: go on all the same
        }

        private static void RestartService()
        {
            using (var s = new ServiceController(TrackerService.Id))
            {
                if (s.Status != ServiceControllerStatus.Stopped)
                {
                    s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
                s.Start();
                s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
        }

        /// <summary>The key in config.json is for administrators and the service alone.</summary>
        private static void PrepareFolder()
        {
            var service = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(service, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
            // Any user can make folders in ProgramData: never keep one that was put there beforehand.
            if (Directory.Exists(Config.Folder)) Directory.Delete(Config.Folder, true);
            Directory.CreateDirectory(Config.Folder, acl);
            // The service writes its status, and the tray icon of any person on this PC reads it.
            new Status { text = "Démarrage…", at = DateTime.UtcNow }.Save();
            var status = File.GetAccessControl(Status.FilePath);
            status.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Read, AccessControlType.Allow));
            status.AddAccessRule(new FileSystemAccessRule(service, FileSystemRights.Modify, AccessControlType.Allow));
            File.SetAccessControl(Status.FilePath, status);
        }
    }
}
