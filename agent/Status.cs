using System;
using System.IO;
using System.Web.Script.Serialization;

namespace PowerTracker
{
    /// <summary>What the service did last. It writes this file for the tray icon and the window: no secret in it.</summary>
    public sealed class Status
    {
        public static readonly string FilePath = Path.Combine(Config.Folder, "status.json");

        public string text, name, version;
        public bool ok;
        public DateTime at;
        public double cpu, ram;
        public double? gpu;

        /// <summary>A minute may be missed; after three something is wrong.</summary>
        public bool IsFresh => DateTime.UtcNow - at.ToUniversalTime() < TimeSpan.FromMinutes(3);
        public string Line => $"{text} ({at.ToLocalTime():dd/MM HH:mm:ss})";

        public void Save()
        {
            try { File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this)); }
            catch (IOException) { } // being read: the next one comes in a minute
            catch (UnauthorizedAccessException) { }
        }

        public static Status Load()
        {
            try { return new JavaScriptSerializer().Deserialize<Status>(File.ReadAllText(FilePath)); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; } // half written
            catch (InvalidOperationException) { return null; }
        }
    }
}
