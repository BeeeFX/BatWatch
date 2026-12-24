using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BatWatch
{
    /// <summary>Links this PC to a relay, and changes its settings later: one window, one page at a time.</summary>
    public sealed class SetupForm : Form
    {
        public enum Page { Start, Relay, Welcome, Working, Done, Manage }

        private const string Help = "https://github.com/BeeeFX/BatWatch#ajouter-un-pc";
        private const string Deploy = "https://deploy.workers.cloudflare.com/?url=https://github.com/BeeeFX/BatWatch/tree/main/relay";
        private static readonly Color Graphite = Color.FromArgb(0x24, 0x26, 0x2B), Quiet = Color.FromArgb(0x5C, 0x60, 0x6A), Good = Color.FromArgb(0x15, 0x80, 0x3D);

        private readonly TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(24, 16, 24, 8), AutoScroll = false };
        private readonly FlowLayoutPanel footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 12), BackColor = Color.FromArgb(0xF3, 0xF4, 0xF6) };
        private readonly TextBox name = new TextBox { MaxLength = 32, Dock = DockStyle.Fill };
        private readonly TextBox code = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
        private readonly TextBox address = new TextBox { Dock = DockStyle.Fill };
        private readonly Label message = new Label { AutoSize = true, Margin = new Padding(0, 12, 0, 0), ForeColor = Color.Firebrick };
        private readonly Label live = new Label { AutoSize = true, Margin = new Padding(0, 6, 0, 0), ForeColor = Quiet };
        private readonly Timer timer = new Timer { Interval = 1000 };
        private readonly CheckBox withWindows = Check("Lancer BatWatch avec Windows"), cpu = Check("CPU"), ram = Check("RAM"), gpu = Check("GPU"), disks = Check("Disques"), net = Check("Connexion");
        private Updater.Release found;
        private Page page;

        /// <summary>The exit code that asks the process without administrator rights to install the update.</summary>
        public const int WantsUpdate = 10;
        public int Result { get; private set; }

        public SetupForm() : this(CurrentConfig != null ? Page.Manage : Page.Start) { }

        public SetupForm(Page first)
        {
            Text = "BatWatch";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 610);
            BackColor = Color.White;

            Controls.Add(body);
            Controls.Add(footer);
            Controls.Add(Header());
            name.Text = CurrentConfig?.Name ?? Environment.MachineName;
            var now = CurrentConfig ?? new Config();
            withWindows.Checked = now.WithWindows;
            cpu.Checked = now.SendCpu; ram.Checked = now.SendRam; gpu.Checked = now.SendGpu; disks.Checked = now.SendDisks; net.Checked = now.SendNet;
            if (first == Page.Manage && Config.Load() != null) Pairing.StartIfStopped();
            timer.Tick += (s, e) => ShowLive();
            timer.Start();
            FormClosing += (s, e) => e.Cancel = page == Page.Working; // half a change helps nobody
            Show(first);
        }

        private static Config CurrentConfig => Config.Load() ?? Pairing.Previous;

        private Control Header()
        {
            var band = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Graphite };
            var logo = new PictureBox { Image = new Icon(Icon, 48, 48).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(24, 22, 48, 48) };
            band.Controls.Add(logo);
            band.Controls.Add(new Label { Text = "BatWatch", ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 16f), AutoSize = true, Location = new Point(84, 16) });
            band.Controls.Add(new Label { Text = "Vois depuis ton iPhone si ce PC est allumé", ForeColor = Color.FromArgb(0xC9, 0xCC, 0xD4), AutoSize = true, Location = new Point(86, 50) });
            return band;
        }

        // --- Pages --------------------------------------------------------------------------------
        private void Show(Page next)
        {
            page = next;
            SuspendLayout();
            body.Controls.Clear();
            body.RowStyles.Clear();
            footer.Controls.Clear();
            message.Text = "";
            switch (next)
            {
                case Page.Start:
                    Add(Title("Bienvenue"));
                    Add(Paragraph("BatWatch montre sur un widget iPhone si tes PC sont allumés, depuis quand, et comment ils vont."));
                    Add(Choice("Première installation", "Je n'ai encore rien. L'installateur m'aide à tout mettre en place, gratuitement.", () => Show(Page.Relay)));
                    Add(Choice("J'ai déjà un code", "Un autre de mes PC est déjà suivi, et j'ajoute celui-ci.", () => Show(Page.Welcome)));
                    Command("Annuler", false, () => Close());
                    break;
                case Page.Relay:
                    Add(Title("1.  Crée ton relais"));
                    Add(Paragraph("C'est lui qui répond au widget quand ce PC est éteint. Il est à toi seul, sur ton compte Cloudflare. Il faut un compte Cloudflare et un compte GitHub, gratuits. Garde les choix proposés et attends la fin."));
                    Add(Small("Créer mon relais dans le navigateur", () => Open(Deploy)));
                    Add(Title("2.  Colle son adresse"));
                    Add(Paragraph("Elle ressemble à https://batwatch.ton-nom.workers.dev"));
                    Add(Row(address, "Coller", () => { address.Text = ClipboardText(); message.Text = ""; }));
                    Add(Title("3.  Donne un nom à ce PC"));
                    Add(name);
                    Add(message);
                    AcceptButton = Command("Relier ce PC", true, InstallFirst);
                    Command("Retour", false, () => Show(Page.Start));
                    break;
                case Page.Welcome:
                    Add(Paragraph("Un petit service enverra l'état de ce PC à ton relais chaque minute. Il démarre avec Windows."));
                    Add(Caption("Nom de ce PC sur le widget"));
                    Add(name);
                    Add(Caption("Code d'installation"));
                    Add(CodeRow());
                    Add(Link("Où trouver ce code ?", Help));
                    Add(message);
                    AcceptButton = Command("Relier ce PC", true, Install);
                    Command("Retour", false, () => Show(Page.Start));
                    TakeCodeFromClipboard(quiet: true);
                    break;
                case Page.Working:
                    Add(Title("Un instant…"));
                    Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 8, Margin = new Padding(0, 16, 0, 0) });
                    break;
                case Page.Done:
                    Add(Title("C'est prêt", Good));
                    Add(Paragraph("Ce PC apparaîtra sur ton widget sous le nom « " + name.Text.Trim() + " ». Touche le widget pour l'actualiser."));
                    Add(live);
                    AddCodes(widget: true);
                    AcceptButton = Command("Terminer", true, () => Close());
                    break;
                case Page.Manage:
                    Add(Title(Config.Load() != null ? "BatWatch " + Updater.Current.ToString(3) : "Reprendre les réglages de PowerTracker"));
                    Add(live);
                    Add(Caption("Nom de ce PC sur le widget"));
                    Add(name);
                    Add(Caption("Ce que ce PC envoie, en plus de son nom et de son état"));
                    Add(Row(cpu, ram, gpu, disks, net));
                    Add(withWindows);
                    Add(Paragraph("Sans ça, ce PC restera « Injoignable » après un redémarrage, jusqu'à ce que tu ouvres BatWatch."));
                    Add(Caption("Changer de relais (vide : garder l'actuel)"));
                    Add(CodeRow());
                    AddCodes(widget: false);
                    Add(message);
                    AcceptButton = Command(Config.Load() != null ? "Enregistrer" : "Reprendre", true, Install);
                    Command("Fermer", false, () => Close());
                    Command(found == null ? "Chercher une mise à jour" : "Installer la version " + found.Version, false, Update);
                    break;
            }
            Add(new Panel { Size = new Size(1, 1), Margin = new Padding(0) }); // the last row takes the room that is left
            ShowLive();
            ResumeLayout(true);
        }

        private void ShowLive()
        {
            if (page != Page.Done && page != Page.Manage) return;
            var s = Status.Load();
            live.Text = s != null ? s.Line : Config.Load() != null || page == Page.Done ? "En attente du service…" : "Le nom et le relais de ce PC sont gardés.";
            live.ForeColor = s != null && s.ok && s.IsFresh ? Good : Quiet;
        }

        // --- Actions ------------------------------------------------------------------------------
        private async void Install()
        {
            var pc = name.Text.Trim();
            var typed = code.Text.Trim();
            if (pc.Length == 0) { message.Text = "Donne un nom à ce PC."; return; }
            if (typed.Length == 0 && CurrentConfig == null) { message.Text = "Colle ton code d'installation."; return; }
            var settingsOnly = typed.Length == 0 && Config.Load() != null;
            // Read here: the work runs beside the window.
            var (a, b, c, d, e, w) = (cpu.Checked, ram.Checked, gpu.Checked, disks.Checked, net.Checked, withWindows.Checked);
            Action<Config> choose = x => { x.SendCpu = a; x.SendRam = b; x.SendGpu = c; x.SendDisks = d; x.SendNet = e; x.WithWindows = w; };
            if (await Work(() => Pairing.Save(pc, typed.Length == 0 ? null : typed, choose)))
            {
                code.Clear();
                Show(settingsOnly ? Page.Manage : Page.Done);
                if (settingsOnly) { message.ForeColor = Good; message.Text = "C'est enregistré."; }
            }
        }

        private async void InstallFirst()
        {
            var pc = name.Text.Trim();
            message.ForeColor = Color.Firebrick;
            if (!Config.TryParseRelay(address.Text, out var relay)) { message.Text = "Colle l'adresse de ton relais. Elle commence par https://"; return; }
            if (pc.Length == 0) { message.Text = "Donne un nom à ce PC."; return; }
            string claimed = null;
            if (await Work(() => { claimed = Pairing.Claim(relay); Pairing.Save(pc, claimed); })) { Show(Page.Done); return; }
            if (claimed == null) return;
            // The relay is ours now, but the rest failed. Its code must not be lost: go on with it.
            var why = message.Text;
            Show(Page.Welcome);
            code.Text = claimed;
            message.Text = why;
        }

        private new async void Update()
        {
            if (found != null) { Result = WantsUpdate; Close(); return; }
            if (!await Work(() => found = Updater.Find(Updater.Current))) return;
            Show(Page.Manage);
            message.ForeColor = Good;
            message.Text = found == null ? "BatWatch est à jour." : "La version " + found.Version + " est disponible.";
        }

        /// <summary>Does the work on its own page. On a problem it comes back and says why.</summary>
        private async Task<bool> Work(Action work)
        {
            var before = page;
            Show(Page.Working);
            try { await Task.Run(work); page = Page.Done; return true; }
            catch (Exception e)
            {
                Show(before);
                message.ForeColor = Color.Firebrick;
                message.Text = e.GetBaseException().Message;
                return false;
            }
        }

        private void TakeCodeFromClipboard(bool quiet)
        {
            var text = ClipboardText();
            if (Config.TryParseInstallCode(text, out _, out _)) { code.Text = text; message.Text = ""; }
            else if (!quiet) { message.ForeColor = Color.Firebrick; message.Text = "Le presse-papiers ne contient pas un code d'installation. Il commence par https://"; }
        }

        private static string ClipboardText()
        {
            try { return Clipboard.GetText().Trim(); }
            catch (System.Runtime.InteropServices.ExternalException) { return ""; } // another program holds the clipboard
        }

        /// <summary>What comes after this PC: the widget on the iPhone, and the other PCs.</summary>
        private void AddCodes(bool widget)
        {
            var codes = Codes.Load();
            if (codes == null) return;
            if (widget && codes.View != null)
            {
                Add(Title("Mets le widget sur ton iPhone"));
                Add(Paragraph("Si tu ne l'as pas encore : copie la demande, colle-la dans une nouvelle discussion de l'app Claude, puis suis sa réponse. Il faut iOS 26.4 ou plus."));
                Add(Copy("Copier la demande pour Claude", codes.WidgetRequest));
                Add(Title("Ajoute tes autres PC"));
                Add(Paragraph("Lance ce même installateur dessus, choisis « J'ai déjà un code » et colle celui-ci. Garde-le pour toi."));
            }
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            row.Controls.Add(Copy("Copier le code d'installation", codes.Install));
            if (!widget && codes.View != null) row.Controls.Add(Copy("Copier la demande de widget", codes.WidgetRequest));
            Add(row);
        }

        // --- Parts --------------------------------------------------------------------------------
        private void Add(Control c)
        {
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(c);
        }
        private Size Wide => new Size(ClientSize.Width - body.Padding.Horizontal - 8, 0);
        private Label Title(string text, Color? color = null) => new Label { Text = text, AutoSize = true, MaximumSize = Wide, Font = new Font("Segoe UI Semibold", 13f), ForeColor = color ?? Color.Black, Margin = new Padding(0, 4, 0, 0) };
        private Label Paragraph(string text) => new Label { Text = text, AutoSize = true, MaximumSize = Wide, ForeColor = Quiet, Margin = new Padding(0, 4, 0, 0) };
        private static Label Caption(string text) => new Label { Text = text, AutoSize = true, Margin = new Padding(0, 14, 0, 4) };

        private static CheckBox Check(string text) => new CheckBox { Text = text, AutoSize = true, Checked = true, Margin = new Padding(0, 2, 14, 0) };

        private static Control Row(params Control[] items)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            row.Controls.AddRange(items);
            return row;
        }

        private Control CodeRow() => Row(code, "Coller", () => TakeCodeFromClipboard(quiet: false));

        private static Control Row(Control field, string action, Action click)
        {
            var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var paste = new Button { Text = action, AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
            paste.Click += (s, e) => click();
            row.Controls.Add(field, 0, 0);
            row.Controls.Add(paste, 1, 0);
            return row;
        }

        private static Control Link(string text, string url)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            link.LinkClicked += (s, e) => Open(url);
            return link;
        }

        /// <summary>Through Explorer: the browser must not get the administrator rights of this window.</summary>
        private static void Open(string url) => Process.Start("explorer.exe", "\"" + url + "\"");

        private static Button Small(string text, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 8, 8, 4), FlatStyle = FlatStyle.System };
            b.Click += (s, e) => click();
            return b;
        }

        private static Button Copy(string text, string value)
        {
            Button b = null;
            b = Small(text, () =>
            {
                try { Clipboard.SetText(value); b.Text = "Copié"; }
                catch (System.Runtime.InteropServices.ExternalException) { b.Text = "Presse-papiers occupé, réessaie"; }
            });
            return b;
        }

        private Button Choice(string title, string text, Action click)
        {
            var b = new Button
            {
                Text = title + "\n" + text, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, Height = 84, Padding = new Padding(14, 6, 14, 6),
                Margin = new Padding(0, 14, 0, 0), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0xF3, 0xF4, 0xF6),
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(0xD5, 0xD8, 0xDE);
            b.Click += (s, e) => click();
            return b;
        }

        private Button Command(string text, bool main, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, Padding = new Padding(12, 4, 12, 4), Margin = new Padding(8, 0, 0, 0), FlatStyle = main ? FlatStyle.Flat : FlatStyle.System };
            if (main) { b.BackColor = Graphite; b.ForeColor = Color.White; b.FlatAppearance.BorderSize = 0; }
            b.Click += (s, e) => click();
            footer.Controls.Add(b);
            return b;
        }
    }
}
