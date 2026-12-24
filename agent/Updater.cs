using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace BatWatch
{
    /// <summary>
    /// Finds the newest version on GitHub, and hands its MSI to Windows Installer, which asks the person first.
    /// A version counts only if it is signed with the key in UpdateKey.
    /// </summary>
    public static class Updater
    {
        private const string Releases = "https://github.com/BeeeFX/BatWatch/releases";
        private const int MaxBytes = 50 * 1024 * 1024;

        public static Version Current => typeof(Updater).Assembly.GetName().Version;

        public sealed class Release
        {
            public Version Version;
            public string Sha256;
        }

        /// <summary>The newest version, or null if there is none after <paramref name="than"/>.</summary>
        public static Release Find(Version than, string releases = Releases)
        {
            using (var http = Client())
            {
                var manifest = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(
                    http.GetStringAsync(releases + "/latest/download/update.json").GetAwaiter().GetResult());
                if (!manifest.TryGetValue("version", out var text) || !Version.TryParse(text, out var version) || version.Build < 0)
                    throw new InvalidDataException("La fiche de mise à jour est illisible.");
                if (version <= new Version(than.Major, than.Minor, than.Build)) return null;
                if (!manifest.TryGetValue("sha256", out var sha) || !manifest.TryGetValue("signature", out var signature) || !IsSigned(text, sha, signature))
                    throw new InvalidDataException("La mise à jour n'est pas signée par la bonne clé.");
                return new Release { Version = version, Sha256 = sha };
            }
        }

        /// <summary>Downloads the MSI and checks it. Returns its path.</summary>
        public static string Download(Release release, string releases = Releases)
        {
            using (var http = Client())
            using (var hash = SHA256.Create())
            {
                var msi = http.GetByteArrayAsync($"{releases}/download/v{release.Version}/BatWatch-Setup.msi").GetAwaiter().GetResult();
                if (!string.Equals(BitConverter.ToString(hash.ComputeHash(msi)).Replace("-", ""), release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Le fichier de mise à jour est abîmé.");
                var folder = Path.Combine(Path.GetTempPath(), "BatWatch-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "BatWatch-Setup.msi");
                File.WriteAllBytes(file, msi);
                return file;
            }
        }

        /// <summary>Opens the MSI like a double click. Windows asks for the administrator's yes.</summary>
        public static void Open(string msi) => Process.Start(new ProcessStartInfo(msi) { UseShellExecute = true });

        private static HttpClient Client()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = MaxBytes };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BatWatch");
            return http;
        }

        private static bool IsSigned(string version, string sha256, string signature)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(UpdateKey.Modulus), Exponent = Convert.FromBase64String(UpdateKey.Exponent) });
                try { return rsa.VerifyData(Encoding.UTF8.GetBytes($"BatWatch {version} {sha256}"), Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
                catch (FormatException) { return false; }
            }
        }
    }
}
