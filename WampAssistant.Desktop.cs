using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

internal static class DesktopPhp
{
    private static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WampAssistant", "AutoPC");
    internal static readonly string Settings = Path.Combine(Home, "php-rules.xml");
    internal static readonly string LastCheck = Path.Combine(Home, "dernier-controle.txt");
    private static readonly string Worker = Path.Combine(Home, "WampAssistant.exe");
    private const int InteractiveToken = 3;
    private const int Limited = 0;

    private static string UserSid
    {
        get
        {
            using (var identity = WindowsIdentity.GetCurrent()) return identity.User.Value;
        }
    }

    private static string StateDirectory(string sid, string root)
    {
        var user = new SecurityIdentifier(sid);
        string path = Path.GetFullPath(root).TrimEnd('\\').ToUpperInvariant();
        using (var sha = SHA256.Create())
        {
            string key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path))).Replace("-", "");
            return Path.Combine(AutomaticPhp.Home, "PC", user.Value, key);
        }
    }

    internal static string Journal(string root)
    {
        return Path.Combine(StateDirectory(UserSid, root), "mise-a-jour.log");
    }

    internal static AutoPhpSettings ReadRulesFor(string root)
    {
        if (!File.Exists(Settings)) return null;
        var settings = AutoPhpSettings.Read(Settings);
        return String.Equals(Path.GetFullPath(settings.Root).TrimEnd('\\'), Path.GetFullPath(root).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase) ? settings : null;
    }

    internal static void Configure(AutoPhpSettings settings, string executable)
    {
        settings.Validate();
        string name = "WampAssistant-MisesAJourPHP-PC-" + UserSid;
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder("\\");
        if (settings.Rules.Count == 0)
        {
            if (File.Exists(Settings)) File.Delete(Settings);
            try { folder.DeleteTask(name, 0); }
            catch (Exception error) { if (error.HResult != unchecked((int)0x80070002)) throw; }
            return;
        }
        ValidateInstallation(settings.Root);
        if (AutomaticPhp.ReadRulesFor(settings.Root).Count > 0)
            throw new InvalidOperationException("Le mode sans session est déjà actif pour ce dossier. Désactive ses règles avant d’activer le mode PC.");
        AutomaticPhp.CheckOdbc(settings);
        WatchTask.StageExecutable(executable, Worker);
        using (var identity = WindowsIdentity.GetCurrent())
        {
            string user = identity.Name;
            object task = CreateTask(scheduler, Worker, settings.Hour, user);
            folder.RegisterTaskDefinition(name, task, 6, user, null, InteractiveToken, null);
        }
        settings.Save(Settings);
    }

    internal static void Sync()
    {
        if (File.Exists(Settings) && File.Exists(Worker)) WatchTask.StageExecutable(Application.ExecutablePath, Worker);
    }

    internal static WampInstallation ValidateInstallation(string path)
    {
        var root = new DirectoryInfo(Path.GetFullPath(path));
        if (new DriveInfo(root.Root.FullName).DriveType != DriveType.Fixed)
            throw new InvalidOperationException("Sélectionne un dossier WampServer sur un disque local fixe.");
        var wamp = WampInstallation.Read(root.FullName);
        if (wamp == null) throw new InvalidOperationException("Installation WampServer introuvable : " + root.FullName);
        return wamp;
    }

    internal static object CreateTask(object schedulerObject, string worker, int hour, string user)
    {
        dynamic scheduler = schedulerObject;
        dynamic task = scheduler.NewTask(0);
        task.RegistrationInfo.Description = "Vérifie les mises à jour PHP pendant la session Windows.";
        task.Principal.UserId = user;
        task.Principal.LogonType = InteractiveToken;
        task.Principal.RunLevel = Limited;
        task.Settings.StartWhenAvailable = true;
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.MultipleInstances = 2; // TASK_INSTANCES_IGNORE_NEW
        task.Settings.ExecutionTimeLimit = "PT1H";
        dynamic daily = task.Triggers.Create(2); // TASK_TRIGGER_DAILY
        daily.StartBoundary = DateTime.Today.AddHours(hour).ToString("yyyy-MM-dd'T'HH:mm:ss");
        daily.DaysInterval = (short)1;
        dynamic logon = task.Triggers.Create(9); // TASK_TRIGGER_LOGON
        logon.UserId = user;
        logon.Delay = "PT1M";
        dynamic action = task.Actions.Create(0);
        action.Path = worker;
        action.Arguments = "--auto-pc-check";
        action.WorkingDirectory = Path.GetDirectoryName(worker);
        return task;
    }

    internal static int Check()
    {
        if (!File.Exists(Settings)) return 0;
        try
        {
            byte[] profile = File.ReadAllBytes(Settings);
            AutoPhpSettings settings;
            using (var input = new MemoryStream(profile)) settings = AutoPhpSettings.Read(input);
            if (settings.Rules.Count == 0 || AutomaticPhp.ReadRulesFor(settings.Root).Count > 0) return 0;
            string directory = StateDirectory(UserSid, settings.Root);
            if (Directory.Exists(directory))
            {
                TrustedPaths.VerifyAncestors(directory);
                TrustedPaths.Verify(directory, true);
            }
            string boot = ReadRestartMarker(directory);
            if (boot != null && boot == VcPrerequisites.BootId())
            {
                AskRestart("Une mise à jour PHP a besoin d’un redémarrage pour continuer.");
                return 3010;
            }
            var wamp = ValidateInstallation(settings.Root);
            var installed = wamp.Installed("PHP").ToList();
            var packages = WampCatalog.Parse(WampCatalog.ReadPage(WampCatalog.Home));
            if (!settings.Rules.Any(rule => AutomaticPhp.SelectTarget(installed, packages, rule,
                AutomaticPhp.PendingVersion(directory, rule)) != null))
            {
                RecordCheck("Aucun correctif à installer.");
                return 0;
            }
            using (var worker = Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                "--auto-pc-apply " + Convert.ToBase64String(profile) + " " + UserSid) { UseShellExecute = true, Verb = "runas" }))
            {
                worker.WaitForExit();
                RecordCheck(worker.ExitCode == 0 ? "Recherche et traitement terminés." : "Consulte le journal des mises à jour.");
                return worker.ExitCode;
            }
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            if (error.NativeErrorCode != 1223) throw;
            RecordCheck("Demande de droits administrateur annulée. Le correctif reste disponible.");
            return 1;
        }
    }

    internal static void RecordCheck(string text)
    {
        AutomaticPhp.WriteAtomically(LastCheck, Encoding.UTF8.GetBytes(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  " + text));
    }

    private static string ReadRestartMarker(string directory)
    {
        string marker = VcPrerequisites.Marker(directory);
        if (!File.Exists(marker)) return null;
        TrustedPaths.Verify(marker);
        return File.ReadAllText(marker).Trim();
    }

    internal static int Apply(string profile, string sid)
    {
        using (var identity = WindowsIdentity.GetCurrent())
            if (identity.IsSystem || !AutomaticPhp.IsAdministrator() || !Environment.UserInteractive || Process.GetCurrentProcess().SessionId == 0)
                return 1;
        AutoPhpSettings settings;
        using (var input = new MemoryStream(Convert.FromBase64String(profile)))
            settings = AutoPhpSettings.Read(input);
        if (settings.Rules.Count == 0 || AutomaticPhp.ReadRulesFor(settings.Root).Count > 0) return 0;
        ValidateInstallation(settings.Root);
        string directory = StateDirectory(sid, settings.Root);
        TrustedPaths.VerifyAncestors(AutomaticPhp.Home);
        AutomaticPhp.CreateHome();
        TrustedPaths.Verify(AutomaticPhp.Home, true);
        // The PC task is limited. Only this interactive worker, launched after UAC,
        // may write the protected journal, pending versions and installer files.
        string accountDirectory = Path.GetDirectoryName(directory);
        foreach (string path in new[] { Path.GetDirectoryName(accountDirectory), accountDirectory, directory })
        {
            Directory.CreateDirectory(path);
            TrustedPaths.Verify(path, true);
        }
        try
        {
            using (AutomaticPhp.OpenLock())
            {
                VcPrerequisites.CheckRestart(directory);
                int result = AutomaticPhp.ApplyRules(settings, directory, false);
                if (result != 0)
                    UpdateDialog.Notice(null, "Mise à jour PHP interrompue", "Consulte le journal des règles automatiques pour voir le détail.");
                return result;
            }
        }
        catch (RestartRequiredException restart)
        {
            AutomaticPhp.Log(restart.Message, directory);
            AskRestart(restart.Message);
            return 3010;
        }
    }

    internal static void AskRestart(string detail)
    {
        if (UpdateDialog.Confirm(null, "Redémarrage nécessaire",
            detail + "\n\nLa mise à jour reprendra à ta prochaine ouverture de session après le redémarrage. " +
            RestartWindows.Question, "Redémarrer maintenant", "Plus tard")) RestartWindows.Restart();
    }
}
