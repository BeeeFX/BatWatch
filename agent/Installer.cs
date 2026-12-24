using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;

namespace BatWatch
{
    /// <summary>Puts the service on this PC, or takes it away. Needs administrator rights.</summary>
    public static class Installer
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BatWatch");
        public static readonly string Exe = Path.Combine(Folder, "BatWatch.exe");
        public const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string UpdateTask = "BatWatch Update";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\BatWatch";

        public static bool IsInstalled => Array.Exists(ServiceController.GetServices(), s => s.ServiceName == TrackerService.Id);

        /// <param name="installCode">Null keeps the relay and the key of the existing installation.</param>
        public static void Install(string name, string installCode, bool showIcon)
        {
            Config config;
            var codes = Codes.Load() ?? Legacy.LoadCodes();
            if (installCode == null)
            {
                config = Config.Load() ?? Legacy.LoadConfig() ?? throw new InvalidOperationException("Colle le code d'installation.");
                config.Name = name;
            }
            else
            {
                if (!Config.TryParseInstallCode(installCode, out var relay, out var code))
                    throw new InvalidOperationException("Ce code d'installation n'est pas complet. Il commence par https://");
                var before = Config.Load() ?? Legacy.LoadConfig();
                config = Enroll(relay, code, name, out var view);
                codes = new Codes { Install = installCode.Trim(), View = view };
                if (before != null) Leave(before); // else this PC would show twice
            }

            Legacy.Stop();
            try { Put(config, codes, showIcon); }
            catch when (Legacy.IsInstalled)
            {
                StopService(); // never both at once
                Legacy.Start();
                throw;
            }
            Legacy.Remove();
        }

        private static void Put(Config config, Codes codes, bool showIcon)
        {
            StopService();
            PrepareDataFolder();
            config.Save();
            codes?.Save();
            Directory.CreateDirectory(Folder);
            var me = Process.GetCurrentProcess().MainModule.FileName;
            if (!string.Equals(me, Exe, StringComparison.OrdinalIgnoreCase)) Updater.Replace(path => File.Copy(me, path, true));

            if (!IsInstalled)
                // LocalService: a service that talks to the internet needs no power over the PC.
                Sc($"create {TrackerService.Id} binPath= \"\\\"{Exe}\\\" service\" start= auto obj= \"NT AUTHORITY\\LocalService\" DisplayName= \"BatWatch\"");
            Sc($"description {TrackerService.Id} \"Envoie l'état de ce PC (allumé, charge, connexion) à ton relais BatWatch.\"");
            Sc($"failure {TrackerService.Id} reset= 86400 actions= restart/10000/restart/60000/restart/300000");
            RegisterUninstall();
            CreateUpdateTask();
            using (var run = Registry.LocalMachine.CreateSubKey(RunKey))
                if (showIcon) run.SetValue("BatWatch", $"\"{Exe}\"");
                else run.DeleteValue("BatWatch", false);
            CreateShortcut();
            StartService();
            if (showIcon) ShowTrayIcon();
        }

        public static bool ShowsIcon
        {
            get { using (var run = Registry.LocalMachine.OpenSubKey(RunKey)) return run?.GetValue("BatWatch") != null; }
        }

        private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "BatWatch.lnk");

        /// <summary>In the Start menu: opens the settings.</summary>
        private static void CreateShortcut()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Exe;
            link.Arguments = "setup";
            link.Description = "Réglages de BatWatch";
            link.Save();
        }

        /// <summary>Through the desktop's own Explorer, so that the icon has the rights of the person and not ours.</summary>
        private static void ShowTrayIcon() =>
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{Exe}\"");

        public static void StartService(string id = TrackerService.Id)
        {
            using (var s = new ServiceController(id))
            {
                s.Start();
                s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
        }

        /// <summary>Looks for a new version 5 minutes after a start, and every 6 hours.</summary>
        private static void CreateUpdateTask()
        {
            var file = Path.Combine(Config.Folder, "task.xml");
            File.WriteAllText(file, $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Met BatWatch à jour.</Description></RegistrationInfo>
  <Triggers>
    <BootTrigger><Delay>PT5M</Delay></BootTrigger>
    <TimeTrigger><StartBoundary>2026-01-01T00:00:00</StartBoundary><RandomDelay>PT30M</RandomDelay><Repetition><Interval>PT6H</Interval></Repetition></TimeTrigger>
  </Triggers>
  <Principals><Principal id=""Author""><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable><RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
    <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author""><Exec><Command>""{System.Security.SecurityElement.Escape(Exe)}""</Command><Arguments>update</Arguments></Exec></Actions>
</Task>", System.Text.Encoding.Unicode);
            try { Tool("schtasks.exe", $"/create /f /tn \"{UpdateTask}\" /xml \"{file}\""); }
            finally { File.Delete(file); }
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

        public static void Uninstall()
        {
            var config = Config.Load();
            StopService();
            if (IsInstalled) Sc("delete " + TrackerService.Id);
            if (config != null) Leave(config);
            if (Directory.Exists(Config.Folder)) Directory.Delete(Config.Folder, true);
            try { Tool("schtasks.exe", $"/delete /f /tn \"{UpdateTask}\""); }
            catch (InvalidOperationException) { } // versions before 1.1 had none
            using (var run = Registry.LocalMachine.OpenSubKey(RunKey, true)) run?.DeleteValue("BatWatch", false);
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            File.Delete(Shortcut);
        }

        /// <summary>
        /// The last step of an uninstall, when this window closes: it may itself run from the folder, and the tray icons
        /// need a few seconds to notice and leave.
        /// </summary>
        public static void RemoveFolderLater()
        {
            if (!IsInstalled) RemoveLater(Folder);
        }

        public static void RemoveLater(string folder)
        {
            if (Directory.Exists(folder))
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 12 127.0.0.1 >nul & rmdir /s /q \"{folder}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
        }

        private static void Leave(Config config)
        {
            try { using (var client = new RelayClient(config.Relay, config.Key)) client.Post("/v1/leave", new { }, 5000); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException || e is OperationCanceledException) { } // offline: go on all the same
        }

        public static void StopService(string id = TrackerService.Id)
        {
            if (!Array.Exists(ServiceController.GetServices(), s => s.ServiceName == id)) return;
            using (var s = new ServiceController(id))
            {
                if (s.Status == ServiceControllerStatus.Stopped) return;
                s.Stop();
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            }
        }

        /// <summary>The key in config.json is for administrators and the service alone.</summary>
        private static void PrepareDataFolder()
        {
            var service = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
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

        private static void RegisterUninstall()
        {
            using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "BatWatch");
                k.SetValue("DisplayVersion", typeof(Installer).Assembly.GetName().Version.ToString(3));
                k.SetValue("Publisher", "BatWatch");
                k.SetValue("InstallLocation", Folder);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("UninstallString", $"\"{Exe}\" setup");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
            }
        }

        private static void Sc(string args) => Tool("sc.exe", args);

        public static void Tool(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = false }))
            {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException("Windows a refusé (" + exe + ") : " + output.Trim());
            }
        }
    }
}
