using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length > 0 && args[0] == "--check")
        {
            string root = args.Length > 1 ? args[1] : null;
            try
            {
                var wamp = WampInstallation.Find(root);
                if (wamp == null) return;
                var packages = WampCatalog.Available(WampCatalog.Parse(WampCatalog.ReadPage(WampCatalog.Home)), wamp, false);
                string fingerprint = String.Join("\n", packages.Select(p => p.Url.ToString()).OrderBy(url => url));
                string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WampAssistant");
                Directory.CreateDirectory(state);
                string last = Path.Combine(state, "last-notification.txt");
                if (fingerprint.Length == 0 || (File.Exists(last) && File.ReadAllText(last) == fingerprint)) return;
                var answer = MessageBox.Show(String.Join(Environment.NewLine, packages) +
                    Environment.NewLine + Environment.NewLine + "Ouvrir l’assistant pour examiner ces mises à jour ?",
                    "Mises à jour WampServer", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                if (answer != DialogResult.Cancel) File.WriteAllText(last, fingerprint);
                if (answer == DialogResult.Yes) Application.Run(new AssistantForm(root));
            }
            catch (Exception error)
            {
                string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WampAssistant");
                Directory.CreateDirectory(state);
                File.WriteAllText(Path.Combine(state, "last-check-error.txt"), DateTimeOffset.Now + Environment.NewLine + error.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        Application.Run(new AssistantForm(null));
    }
}

internal sealed class AssistantForm : Form
{
    private readonly Label summary = new Label { AutoSize = true, MaximumSize = new Size(660, 0) };
    private readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(660, 0) };
    private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly ComboBox php = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly CheckBox branches = new CheckBox { Text = "Autres branches PHP", AutoSize = true };
    private readonly Button install = new Button { Text = "Installer le paquet sélectionné", AutoSize = true };
    private readonly Button certificate = new Button { Text = "Configurer cacert.pem", AutoSize = true };
    private readonly Button sql = new Button { Text = "Ajouter les pilotes SQL Server", AutoSize = true };
    private readonly Button schedule = new Button { Text = "Activer la veille quotidienne", AutoSize = true };
    private string selectedRoot;
    private WampInstallation wamp;
    private List<WampPackage> catalog = new List<WampPackage>();
    private bool inventoryReady, busy, scheduled;

    internal AssistantForm(string root)
    {
        selectedRoot = root;
        Text = "Assistant WampServer";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(740, 460);
        MinimumSize = new Size(720, 460);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(246, 248, 250);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 7 };
        for (int i = 0; i < 7; i++)
            layout.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = Text, AutoSize = true, Font = new Font(Font.FontFamily, 19, FontStyle.Bold) });
        layout.Controls.Add(summary);
        layout.Controls.Add(Row(Button("Rechercher les mises à jour", async () => await RefreshAsync()), Button("Choisir le dossier WampServer", Browse), branches));
        layout.Controls.Add(list);
        layout.Controls.Add(Row(install, Button("Prérequis et catalogue", () => Open(WampCatalog.Home.ToString()))));
        layout.Controls.Add(Row(new Label { Text = "Version PHP", AutoSize = true, Margin = new Padding(3, 9, 3, 0) }, php,
            certificate, sql, Button("Aide SQL Server", () => Open(WampOptions.DriverDocs))));
        layout.Controls.Add(Row(schedule, status));

        list.SelectedIndexChanged += (sender, e) => SetButtons();
        php.SelectedIndexChanged += (sender, e) => SetButtons();
        branches.CheckedChanged += (sender, e) => ShowPackages();
        install.Click += async (sender, e) => await InstallAsync();
        certificate.Click += async (sender, e) => await CertificateAsync();
        sql.Click += async (sender, e) => await SqlAsync();
        schedule.Click += async (sender, e) => await ToggleScheduleAsync();
        Shown += async (sender, e) => {
            try { scheduled = WatchTask.Exists(); }
            catch { schedule.Enabled = false; }
            await RefreshAsync();
        };
        FormClosing += (sender, e) => { if (busy) e.Cancel = true; };
        SetButtons();
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        row.Controls.AddRange(controls);
        return row;
    }

    private static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (sender, e) => action();
        return button;
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception error) { MessageBox.Show(error.Message, "Ouverture du lien"); }
    }

    private async void Browse()
    {
        if (busy) return;
        using (var dialog = new FolderBrowserDialog { Description = "Sélectionne le dossier qui contient wampmanager.conf." })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                if (WampInstallation.Read(dialog.SelectedPath) == null)
                    throw new InvalidDataException("Ce dossier ne contient pas une installation WampServer.");
                selectedRoot = dialog.SelectedPath;
                await RefreshAsync();
            }
            catch (Exception error) { status.Text = error.Message; }
        }
    }

    private async Task RefreshAsync()
    {
        if (busy) return;
        await WorkAsync("Lecture de l’installation et du catalogue…", async () => {
            catalog.Clear();
            inventoryReady = false;
            list.Items.Clear();
            php.Items.Clear();
            summary.Text = "Détection de WampServer…";
            wamp = null;
            try { wamp = WampInstallation.Find(selectedRoot); }
            catch
            {
                summary.Text = "Choisis le dossier WampServer pour poursuivre la détection.";
                throw;
            }
            inventoryReady = true;
            if (wamp == null)
                summary.Text = "Aucune installation WampServer x64 détectée. Choisis l’installation complète ou indique un dossier existant.";
            else
            {
                summary.Text = wamp.Root + "  |  Wampmanager " + wamp.Manager + "  |  PHP actif " + wamp.Php + "  |  Apache actif " + wamp.Apache;
                php.Items.AddRange(wamp.Installed("PHP").OrderByDescending(v => v).Cast<object>().ToArray());
                php.SelectedItem = wamp.Php;
                if (php.SelectedIndex < 0 && php.Items.Count > 0) php.SelectedIndex = 0;
            }
            catalog = await Task.Run(() => WampCatalog.Parse(WampCatalog.ReadPage(WampCatalog.Home)));
            ShowPackages();
            status.Text = list.Items.Count == 0 ? "Aucun nouveau paquet pour les branches sélectionnées." : "Catalogue actualisé.";
        });
    }

    private void ShowPackages()
    {
        list.Items.Clear();
        if (!inventoryReady || catalog.Count == 0) return;
        list.Items.AddRange(WampCatalog.Available(catalog, wamp, branches.Checked).Cast<object>().ToArray());
        if (list.Items.Count == 1) list.SelectedIndex = 0;
    }

    private void SetButtons()
    {
        install.Enabled = !busy && inventoryReady && list.SelectedItem != null;
        certificate.Enabled = sql.Enabled = !busy && inventoryReady && wamp != null && php.SelectedItem != null;
        schedule.Enabled = !busy && (scheduled || (inventoryReady && wamp != null));
        schedule.Text = scheduled ? "Désactiver la veille" : "Activer la veille quotidienne";
    }

    private bool Confirm(string text)
    {
        return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private async Task WorkAsync(string message, Func<Task> action)
    {
        if (busy) return;
        busy = true;
        SetButtons();
        status.Text = message;
        try { await action(); }
        catch (Exception error)
        {
            status.Text = "Action interrompue.";
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { busy = false; SetButtons(); }
    }

    private async Task InstallAsync()
    {
        var package = list.SelectedItem as WampPackage;
        if (busy || package == null) return;
        bool addon = package.Component == "PHP" || package.Component == "Apache";
        string target = wamp == null ? "Choisis un dossier neuf dans l’installateur. Vérifie les prérequis Visual C++ avant de continuer." :
            "Installation cible : " + wamp.Root;
        string prerequisite = addon && catalog.Any(p => p.Component == "Wampmanager" && p.Version > wamp.Manager) ?
            "\nUne mise à jour de Wampmanager est disponible. Vérifie si elle est requise pour cet add-on." : "";
        if (!Confirm("Télécharger, vérifier et ouvrir l’installateur officiel de " + package + " ?\n\n" + target +
            (addon ? "\nVérifie les prérequis dans le catalogue. L’activation se fait dans le menu WampServer." : "") + prerequisite)) return;

        bool success = false;
        await WorkAsync("Téléchargement, vérification et lancement de l’installateur…", async () => {
            int code = await Task.Run(() => WampCatalog.Install(package, wamp == null ? null : WampInstallation.Find(wamp.Root)));
            if (code != 0) throw new InvalidOperationException("L’installateur s’est terminé avec le code " + code + ".");
            success = true;
        });
        if (success) await RefreshAsync();
    }

    private async Task CertificateAsync()
    {
        if (busy || php.SelectedItem == null) return;
        var version = (Version)php.SelectedItem;
        if (!Confirm("Mettre à jour le certificat partagé et configurer les deux fichiers INI de PHP " + version + " ?")) return;
        await WorkAsync("Téléchargement et vérification de cacert.pem…", async () => {
            await Task.Run(() => WampOptions.ConfigureCertificate(wamp, version));
            status.Text = "Certificat configuré. Recharge les services WampServer pour appliquer les réglages.";
        });
    }

    private async Task SqlAsync()
    {
        if (busy || php.SelectedItem == null) return;
        var version = (Version)php.SelectedItem;
        var package = SqlPackage.ForPhp(version);
        if (package == null)
        {
            MessageBox.Show(this, "L’installation automatique prend en charge PHP 7.4 et PHP 8.0 à 8.6 (x64 Thread Safe).", Text);
            return;
        }
        string odbc;
        try { odbc = SqlInstallation.FindOdbc(); }
        catch (Exception error) { MessageBox.Show(this, error.Message, Text); return; }
        bool needsOdbc = odbc == null;
        string odbcPlan = needsOdbc
            ? "L’assistant téléchargera Microsoft ODBC Driver 18 x64 et affichera sa licence avant de lancer l’installation."
            : odbc + " x64 est déjà disponible et sera réutilisé.";
        if (!Confirm("Télécharger et activer sqlsrv et pdo_sqlsrv " + package.Release + " pour PHP " + version + " ?\n\n" + odbcPlan)) return;
        await WorkAsync("Téléchargement et validation des pilotes Microsoft…", async () => {
            Func<string, bool> acceptLicense = needsOdbc ? new Func<string, bool>(license =>
                (bool)Invoke(new Func<string, bool>(ConfirmOdbcLicense), license)) : null;
            string activeOdbc = await Task.Run(() => SqlInstallation.Apply(wamp, version, package, acceptLicense));
            status.Text = activeOdbc == null ? "Installation SQL Server annulée." :
                activeOdbc + " détecté. Redémarre les services WampServer pour charger les extensions.";
        });
    }

    private bool ConfirmOdbcLicense(string license)
    {
        using (var dialog = new Form {
            Text = "Licence Microsoft ODBC Driver 18", ClientSize = new Size(700, 500),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, Font = Font
        })
        {
            var text = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, Rtf = license };
            var cancel = new Button { Text = "Annuler", AutoSize = true, DialogResult = DialogResult.Cancel };
            var accept = new Button { Text = "J’accepte et j’installe ODBC", AutoSize = true, DialogResult = DialogResult.OK };
            var buttons = Row(accept, cancel);
            buttons.Dock = DockStyle.Bottom;
            dialog.Controls.Add(text);
            dialog.Controls.Add(buttons);
            dialog.CancelButton = cancel;
            return dialog.ShowDialog(this) == DialogResult.OK;
        }
    }

    private async Task ToggleScheduleAsync()
    {
        if (busy || !Confirm(scheduled ? "Désactiver la vérification quotidienne ?" :
            "Activer la vérification quotidienne à midi, pendant ta session Windows ? Les installations demandent ton accord.")) return;
        await WorkAsync("Configuration de la veille…", async () => {
            string root = wamp == null ? null : wamp.Root;
            await Task.Run(() => WatchTask.Set(!scheduled, root));
            scheduled = !scheduled;
            status.Text = scheduled ? "Veille quotidienne activée." : "Veille quotidienne désactivée.";
        });
    }
}

internal static class WatchTask
{
    private static string Name { get { return "WampAssistant-" + WindowsIdentity.GetCurrent().User.Value; } }

    private static dynamic TaskFolder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service.GetFolder("\\");
    }

    internal static bool Exists()
    {
        dynamic folder = TaskFolder();
        try { return folder.GetTask(Name) != null; }
        catch (Exception error)
        {
            if (error.HResult != unchecked((int)0x80070002)) throw;
            return false;
        }
    }

    internal static void Set(bool enabled, string root)
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        dynamic folder = service.GetFolder("\\");
        if (!enabled) { folder.DeleteTask(Name, 0); return; }
        dynamic task = service.NewTask(0);
        string user = WindowsIdentity.GetCurrent().Name;
        task.RegistrationInfo.Description = "Vérifie le catalogue WampServer et signale les mises à jour disponibles.";
        task.Principal.UserId = user;
        task.Principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Settings.StartWhenAvailable = true;
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.ExecutionTimeLimit = "PT30M";
        dynamic trigger = task.Triggers.Create(2); // TASK_TRIGGER_DAILY
        trigger.StartBoundary = DateTime.Today.AddHours(12).ToString("yyyy-MM-dd'T'HH:mm:ss");
        trigger.DaysInterval = (short)1;
        dynamic action = task.Actions.Create(0); // TASK_ACTION_EXEC
        action.Path = Application.ExecutablePath;
        action.Arguments = "--check \"" + root.TrimEnd('\\') + "\"";
        folder.RegisterTaskDefinition(Name, task, 6, user, null, 3, null);
    }
}
