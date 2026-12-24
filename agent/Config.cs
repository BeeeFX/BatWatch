using System;
using System.IO;
using System.Web.Script.Serialization;

namespace BatWatch
{
    /// <summary>Where this PC reports to, and with which key. Only administrators and the service can read the file.</summary>
    public sealed class Config
    {
        public string Relay { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public bool WithWindows { get; set; } = true;

        // What this PC sends besides its name and since when it is on.
        public bool SendCpu { get; set; } = true;
        public bool SendRam { get; set; } = true;
        public bool SendGpu { get; set; } = true;
        public bool SendDisks { get; set; } = true;
        public bool SendNet { get; set; } = true;

        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BatWatch");
        public static readonly string DefaultPath = Path.Combine(Folder, "config.json");

        public static Config Load(string path = null)
        {
            path = path ?? DefaultPath;
            if (!File.Exists(path)) return null;
            var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path));
            return string.IsNullOrEmpty(c?.Relay) || string.IsNullOrEmpty(c.Key) ? null : c;
        }

        public void Save(string path = null) =>
            File.WriteAllText(path ?? DefaultPath, new JavaScriptSerializer().Serialize(this));

        /// <summary>The address of a relay, as copied from the browser.</summary>
        public static bool TryParseRelay(string text, out string relay)
        {
            relay = null;
            if (!Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out var uri)) return false;
            if (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) return false;
            relay = uri.GetLeftPart(UriPartial.Authority);
            return true;
        }

        /// <summary>An install code is "https://relay.example/#code".</summary>
        public static bool TryParseInstallCode(string text, out string relay, out string code)
        {
            relay = code = null;
            if (!Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out var uri) || uri.Fragment.Length < 17) return false;
            if (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) return false;
            relay = uri.GetLeftPart(UriPartial.Authority);
            code = uri.Fragment.Substring(1);
            return true;
        }
    }
}
