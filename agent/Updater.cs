using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PowerTracker
{
    /// <summary>
    /// Brings this PC to the newest version on GitHub. A scheduled task runs it as SYSTEM, since the service itself
    /// has no right to change its own program. A version counts only if it is signed with the key in UpdateKey.
    /// </summary>
    public static class Updater
    {
        private const string Releases = "https://github.com/BeeeFX/PowerTracker/releases";
        private const int MaxBytes = 20 * 1024 * 1024;
        private static readonly string SkipPath = Path.Combine(Config.Folder, "skip.txt");

        public static Version Current => typeof(Updater).Assembly.GetName().Version;

        /// <summary>Fetches and checks the newest version. Null if this one is up to date.</summary>
        public static (Version version, byte[] exe)? Fetch(Version than, string releases = Releases)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = MaxBytes })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PowerTracker");
                var manifest = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(
                    http.GetStringAsync(releases + "/latest/download/update.json").GetAwaiter().GetResult());
                if (!manifest.TryGetValue("version", out var text) || !Version.TryParse(text, out var version) || version.Build < 0)
                    throw new InvalidDataException("La fiche de mise à jour est illisible.");
                if (version <= new Version(than.Major, than.Minor, than.Build)) return null;
                if (!manifest.TryGetValue("sha256", out var sha) || !manifest.TryGetValue("signature", out var signature) || !IsSigned(text, sha, signature))
                    throw new InvalidDataException("La mise à jour n'est pas signée par la bonne clé.");
                var exe = http.GetByteArrayAsync($"{releases}/download/v{version}/PowerTracker-Setup.exe").GetAwaiter().GetResult();
                using (var hash = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(hash.ComputeHash(exe)).Replace("-", ""), sha, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Le fichier de mise à jour est abîmé.");
                return (version, exe);
            }
        }

        private static bool IsSigned(string version, string sha256, string signature)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(UpdateKey.Modulus), Exponent = Convert.FromBase64String(UpdateKey.Exponent) });
                try { return rsa.VerifyData(Encoding.UTF8.GetBytes($"PowerTracker {version} {sha256}"), Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
                catch (FormatException) { return false; }
            }
        }

        /// <summary>Installs a newer version if there is one, and says what it did. Needs administrator rights.</summary>
        /// <param name="asked">A person asked: then try again a version that failed before.</param>
        public static string Run(bool asked)
        {
            DeleteOldFiles();
            var found = Fetch(Current);
            if (found == null) return "PowerTracker " + Current.ToString(3) + " est à jour.";
            var (version, exe) = found.Value;
            if (!asked && File.Exists(SkipPath) && File.ReadAllText(SkipPath) == version.ToString()) return "La version " + version + " n'a pas démarré sur ce PC.";

            var before = Replace(path => File.WriteAllBytes(path, exe));
            if (Restart(version)) return "PowerTracker " + version + " est installé.";
            // The new version does not report: put the old one back, and leave this version alone from now on.
            File.WriteAllText(SkipPath, version.ToString());
            Installer.StopService();
            File.Move(Installer.Exe, Installer.Exe + "." + Guid.NewGuid().ToString("N") + ".old");
            File.Move(before, Installer.Exe);
            Installer.StartService();
            throw new InvalidOperationException("La version " + version + " n'a pas démarré. L'ancienne est remise.");
        }

        private static bool Restart(Version version)
        {
            var start = DateTime.UtcNow;
            try
            {
                Installer.StopService();
                Installer.StartService();
                // It works if it has written its status, also when the internet is down just now.
                while (DateTime.UtcNow - start < TimeSpan.FromSeconds(60))
                {
                    Thread.Sleep(1000);
                    var s = Status.Load();
                    if (s != null && s.version == version.ToString(3) && s.at.ToUniversalTime() > start) return true;
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is System.ServiceProcess.TimeoutException) { }
            return false;
        }

        /// <summary>Windows lets a running program be renamed, not overwritten. Returns where the old one went, or null.</summary>
        public static string Replace(Action<string> write)
        {
            var fresh = Installer.Exe + ".new";
            write(fresh);
            string before = null;
            if (File.Exists(Installer.Exe)) File.Move(Installer.Exe, before = Installer.Exe + "." + Guid.NewGuid().ToString("N") + ".old");
            File.Move(fresh, Installer.Exe);
            return before;
        }

        private static void DeleteOldFiles()
        {
            foreach (var file in Directory.GetFiles(Installer.Folder, "*.old").Concat(Directory.GetFiles(Installer.Folder, "*.new")))
                try { File.Delete(file); }
                catch (IOException) { } // a tray icon still runs from it: next time
                catch (UnauthorizedAccessException) { }
        }
    }
}
