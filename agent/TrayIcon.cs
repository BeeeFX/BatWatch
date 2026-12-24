using System;
using System.Diagnostics;
using System.Drawing;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace BatWatch
{
    /// <summary>The icon by the clock. It shows what the service does, and says when there is a new version. Closing it stops nothing.</summary>
    public sealed class TrayIcon : ApplicationContext
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);
        private readonly NotifyIcon icon = new NotifyIcon();
        private readonly Timer timer = new Timer { Interval = 5000 };
        private readonly ToolStripMenuItem state = new ToolStripMenuItem { Enabled = false }, load = new ToolStripMenuItem { Enabled = false }, update = new ToolStripMenuItem();
        private readonly Icon good = Draw(Mark.Good), bad = Draw(Mark.Bad), off = Draw(Mark.Off);
        private readonly ClosableWindow window;
        private DateTime nextCheck = DateTime.UtcNow.AddMinutes(2);
        private Updater.Release found;
        private bool busy;

        /// <summary>Runs until the person closes it, or at once if this person has one already.</summary>
        public static void Run()
        {
            using (var one = new Mutex(false, @"Local\BatWatchTray"))
            {
                bool mine;
                try { mine = one.WaitOne(3000); } // after an update the old one may still be leaving
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) return;
                Application.Run(new TrayIcon());
                one.ReleaseMutex();
            }
        }

        private TrayIcon()
        {
            window = new ClosableWindow(ExitThread);
            var menu = new ContextMenuStrip();
            menu.Items.Add(state);
            menu.Items.Add(load);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Ouvrir BatWatch…", null, (s, e) => OpenSetup());
            menu.Items.Add(update);
            menu.Items.Add("Masquer cette icône", null, (s, e) => ExitThread());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Version " + Updater.Current.ToString(3)) { Enabled = false });
            menu.Opening += (s, e) => Refresh();
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (s, e) => OpenSetup();
            icon.BalloonTipClicked += (s, e) => { if (found != null) Install(); };
            update.Click += (s, e) => { if (found != null) Install(); else Check(asked: true); };
            timer.Tick += (s, e) => { Refresh(); if (DateTime.UtcNow > nextCheck) Check(asked: false); };
            Refresh();
            icon.Visible = true;
            timer.Start();
        }

        private void Refresh()
        {
            var running = ServiceRuns();
            var s = running ? Status.Load() : null;
            var fresh = s != null && s.IsFresh;
            var text = !running ? "Service arrêté" : s == null ? "Démarrage…" : fresh ? s.text : "Pas de nouvelles du service";
            icon.Icon = !running ? off : fresh && s.ok ? good : bad;
            state.Text = text + (fresh ? " à " + s.at.ToLocalTime().ToString("HH:mm") : "");
            load.Visible = fresh;
            if (fresh) load.Text = $"CPU {s.cpu:0} %, RAM {s.ram:0} %" + (s.gpu == null ? "" : $", GPU {s.gpu:0} %");
            update.Text = found == null ? "Chercher une mise à jour" : "Installer la version " + found.Version;
            update.Enabled = !busy;
            var tip = (s?.name ?? "BatWatch") + " : " + state.Text;
            icon.Text = tip.Length > 63 ? tip.Substring(0, 62) + "…" : tip; // Windows allows 63
        }

        private async void Check(bool asked)
        {
            if (busy) return;
            busy = true;
            nextCheck = DateTime.UtcNow + CheckEvery;
            try
            {
                var newer = await Task.Run(() => Updater.Find(Updater.Current));
                // Say it once for each version, not every 6 hours.
                if (newer != null && (asked || newer.Version != found?.Version)) Say("BatWatch " + newer.Version + " est disponible", "Clique ici pour l'installer.");
                else if (asked) Say("BatWatch est à jour", "Version " + Updater.Current.ToString(3));
                found = newer;
            }
            catch (Exception e) { if (asked) Say("Recherche impossible", e.GetBaseException().Message); } // offline: the next one is in a few hours
            finally { busy = false; }
        }

        private async void Install()
        {
            if (busy) return;
            busy = true;
            try
            {
                var release = found;
                var msi = await Task.Run(() => Updater.Download(release));
                Updater.Open(msi); // it closes this icon, and starts the new one at its end
            }
            catch (Exception e) { Say("Mise à jour impossible", e.GetBaseException().Message); }
            finally { busy = false; }
        }

        private void Say(string title, string text) => icon.ShowBalloonTip(10000, title, text, ToolTipIcon.None);

        private static bool ServiceRuns()
        {
            try { using (var s = new ServiceController(TrackerService.Id)) return s.Status == ServiceControllerStatus.Running; }
            catch (InvalidOperationException) { return false; } // not installed
        }

        private static void OpenSetup() => Process.Start(Application.ExecutablePath, "setup");

        protected override void ExitThreadCore()
        {
            timer.Stop();
            icon.Visible = false;
            icon.Dispose();
            window.DestroyHandle();
            base.ExitThreadCore();
        }

        private static Icon Draw(Color color)
        {
            using (var image = Mark.Draw(SystemInformation.SmallIconSize.Width, color, plate: false))
                return Icon.FromHandle(image.GetHicon());
        }

        /// <summary>A window that nobody sees. Windows Installer asks it to close before it replaces this program.</summary>
        private sealed class ClosableWindow : NativeWindow
        {
            private const int Close = 0x10, EndSession = 0x16;
            private readonly Action close;

            public ClosableWindow(Action close)
            {
                this.close = close;
                CreateHandle(new CreateParams { Caption = "BatWatch" });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Close || m.Msg == EndSession && m.WParam != IntPtr.Zero) { close(); return; }
                base.WndProc(ref m);
            }
        }
    }
}
