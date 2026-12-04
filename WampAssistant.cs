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
    private static readonly Lazy<Icon> IconResource = new Lazy<Icon>(() => Icon.ExtractAssociatedIcon(Application.ExecutablePath));
    internal static Icon AppIcon { get { return IconResource.Value; } }

    [STAThread]
    private static void Main(string[] args)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 1 && args[0] == "--auto-pc-check")
        {
            try { Environment.ExitCode = DesktopPhp.Check(); }
            catch (Exception error)
            {
                try { DesktopPhp.RecordCheck(error.Message); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Environment.ExitCode = 1;
            }
            return;
        }
        if (args.Length == 3 && args[0] == "--auto-pc-apply")
        {
            try { Environment.ExitCode = DesktopPhp.Apply(args[1], args[2]); }
            catch (Exception error)
            {
                Environment.ExitCode = 1;
                UpdateDialog.Notice(null, "Mise à jour PHP interrompue", error.Message);
            }
            return;
        }
        if (args.Length == 1 && (args[0] == "--auto-php" || args[0] == "--resume-auto-php"))
        {
            Environment.ExitCode = AutomaticPhp.Run(args[0] == "--resume-auto-php");
            return;
        }
        if (args.Length == 1 && args[0] == "--resume-install" && !InstallContinuation.Exists()) return;
        if (args.Length == 2 && args[0] == "--configure-auto")
        {
            try
            {
                if (!AutomaticPhp.IsAdministrator()) throw new UnauthorizedAccessException("Des droits administrateur sont nécessaires.");
                string root = Path.GetFullPath(args[1]);
                Application.Run(new AutomaticPhpForm(root, true));
            }
            catch (Exception error) { UpdateDialog.Notice(null, "Règles automatiques PHP", error.Message); }
            return;
        }
        if (args.Length > 0 && args[0] == "--check")
        {
            string root = args.Length > 1 ? args[1] : null;
            try
            {
                var wamp = WampInstallation.Find(root);
                if (wamp == null) return;
                var packages = WampCatalog.Available(WampCatalog.Parse(WampCatalog.ReadPage(WampCatalog.Home)), wamp, false);
                try
                {
                    var unattended = AutomaticPhp.ReadRulesFor(wamp.Root);
                    var desktop = DesktopPhp.ReadRulesFor(wamp.Root);
                    if (desktop != null) unattended.AddRange(desktop.Rules);
                    packages.RemoveAll(package => package.Component == "PHP" && unattended.Any(rule => rule.Matches(package.Version)));
                }
                catch (Exception error)
                {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Xml.XmlException)) throw;
                }
                string fingerprint = String.Join("\n", packages.Select(p => p.Url.ToString()).OrderBy(url => url));
                string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WampAssistant");
                Directory.CreateDirectory(state);
                string last = Path.Combine(state, "last-notification.txt");
                if (fingerprint.Length == 0 || (File.Exists(last) && File.ReadAllText(last) == fingerprint)) return;
                var answer = UpdateDialog.ShowAvailable(packages);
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

internal sealed partial class AssistantForm : Form
{
    private string selectedRoot;
    private WampInstallation wamp;
    private List<WampPackage> catalog = new List<WampPackage>();
    private VcPrerequisites prerequisites;
    private InstallContinuation continuation;
    private bool inventoryReady, busy, scheduled, schedulerAvailable, restarting;

    internal AssistantForm(string root)
    {
        selectedRoot = root;
        Text = "WampAssistant";
        Icon = Program.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();
        refresh.Click += async (sender, e) => await RefreshAsync();
        browse.Click += (sender, e) => Browse();
        list.SelectedIndexChanged += (sender, e) => SetButtons();
        php.SelectedIndexChanged += (sender, e) => SetButtons();
        branches.CheckedChanged += (sender, e) => ShowPackages();
        install.Click += async (sender, e) => await InstallAsync();
        addons.Click += async (sender, e) => await OpenAddonsAsync();
        externalTools.Click += (sender, e) => { using (var dialog = new ExternalToolsForm()) dialog.ShowDialog(this); };
        FormClosed += (sender, e) => {
            try { ExternalTools.StopMailpit(); }
            catch (Exception error) { Debug.WriteLine(error); }
            try { ExternalTools.StopMemurai(); }
            catch (Exception error) { Debug.WriteLine(error); }
        };
        schedule.Click += async (sender, e) => await ToggleScheduleAsync();
        automatic.Click += (sender, e) => OpenAutomaticSettings();
        cancelResume.LinkClicked += (sender, e) => CancelResume();
        Shown += async (sender, e) => {
            string notice = null;
            try
            {
                scheduled = WatchTask.Exists();
                schedulerAvailable = true;
                if (scheduled && WatchTask.Sync())
                    notice = "La veille utilise maintenant une copie indépendante de l’EXE.";
            }
            catch (Exception error)
            {
                if (schedulerAvailable) notice = "La veille n’a pas pu être reconfigurée. " + error.Message;
                else watchStatus.Text = "Planificateur Windows indisponible.";
            }
            try { DesktopPhp.Sync(); }
            catch (Exception error) { notice = "La copie du mode PC n’a pas pu être actualisée. " + error.Message; }
            await RefreshAsync();
            if (notice != null) status.Text = notice;
            if (InstallContinuation.Exists()) await ResumeAsync();
            else AskServerRestart();
        };
        FormClosing += (sender, e) => { if (busy && !(restarting && e.CloseReason == CloseReason.WindowsShutDown)) e.Cancel = true; };
        SetButtons();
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
            ShowPackageState("Recherche des versions disponibles…");
            wamp = null;
            ShowInventory("Détection de WampServer…");
            try { wamp = WampInstallation.Find(selectedRoot); }
            catch
            {
                ShowInventory("Choisis le dossier WampServer pour poursuivre.");
                ShowPackageState("Sélectionne un dossier WampServer puis actualise le catalogue.");
                throw;
            }
            inventoryReady = true;
            ShowInventory();
            if (wamp != null)
            {
                php.Items.AddRange(wamp.Installed("PHP").OrderByDescending(v => v).Cast<object>().ToArray());
                php.SelectedItem = wamp.Php;
                if (php.SelectedIndex < 0 && php.Items.Count > 0) php.SelectedIndex = 0;
            }
            try
            {
                string html = await Task.Run(() => WampCatalog.ReadPage(WampCatalog.Home));
                catalog = WampCatalog.Parse(html);
                prerequisites = new VcPrerequisites(html);
            }
            catch (Exception error)
            {
                ShowPackageState("Catalogue indisponible. Vérifie ta connexion puis clique sur Actualiser.");
                status.Text = error.Message;
                return;
            }
            ShowPackages();
            status.Text = list.Items.Count == 0 ? "Aucun nouveau paquet pour les branches sélectionnées." : "Catalogue actualisé.";
        });
    }

    private void ShowPackages()
    {
        list.Items.Clear();
        if (!inventoryReady || catalog.Count == 0) return;
        list.Items.AddRange(WampCatalog.Available(catalog, wamp, branches.Checked).Cast<object>().ToArray());
        ShowPackageState("Aucun nouveau paquet pour les branches sélectionnées.");
        if (list.Items.Count == 1) list.SelectedIndex = 0;
    }

    private void SetButtons()
    {
        install.Enabled = !busy && (continuation != null || (inventoryReady && list.SelectedItem != null));
        install.Text = continuation != null ? "Reprendre l’installation" :
            inventoryReady && wamp == null ? "Installer WampServer" : "Installer le paquet";
        cancelResume.Visible = continuation != null;
        cancelResume.Enabled = !busy;
        addons.Enabled = !busy && inventoryReady && wamp != null && php.SelectedItem != null;
        refresh.Enabled = browse.Enabled = !busy;
        php.Enabled = !busy && php.Items.Count > 0;
        branches.Enabled = !busy && wamp != null && catalog.Count > 0;
        list.Enabled = !busy;
        activity.Visible = busy;
        schedule.Enabled = !busy && schedulerAvailable && (scheduled || (inventoryReady && wamp != null));
        automatic.Enabled = !busy && inventoryReady && wamp != null;
        schedule.Text = scheduled ? "Désactiver la veille" : "Activer la veille";
        if (schedulerAvailable) watchStatus.Text = scheduled ? "Activée · Tous les jours à midi" : "Désactivée · Vérification à midi";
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
        catch (RestartRequiredException error)
        {
            status.Text = "Installation reportée · Redémarrage Windows requis.";
            UpdateDialog.Notice(this, "Redémarrage nécessaire", error.Message);
        }
        catch (Exception error)
        {
            status.Text = "Action interrompue.";
            UpdateDialog.Notice(this, "Action interrompue", error.Message);
        }
        finally { busy = false; SetButtons(); }
    }

    private async Task InstallAsync()
    {
        if (continuation != null)
        {
            await ResumeAsync();
            return;
        }
        var package = list.SelectedItem as WampPackage;
        if (busy || package == null) return;
        List<VcRuntime> missing;
        try
        {
            missing = prerequisites.Plan(package, wamp, VcPrerequisites.InstalledVersion);
        }
        catch (Exception error)
        {
            UpdateDialog.Notice(this, "Prérequis de l’installation", error.Message);
            return;
        }
        bool addon = package.Component == "PHP" || package.Component == "Apache";
        string target = wamp == null ? "Choisis un dossier neuf dans l’installateur." :
            "Installation cible : " + wamp.Root;
        string runtimePlan = missing.Count == 0 ? "Les prérequis Visual C++ sont présents." :
            "Ces prérequis Visual C++ seront installés en premier :\n" + String.Join("\n", missing);
        if (addon && package.MinimumWampmanager == null && catalog.Any(item => item.Component == "Wampmanager" && item.Version > wamp.Manager))
            runtimePlan += "\nUne mise à jour de Wampmanager est disponible dans le catalogue.";
        if (!UpdateDialog.Confirm(this, "Installer " + package,
            "L’assistant téléchargera et vérifiera l’installateur officiel avant de l’ouvrir.\n\n" + target +
            (addon ? "\nL’activation se fait dans le menu WampServer." : "") + "\n\n" + runtimePlan,
            "Installer le paquet")) return;

        await ExecuteApprovedAsync(new InstallContinuation { Component = package.Component, Version = package.Version,
            Hash = package.Hash, Root = wamp == null ? null : wamp.Root }, package);
    }

    private async Task ResumeAsync()
    {
        try
        {
            continuation = InstallContinuation.Load();
            SetButtons();
            if (continuation == null) return;
            if (!continuation.IsReady(VcPrerequisites.BootId()))
            {
                using (InstallContinuation.Lock())
                {
                    var saved = InstallContinuation.Load();
                    if (saved == null)
                    {
                        continuation = null;
                        SetButtons();
                        return;
                    }
                    InstallContinuation.Arm();
                    OfferRestart("Une installation est en attente. Elle reprendra après ta reconnexion.");
                }
                return;
            }
            if (!continuation.PackageCompleted && !continuation.IsSql && catalog.Count == 0)
            {
                await RefreshAsync();
                if (catalog.Count == 0)
                {
                    status.Text = "Reprise en attente · Catalogue indisponible.";
                    return;
                }
            }
            var package = catalog.FirstOrDefault(continuation.Matches);
            await ExecuteApprovedAsync(continuation, package);
        }
        catch (Exception error)
        {
            status.Text = "Reprise en attente.";
            UpdateDialog.Notice(this, "Reprise de l’installation", error.Message);
        }
    }

    private void OfferRestart(string detail)
    {
        status.Text = "Installation en pause · Redémarrage Windows requis.";
        if (!UpdateDialog.Confirm(this, "Redémarrage nécessaire", detail + "\n\n" + RestartWindows.Question,
            "Redémarrer maintenant", "Plus tard")) return;
        restarting = true;
        try { RestartWindows.Restart(); }
        catch
        {
            restarting = false;
            throw;
        }
    }

    private void AskServerRestart()
    {
        try
        {
            if (AutomaticPhp.IsRestartPending())
                OfferRestart("Une mise à jour automatique de PHP est en attente. Elle reprendra au démarrage du serveur.");
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private void CancelResume()
    {
        if (busy || !Confirm("Annuler la reprise de cette installation ? Les composants déjà installés seront conservés.")) return;
        try
        {
            using (InstallContinuation.Lock()) InstallContinuation.Clear();
            continuation = null;
            SetButtons();
            status.Text = "Reprise annulée.";
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, Text); }
    }

    private async Task ExecuteApprovedAsync(InstallContinuation pending, WampPackage package)
    {
        bool success = false;
        await WorkAsync(pending.Boot == null ? "Vérification des prérequis et installation…" : "Reprise de l’installation…", async () => {
            using (InstallContinuation.Lock())
            {
                var saved = InstallContinuation.Load();
                if (pending.Boot == null && saved != null)
                {
                    continuation = saved;
                    throw new InvalidOperationException("Reprends ou annule d’abord l’installation déjà commencée.");
                }
                if (pending.Boot != null && (saved == null || saved.Boot != pending.Boot || saved.Component != pending.Component ||
                    saved.Version != pending.Version || saved.Root != pending.Root || saved.Hash != pending.Hash))
                {
                    continuation = saved;
                    throw new InvalidOperationException("L’état de reprise a changé. Relance l’assistant.");
                }
                try
                {
                    if (pending.PackageCompleted)
                    {
                        VcPrerequisites.CheckRestart(null);
                        var detected = pending.Root == null ? wamp ?? WampInstallation.Find(null) : WampInstallation.Find(pending.Root);
                        if (!pending.IsInstalled(detected))
                            throw new InvalidOperationException("Windows a redémarré, mais WampAssistant ne retrouve pas la version installée. Vérifie le dossier WampServer.");
                    }
                    else if (pending.IsSql)
                    {
                        VcPrerequisites.CheckRestart(null);
                        await ApplyApprovedSqlAsync(pending);
                    }
                    else
                    {
                        if (package == null) throw new InvalidOperationException("Le paquet autorisé n’est plus disponible avec son empreinte d’origine. Annule la reprise pour choisir un autre paquet.");
                        int code = await Task.Run(() => WampCatalog.Install(package, WampInstallation.Find(pending.Root), prerequisites));
                        if (code != 0) throw new InvalidOperationException("L’installateur s’est terminé avec le code " + code + ".");
                    }
                    if (saved != null) InstallContinuation.Clear();
                    continuation = null;
                    success = true;
                }
                catch (RestartRequiredException restart)
                {
                    continuation = pending;
                    pending.Save(restart);
                    OfferRestart(restart.Message + "\nL’installation reprendra après ta reconnexion.");
                }
            }
        });
        if (success && !pending.IsSql)
        {
            await RefreshAsync();
            if (pending.Boot != null) status.Text = "Installation reprise et terminée.";
        }
    }

    private async Task OpenAddonsAsync()
    {
        if (busy || php.SelectedItem == null) return;
        using (var form = new PhpAddonsForm(wamp, (Version)php.SelectedItem, continuation == null))
        {
            if (form.ShowDialog(this) != DialogResult.OK) return;
            if (form.SpecialAction == "certificate") await CertificateAsync();
            if (form.SpecialAction == "sql") await SqlAsync();
        }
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
        await ExecuteApprovedAsync(new InstallContinuation { Component = "SQL Server", Version = version, Root = wamp.Root }, null);
    }

    private async Task ApplyApprovedSqlAsync(InstallContinuation pending)
    {
        var target = WampInstallation.Find(pending.Root);
        var package = SqlPackage.ForPhp(pending.Version);
        if (target == null || package == null) throw new InvalidOperationException("Installation WampServer ou pilote PHP compatible introuvable.");
        Func<string, bool> acceptLicense = license => (bool)Invoke(new Func<string, bool>(ConfirmOdbcLicense), license);
        string activeOdbc = await Task.Run(() => SqlInstallation.Apply(target, pending.Version, package, acceptLicense));
        status.Text = activeOdbc == null ? "Installation SQL Server annulée." :
            activeOdbc + " détecté. Redémarre les services WampServer pour charger les extensions.";
    }

    private bool ConfirmOdbcLicense(string license)
    {
        using (var dialog = new Form {
            Text = "Licence Microsoft ODBC Driver 18", ClientSize = new Size(570, 390),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, Font = Font
        })
        {
            var text = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, Rtf = license };
            var cancel = new SoftButton("Annuler") { DialogResult = DialogResult.Cancel };
            var accept = new SoftButton("J’accepte et j’installe ODBC", true) { DialogResult = DialogResult.OK };
            var buttons = Flow(accept, cancel);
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
            "Activer la vérification quotidienne à midi pendant ta session Windows ? La veille utilisera sa propre copie de l’assistant.")) return;
        await WorkAsync("Configuration de la veille…", async () => {
            string root = wamp == null ? null : wamp.Root;
            await Task.Run(() => WatchTask.Set(!scheduled, root));
            scheduled = !scheduled;
            status.Text = scheduled ? "Veille quotidienne activée." : "Veille quotidienne désactivée.";
        });
    }

    private void OpenAutomaticSettings()
    {
        if (busy || wamp == null) return;
        try
        {
            using (var settings = new AutomaticPhpForm(wamp.Root, false))
                if (settings.ShowDialog(this) == DialogResult.OK) status.Text = settings.SavedMessage;
        }
        catch (Exception error) { UpdateDialog.Notice(this, "Règles automatiques PHP", error.Message); }
    }
}

internal static class WatchTask
{
    private const int InteractiveToken = 3;
    private const int Update = 4;
    private const int CreateOrUpdate = 6;
    private static string Name { get { return "WampAssistant-" + WindowsIdentity.GetCurrent().User.Value; } }
    private static string WatcherPath
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WampAssistant", "Watcher", "WampAssistant.exe");
        }
    }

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

    internal static bool Sync()
    {
        return SyncTask(TaskFolder(), Name, Application.ExecutablePath, WatcherPath);
    }

    internal static bool SyncTask(object folderObject, string name, string source, string destination)
    {
        dynamic folder = folderObject;
        dynamic task = folder.GetTask(name).Definition;
        dynamic action = task.Actions.Item(1);
        string path = action.Path;
        StageExecutable(source, destination);
        if (String.Equals(path, destination, StringComparison.OrdinalIgnoreCase)) return false;

        action.Path = destination;
        folder.RegisterTaskDefinition(name, task, Update, (string)task.Principal.UserId, null, (int)task.Principal.LogonType, null);
        return true;
    }

    internal static void StageExecutable(string source, string destination)
    {
        if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) return;
        byte[] content = File.ReadAllBytes(source);
        if (File.Exists(destination) && File.ReadAllBytes(destination).SequenceEqual(content)) return;

        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, content);
            if (File.Exists(destination)) File.Replace(temporary, destination, null);
            else File.Move(temporary, destination);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static void Set(bool enabled, string root)
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        dynamic folder = service.GetFolder("\\");
        if (!enabled) { folder.DeleteTask(Name, 0); return; }
        StageExecutable(Application.ExecutablePath, WatcherPath);
        dynamic task = service.NewTask(0);
        string user = WindowsIdentity.GetCurrent().Name;
        task.RegistrationInfo.Description = "Vérifie le catalogue WampServer et signale les mises à jour disponibles.";
        task.Principal.UserId = user;
        task.Principal.LogonType = InteractiveToken;
        task.Settings.StartWhenAvailable = true;
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.ExecutionTimeLimit = "PT30M";
        dynamic trigger = task.Triggers.Create(2); // TASK_TRIGGER_DAILY
        trigger.StartBoundary = DateTime.Today.AddHours(12).ToString("yyyy-MM-dd'T'HH:mm:ss");
        trigger.DaysInterval = (short)1;
        dynamic action = task.Actions.Create(0); // TASK_ACTION_EXEC
        action.Path = WatcherPath;
        action.Arguments = "--check \"" + root.TrimEnd('\\') + "\"";
        folder.RegisterTaskDefinition(Name, task, CreateOrUpdate, user, null, InteractiveToken, null);
    }
}
