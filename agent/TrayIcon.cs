using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace PowerTracker
{
    /// <summary>The icon by the clock. It only shows what the service does: closing it stops nothing.</summary>
    public sealed class TrayIcon : ApplicationContext
    {
        private readonly NotifyIcon icon = new NotifyIcon();
        private readonly Timer timer = new Timer { Interval = 5000 };
        private readonly ToolStripMenuItem state = new ToolStripMenuItem { Enabled = false }, load = new ToolStripMenuItem { Enabled = false };
        private readonly Icon good = Draw(Color.FromArgb(0x4A, 0xDE, 0x80)), bad = Draw(Color.FromArgb(0xF9, 0xBE, 0x45)), off = Draw(Color.FromArgb(0x8A, 0x8D, 0x96));
        private readonly DateTime started = File.GetLastWriteTimeUtc(Installer.Exe);

        /// <summary>Runs until the person closes it. False if this person has one already.</summary>
        public static bool Run()
        {
            using (var one = new Mutex(false, @"Local\PowerTrackerTray"))
            {
                bool mine;
                try { mine = one.WaitOne(3000); } // after an update the old one may still be leaving
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) return false;
                Application.Run(new TrayIcon());
                one.ReleaseMutex();
                return true;
            }
        }

        private TrayIcon()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add(state);
            menu.Items.Add(load);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Ouvrir PowerTracker…", null, (s, e) => OpenSetup());
            menu.Items.Add("Masquer cette icône", null, (s, e) => ExitThread());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Version " + Updater.Current.ToString(3)) { Enabled = false });
            menu.Opening += (s, e) => Refresh();
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (s, e) => OpenSetup();
            timer.Tick += (s, e) => { if (!Moved()) Refresh(); };
            Refresh();
            icon.Visible = true;
            timer.Start();
        }

        private void Refresh()
        {
            var running = ServiceRuns();
            var s = running ? Status.Load() : null;
            var fresh = s != null && s.IsFresh;
            var works = fresh && s.ok;
            var text = !running ? "Service arrêté" : s == null ? "Démarrage…" : fresh ? s.text : "Pas de nouvelles du service";
            icon.Icon = !running ? off : works ? good : bad;
            state.Text = text + (fresh ? " à " + s.at.ToLocalTime().ToString("HH:mm") : "");
            load.Visible = fresh;
            if (fresh) load.Text = $"CPU {s.cpu:0} %, RAM {s.ram:0} %" + (s.gpu == null ? "" : $", GPU {s.gpu:0} %");
            var tip = (s?.name ?? "PowerTracker") + " : " + state.Text;
            icon.Text = tip.Length > 63 ? tip.Substring(0, 62) + "…" : tip; // Windows allows 63
        }

        private static bool ServiceRuns()
        {
            try { using (var s = new ServiceController(TrackerService.Id)) return s.Status == ServiceControllerStatus.Running; }
            catch (InvalidOperationException) { return false; } // not installed
        }

        /// <summary>After an update or an uninstall this program is an old copy: hand over to the new one, or leave.</summary>
        private bool Moved()
        {
            if (!File.Exists(Installer.Exe))
            {
                if (!Installer.IsInstalled) ExitThread();
                return true; // being replaced just now
            }
            if (File.GetLastWriteTimeUtc(Installer.Exe) == started) return false;
            Process.Start(Installer.Exe);
            ExitThread();
            return true;
        }

        private static void OpenSetup() => Process.Start(Installer.Exe, "setup");

        protected override void ExitThreadCore()
        {
            timer.Stop();
            icon.Visible = false;
            icon.Dispose();
            base.ExitThreadCore();
        }

        private static Icon Draw(Color light)
        {
            var size = SystemInformation.SmallIconSize.Width;
            using (var image = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(image))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Plate(g, Color.FromArgb(0x24, 0x26, 0x2B), 0, size - 1, size * 0.24f);
                    Plate(g, light, size * 0.26f, size * 0.48f, size * 0.12f);
                }
                return Icon.FromHandle(image.GetHicon());
            }
        }

        private static void Plate(Graphics g, Color color, float at, float side, float radius)
        {
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                float d = radius * 2, end = at + side - d;
                path.AddArc(at, at, d, d, 180, 90);
                path.AddArc(end, at, d, d, 270, 90);
                path.AddArc(end, end, d, d, 0, 90);
                path.AddArc(at, end, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }
    }
}
