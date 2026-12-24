using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Web.Script.Serialization;

namespace PowerTracker
{
    /// <summary>What a person needs to add another PC or the widget. Only administrators can read it, not even the service.</summary>
    public sealed class Codes
    {
        private const string Template = "https://raw.githubusercontent.com/BeeeFX/PowerTracker/main/widget/widget.template";
        private static readonly string FilePath = Path.Combine(Config.Folder, "codes.json");

        public string Install { get; set; }
        /// <summary>The address that the widget reads. Null with a relay from before 1.2.</summary>
        public string View { get; set; }

        [ScriptIgnore]
        public string WidgetRequest => string.Join(Environment.NewLine,
            "Crée-moi un widget iPhone qui montre l'état de mes PC, à partir de ces deux fichiers :",
            Template + ".js", Template + ".json",
            "Enregistre-les sous les noms widget.js et widget.json, sans changer le code ni le style. Remplace seulement :",
            "- __VIEW_URL__ par " + View,
            "- __RELAY_HOST__ par " + new Uri(View).Host);

        /// <summary>Stands in for the file in the pictures of the installer.</summary>
        public static Codes Sample;

        public static Codes Load()
        {
            if (Sample != null) return Sample;
            try { return File.Exists(FilePath) ? new JavaScriptSerializer().Deserialize<Codes>(File.ReadAllText(FilePath)) : null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public void Save()
        {
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), FileSystemRights.FullControl, AccessControlType.Allow));
            File.Delete(FilePath);
            using (var file = File.Create(FilePath, 4096, FileOptions.None, acl))
            using (var text = new StreamWriter(file))
                text.Write(new JavaScriptSerializer().Serialize(this));
        }
    }
}
