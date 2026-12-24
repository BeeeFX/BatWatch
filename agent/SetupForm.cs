using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PowerTracker
{
    public sealed class SetupForm : Form
    {
        private readonly TextBox name = new TextBox { MaxLength = 32, Dock = DockStyle.Top };
        private readonly TextBox code = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
        private readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 12, 0, 12) };
        private readonly Button install = new Button { AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        private readonly Button remove = new Button { AutoSize = true, Padding = new Padding(12, 4, 12, 4), Text = "Désinstaller" };
        private readonly Button update = new Button { AutoSize = true, Padding = new Padding(12, 4, 12, 4), Text = "Chercher une mise à jour" };
        private readonly Label codeLabel = Caption("Code d'installation");
        private readonly Timer refresh = new Timer { Interval = 2000 };
        private bool busy;

        public SetupForm()
        {
            Text = "PowerTracker " + Updater.Current.ToString(3);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 300);
            Padding = new Padding(24, 20, 24, 20);
            BackColor = SystemColors.Window;

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.Add(install);
            buttons.Controls.Add(update);
            buttons.Controls.Add(remove);
            // Dock.Top stacks from the last one added.
            Controls.Add(status);
            Controls.Add(code);
            Controls.Add(codeLabel);
            Controls.Add(name);
            Controls.Add(Caption("Nom de ce PC sur le widget"));
            Controls.Add(buttons);
            AcceptButton = install;

            name.Text = Config.Load()?.Name ?? Environment.MachineName;
            install.Click += async (s, e) =>
            {
                var pc = name.Text.Trim();
                if (pc.Length == 0) { Say("Donne un nom à ce PC.", true); return; }
                var typed = code.Text.Trim();
                await Run("Installation…", () => Installer.Install(pc, typed.Length == 0 ? null : typed));
                code.Clear();
            };
            remove.Click += async (s, e) =>
            {
                if (MessageBox.Show(this, "Retirer PowerTracker de ce PC ? Il disparaîtra aussi du widget, avec son historique.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                if (await Run("Désinstallation…", Installer.Uninstall)) Close();
            };
            update.Click += async (s, e) =>
            {
                var result = "";
                if (await Run("Recherche…", () => result = Updater.Run(asked: true))) { busy = true; Say(result); }
            };
            FormClosed += (s, e) => Installer.RemoveFolderLater();
            refresh.Tick += (s, e) => ShowState();
            refresh.Start();
            ShowState();
        }

        private static Label Caption(string text) => new Label { Text = text, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 10, 0, 4) };

        private async Task<bool> Run(string doing, Action work)
        {
            busy = true; install.Enabled = remove.Enabled = update.Enabled = false;
            Say(doing);
            try { await Task.Run(work); busy = false; ShowState(); return true; }
            catch (Exception e) { Say(e.GetBaseException().Message, true); return false; } // stays until the next click
            finally { install.Enabled = remove.Enabled = update.Enabled = true; }
        }

        private void Say(string text, bool problem = false)
        {
            status.ForeColor = problem ? Color.Firebrick : SystemColors.WindowText;
            status.MaximumSize = new Size(ClientSize.Width - Padding.Horizontal, 0);
            status.Text = text;
        }

        private void ShowState()
        {
            if (busy) return;
            var installed = Installer.IsInstalled;
            var isInstalledCopy = string.Equals(Application.ExecutablePath, Installer.Exe, StringComparison.OrdinalIgnoreCase);
            remove.Visible = installed;
            update.Visible = installed && isInstalledCopy;
            install.Text = !installed ? "Installer" : isInstalledCopy ? "Enregistrer" : "Mettre à jour";
            codeLabel.Text = installed ? "Code d'installation (vide : garder le relais actuel)" : "Code d'installation";
            Say(installed ? "Installé. " + Status.Load()?.Line : "Pas encore installé sur ce PC.");
        }
    }
}
