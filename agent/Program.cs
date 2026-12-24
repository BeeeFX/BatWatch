using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BatWatch
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            switch (args.Length > 0 ? args[0] : "")
            {
                case "service": ServiceBase.Run(new TrackerService()); return 0;
                case "forget": Pairing.Forget(); return 0;       // the MSI, on an uninstall
                case "probe": Probe(); return 0;                 // print what this PC can measure
                case "run": return RunHere(args);                // run <config.json> <seconds> [shutdown|sleep]: tests, with no service
                case "tray": TrayIcon.Run(); return 0; // the icon alone, from any folder
                case "preview": Preview(args[1]); return 0;      // preview <folder>: a picture of each page of the installer
                case "pair": Pairing.Save(args[1], args.Length > 2 ? args[2] : null); return 0; // pair <name> [install code]: with no window, for tests and scripts
                case "claim": Console.WriteLine(Pairing.Claim(args[1])); return 0; // claim <relay url>: tests
                case "icon": Icons(args[1]); return 0;           // icon <folder>: the pictures for app.ico and the 3 states
                case "fetch": return Fetch(args[1], args[2]);    // fetch <releases url> <version>: tests the download and its checks
                case "keep-choices":                             // the MSI, after an update
                    if (Config.Load()?.WithWindows == false) StartMode.WithWindows = false;
                    PowerTracker.RemoveLeftovers();
                    return 0;
                case "logon": if (Pairing.IsPaired && StartMode.WithWindows) TrayIcon.Run(); return 0;
                case "setup": return Setup();                    // the Start menu
            }
            // At the end of the MSI.
            if (!Pairing.IsPaired) return Setup();
            TrayIcon.Run();
            return 0;
        }

        /// <summary>The window writes settings for the whole PC, so it runs as administrator. This process waits for it.</summary>
        private static int Setup()
        {
            if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                var form = new SetupForm();
                Application.Run(form);
                return form.Result;
            }
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "setup") { Verb = "runas", UseShellExecute = true }))
                {
                    p?.WaitForExit();
                    // Asked for there, done here: what the update opens must not get the administrator rights of that window.
                    if (p?.ExitCode == SetupForm.WantsUpdate) Updater.Open(Updater.Download(Updater.Find(Updater.Current)));
                    else if (Pairing.IsPaired) TrayIcon.Run(); // at once if there is one
                }
            }
            catch (Win32Exception) { } // the person said no
            catch (Exception e) { MessageBox.Show(e.GetBaseException().Message, "BatWatch", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            return 0;
        }

        private static void Icons(string folder)
        {
            foreach (var size in new[] { 16, 20, 24, 32, 48, 64, 256 })
                using (var image = Mark.Draw(size, Mark.Good, plate: true)) image.Save(System.IO.Path.Combine(folder, "app" + size + ".png"));
            foreach (var (name, color) in new[] { ("good", Mark.Good), ("bad", Mark.Bad), ("off", Mark.Off) })
                foreach (var size in new[] { 16, 24, 32 })
                    using (var image = Mark.Draw(size, color, plate: false)) image.Save(System.IO.Path.Combine(folder, name + size + ".png"));
        }

        private static void Preview(string folder)
        {
            Codes.Sample = new Codes { Install = "https://relais.example/#code", View = "https://relais.example/s/vue" };
            foreach (SetupForm.Page page in Enum.GetValues(typeof(SetupForm.Page)))
                using (var form = new SetupForm(page) { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, 0), ShowInTaskbar = false })
                {
                    form.Show();
                    Application.DoEvents();
                    using (var image = new System.Drawing.Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
                        image.Save(System.IO.Path.Combine(folder, page + ".png"));
                    }
                }
        }

        private static int Fetch(string releases, string than)
        {
            try
            {
                var found = Updater.Find(Version.Parse(than), releases);
                Console.WriteLine(found == null ? "a jour" : "version " + found.Version + ", " + new System.IO.FileInfo(Updater.Download(found, releases)).Length + " octets, signature valide");
                return 0;
            }
            catch (Exception e) { Console.WriteLine("refus : " + e.GetBaseException().Message); return 1; }
        }

        private static void Probe()
        {
            var cpu = new CpuMeter();
            var net = new NetMeter();
            for (var i = 0; i < 6; i++) { net.Sample(); Thread.Sleep(200); }
            Console.WriteLine(new JavaScriptSerializer().Serialize(new
            {
                onSince = PowerHistory.OnSince().ToLocalTime().ToString("s"),
                cpu = cpu.Read(),
                ram = Machine.Memory().usedPercent,
                gpu = Gpu.Read(false),
                gpuWithoutNvidia = Gpu.Read(true),
                disks = Machine.Disks(),
                net = net.Read(),
            }));
        }

        private static int RunHere(string[] args)
        {
            var config = Config.Load(args[1]);
            if (config == null) return 2;
            using (var t = new Tracker(config, s => Console.WriteLine(s.Line)))
            {
                t.Start();
                Thread.Sleep(int.Parse(args[2]) * 1000);
                if (args.Length > 3) t.GoingDown(args[3] == "shutdown");
            }
            return 0;
        }
    }
}
