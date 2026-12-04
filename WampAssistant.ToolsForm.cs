using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class ExternalToolsForm : Form
{
    private readonly Button runMail = DialogStyle.Button("Démarrer", true);
    private readonly Button openMail = DialogStyle.Button("Ouvrir la boîte de réception");
    private readonly Button installRedis = DialogStyle.Button("Installer Memurai");
    private readonly Button runRedis = DialogStyle.Button("Démarrer en local");
    private readonly Button prepareOracle = DialogStyle.Button("Télécharger le client Oracle");
    private readonly TextBox redisHost = new TextBox { Text = "127.0.0.1", Width = 143, AccessibleName = "Hôte Redis" };
    private readonly NumericUpDown redisPort = new NumericUpDown { Width = 68, Minimum = 1, Maximum = 65535, Value = 6379, AccessibleName = "Port Redis" };
    private readonly CheckBox redisTls = new CheckBox { Text = "TLS", AutoSize = true, Margin = new Padding(6, 4, 8, 0) };
    private readonly Label status = DialogStyle.Label("");
    private readonly TableLayoutPanel content;
    private bool busy;

    internal ExternalToolsForm()
    {
        DialogStyle.SetUp(this, "Outils externes", new Size(690, 515), new Size(605, 450));
        var layout = DialogStyle.Stack(SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize);
        layout.Padding = new Padding(16);
        layout.Controls.Add(DialogStyle.Label("Outils externes", 19, true), 0, 0);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 6, 0, 6) };
        content = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize);
        content.AutoSize = true;
        content.Dock = DockStyle.Top;
        scroll.Controls.Add(content);
        layout.Controls.Add(scroll, 0, 1);
        status.MaximumSize = new Size(555, 0);
        layout.Controls.Add(status, 0, 2);
        Controls.Add(layout);

        var mailButtons = DialogStyle.Actions();
        mailButtons.Controls.AddRange(new Control[] { runMail, openMail });
        content.Controls.Add(Card("Mailpit", "Capture des e-mails de test · SMTP 127.0.0.1:1025 · Web 127.0.0.1:8025", mailButtons), 0, 0);
        runMail.Click += async (sender, e) => await WorkAsync("Configuration de Mailpit…", () => {
            if (ExternalTools.MailpitRunning)
            {
                ExternalTools.StopMailpit();
                return "Mailpit arrêté.";
            }
            ExternalTools.StartMailpit();
            return "Mailpit est prêt à recevoir les e-mails de test.";
        });
        openMail.Click += (sender, e) => Open(ExternalTools.MailpitWeb);

        var redisButtons = DialogStyle.Actions();
        redisButtons.Controls.AddRange(new Control[] { installRedis, runRedis, Link("Options et licences", ExternalTools.MemuraiSite) });
        var test = DialogStyle.Button("Tester Redis");
        var connection = DialogStyle.Actions();
        connection.Margin = new Padding(0, 6, 0, 0);
        redisHost.Margin = redisPort.Margin = new Padding(0, 4, 6, 0);
        connection.Controls.AddRange(new Control[] { redisHost, redisPort, redisTls, test });
        content.Controls.Add(Card("Redis / Memurai", "Démarre Memurai en local ou teste un serveur Redis, y compris sous WSL.",
            redisButtons, connection), 0, 1);
        installRedis.Click += async (sender, e) => {
            if (MessageBox.Show(this, "Ouvrir l’installateur Memurai Developer " + ExternalTools.MemuraiRelease +
                " ? Cette édition est destinée au développement. L’assistant démarre Memurai sur 127.0.0.1 pendant sa session.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            bool restart = false;
            await WorkAsync("Téléchargement et ouverture de l’installateur Memurai…", () => {
                int result = ExternalTools.InstallMemurai();
                if (result == 0) return "Installation Memurai terminée.";
                if (result == 3010 || result == 1641)
                {
                    restart = true;
                    return "Memurai demande un redémarrage de Windows avant utilisation.";
                }
                if (result == 1602) return "Installation Memurai annulée.";
                throw new InvalidOperationException("Code retourné par l’installateur Memurai : " + result + ".");
            });
            if (restart && MessageBox.Show(this, RestartWindows.Question, Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                await WorkAsync("Demande de redémarrage…", () => { RestartWindows.Restart(); return "Redémarrage demandé."; });
        };
        runRedis.Click += async (sender, e) => await WorkAsync("Configuration de Memurai…", () => {
            if (ExternalTools.MemuraiRunning)
            {
                ExternalTools.StopMemurai();
                return "Memurai arrêté.";
            }
            ExternalTools.StartMemurai();
            return "Memurai répond sur 127.0.0.1:6379.";
        });
        test.Click += async (sender, e) => {
            string host = redisHost.Text.Trim();
            int port = (int)redisPort.Value;
            bool tls = redisTls.Checked;
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown) { status.Text = "Renseigne un nom d’hôte ou une adresse IP Redis."; return; }
            await WorkAsync("Test de la connexion Redis…", () => ExternalTools.TestRedis(host, port, tls));
        };

        var oracleButtons = DialogStyle.Actions();
        oracleButtons.Controls.AddRange(new Control[] { prepareOracle, Link("Conditions Oracle", ExternalTools.OracleLicense) });
        content.Controls.Add(Card("Oracle Instant Client", "Prépare le client x64. Active OCI8 ou PDO_OCI dans Compléments PHP.", oracleButtons), 0, 2);
        prepareOracle.Click += async (sender, e) => {
            if (!ConfirmOracle(this)) return;
            await WorkAsync("Téléchargement et vérification du client Oracle…", () => {
                ExternalTools.PrepareOracle();
                return "Client Oracle " + ExternalTools.OracleRelease + " prêt pour la configuration PHP.";
            });
        };
        UpdateButtons();
        FormClosing += (sender, e) => { if (busy) e.Cancel = true; };
    }

    internal static bool ConfirmOracle(IWin32Window owner)
    {
        using (var form = new Form())
        {
            DialogStyle.SetUp(form, "Oracle Instant Client", new Size(445, 160), new Size(445, 195));
            var layout = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize);
            layout.Padding = new Padding(14);
            var text = DialogStyle.Label("En poursuivant, tu acceptes les conditions Oracle pour le paquet Instant Client Basic x64 "
                + ExternalTools.OracleRelease + ".");
            text.MaximumSize = new Size(400, 0);
            layout.Controls.Add(text, 0, 0);
            layout.Controls.Add(Link("Lire les conditions sur le site Oracle", ExternalTools.OracleLicense), 0, 1);
            var buttons = DialogStyle.Actions(true);
            var proceed = DialogStyle.Button("Accepter et continuer", true);
            var cancel = DialogStyle.Button("Annuler");
            proceed.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.AddRange(new Control[] { proceed, cancel });
            layout.Controls.Add(buttons, 0, 3);
            form.Controls.Add(layout);
            form.CancelButton = cancel;
            return form.ShowDialog(owner) == DialogResult.OK;
        }
    }

    private static Control Card(string title, string description, params Control[] actions)
    {
        var rows = new SizeType[actions.Length + 2];
        for (int i = 0; i < rows.Length; i++) rows[i] = SizeType.AutoSize;
        var card = DialogStyle.Stack(rows);
        card.AutoSize = true;
        card.BackColor = Color.White;
        card.Padding = new Padding(12, 7, 12, 7);
        card.Margin = new Padding(0, 0, 0, 6);
        card.Controls.Add(DialogStyle.Label(title, 13, true), 0, 0);
        var caption = DialogStyle.Label(description);
        caption.MaximumSize = new Size(515, 0);
        card.Controls.Add(caption, 0, 1);
        for (int i = 0; i < actions.Length; i++) card.Controls.Add(actions[i], 0, i + 2);
        return card;
    }

    private static LinkLabel Link(string title, string url)
    {
        var link = new LinkLabel { Text = title, AutoSize = true, LinkColor = DialogStyle.Accent, Margin = new Padding(3, 7, 0, 0) };
        link.LinkClicked += (sender, e) => Open(url);
        return link;
    }

    private static void Open(string url)
    {
        try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } }
        catch (Win32Exception error) { MessageBox.Show(error.Message, "Outils externes"); }
    }

    private async Task WorkAsync(string message, Func<string> work)
    {
        if (busy) return;
        busy = true;
        content.Enabled = false;
        status.Text = message;
        try { status.Text = await Task.Run(work); }
        catch (Win32Exception error) { status.Text = error.NativeErrorCode == 1223 ? "Action annulée." : error.Message; }
        catch (Exception error) { status.Text = error.GetBaseException().Message; }
        finally
        {
            busy = false;
            content.Enabled = true;
            UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        bool mailRunning = ExternalTools.MailpitRunning;
        openMail.Enabled = mailRunning;
        runMail.Text = mailRunning ? "Arrêter" : ExternalTools.MailpitInstalled ? "Démarrer" : "Installer et démarrer";
        installRedis.Enabled = !ExternalTools.MemuraiInstalled;
        runRedis.Enabled = ExternalTools.MemuraiInstalled || ExternalTools.MemuraiRunning;
        runRedis.Text = ExternalTools.MemuraiRunning ? "Arrêter" : "Démarrer en local";
        prepareOracle.Text = ExternalTools.OraclePrepared ? "Vérifier le client Oracle" : "Télécharger le client Oracle";
    }
}
