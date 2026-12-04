using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

internal enum PhpActivation { Keep, CurrentBranch, Always }

internal sealed class PhpRule
{
    internal Version Branch;
    internal bool Certificate, SqlServer;
    internal PhpActivation Activation;
    internal string[] Addons = new string[0];

    internal bool Matches(Version php) { return Branch.Major == php.Major && Branch.Minor == php.Minor; }

    internal bool ShouldActivate(Version active, Version target)
    {
        return active != target && (Activation == PhpActivation.Always ||
            (Activation == PhpActivation.CurrentBranch && Matches(active) && active < target));
    }
}

internal sealed class AutoPhpSettings
{
    internal string Root;
    internal int Hour = 3;
    internal List<PhpRule> Rules = new List<PhpRule>();

    internal static AutoPhpSettings Read(string path)
    {
        using (var file = File.OpenRead(path)) return Read(file);
    }

    internal static AutoPhpSettings Read(Stream input)
    {
        var xml = XDocument.Load(input).Root;
        var settings = new AutoPhpSettings { Root = (string)xml.Attribute("root"), Hour = (int)xml.Attribute("hour") };
        foreach (var row in xml.Elements("php"))
        {
            PhpActivation activation;
            if (!Enum.TryParse((string)row.Attribute("activation"), out activation) || !Enum.IsDefined(typeof(PhpActivation), activation))
                throw new InvalidDataException("Mode d’activation PHP inconnu.");
            settings.Rules.Add(new PhpRule { Branch = Version.Parse((string)row.Attribute("branch")),
                Certificate = (bool)row.Attribute("certificate"), SqlServer = (bool)row.Attribute("sql"), Activation = activation,
                Addons = row.Elements("addon").Select(item => (string)item.Attribute("id")).Distinct().ToArray() });
        }
        settings.Validate();
        return settings;
    }

    internal void Validate()
    {
        if (Hour < 0 || Hour > 23 || String.IsNullOrWhiteSpace(Root) || !Path.IsPathRooted(Root) ||
            Rules.Any(rule => rule.Branch.Build != -1) ||
            Rules.GroupBy(rule => rule.Branch).Any(group => group.Count() > 1) ||
            Rules.Count(rule => rule.Activation == PhpActivation.Always) > 1)
            throw new InvalidDataException("Sélectionne une seule branche prioritaire et un horaire valide.");
        foreach (var rule in Rules)
            if (rule.Addons.Except(PhpAddons.Catalog.Where(item => PhpAddons.CanSelect(item, rule.Branch)).Select(item => item.Id)).Any())
                throw new InvalidDataException("Un complément est inconnu ou indisponible pour PHP " + rule.Branch + ".");
    }

    internal void Save(string path)
    {
        var xml = new XElement("automaticPhp", new XAttribute("root", Root), new XAttribute("hour", Hour),
            Rules.Select(rule => new XElement("php", new XAttribute("branch", rule.Branch),
                new XAttribute("certificate", rule.Certificate), new XAttribute("sql", rule.SqlServer),
                new XAttribute("activation", rule.Activation),
                rule.Addons.Select(addon => new XElement("addon", new XAttribute("id", addon))))));
        AutomaticPhp.WriteAtomically(path, Encoding.UTF8.GetBytes(xml.ToString()));
    }
}

internal static class AutomaticPhp
{
    internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WampAssistant-Auto");
    internal static readonly string Settings = Path.Combine(Home, "php-rules.xml");
    internal static readonly string Journal = Path.Combine(Home, "mise-a-jour.log");
    private const string TaskName = "WampAssistant-MisesAJourPHP";
    private const string BootTaskName = "WampAssistant-ReprisePHP";
    private const string SystemAccount = "S-1-5-18";
    private const int ServiceAccountLogon = 5;

    internal static bool IsAdministrator()
    {
        using (var identity = WindowsIdentity.GetCurrent())
            return identity.IsSystem || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static List<PhpRule> ReadRulesFor(string wampRoot)
    {
        if (!File.Exists(Settings)) return new List<PhpRule>();
        TrustedPaths.Verify(Home, true);
        TrustedPaths.Verify(Settings);
        var settings = AutoPhpSettings.Read(Settings);
        return String.Equals(settings.Root, wampRoot, StringComparison.OrdinalIgnoreCase) ? settings.Rules : new List<PhpRule>();
    }

    internal static void CheckWamp(string root, WampInstallation wamp)
    {
        TrustedPaths.VerifyAncestors(root);
        TrustedPaths.Verify(root, true);
        foreach (string name in new[] { "wampmanager.conf", "wampmanager.exe" })
            TrustedPaths.Verify(Path.Combine(root, name));
        foreach (string directory in new[] { "scripts", "bin", Path.Combine("bin", "apache") })
            TrustedPaths.Verify(Path.Combine(root, directory), true);
        string php = Path.Combine(root, "bin", "php");
        TrustedPaths.VerifyTree(php);
        TrustedPaths.VerifyTree(Path.Combine(root, "scripts"));
        TrustedPaths.VerifyTree(Path.Combine(root, "bin", "apache"), php);
    }

    internal static void Configure(AutoPhpSettings settings, string executable)
    {
        if (!IsAdministrator()) throw new UnauthorizedAccessException("Ouvre la configuration avec un compte administrateur.");
        settings.Validate();
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder("\\");
        TrustedPaths.VerifyAncestors(Home);
        if (settings.Rules.Count == 0)
        {
            if (Directory.Exists(Home))
            {
                TrustedPaths.Verify(Home, true);
                if (File.Exists(Settings))
                {
                    TrustedPaths.Verify(Settings);
                    File.Delete(Settings);
                }
            }
            foreach (string name in new[] { TaskName, BootTaskName })
            {
                try { folder.DeleteTask(name, 0); }
                catch (Exception error) { if (error.HResult != unchecked((int)0x80070002)) throw; }
            }
            return;
        }

        TrustedPaths.VerifyAncestors(settings.Root);
        TrustedPaths.Verify(settings.Root, true);
        TrustedPaths.Verify(Path.Combine(settings.Root, "wampmanager.conf"));
        var wamp = WampInstallation.Read(settings.Root);
        if (wamp == null) throw new InvalidOperationException("Installation WampServer x64 introuvable.");
        CheckWamp(settings.Root, wamp);
        CheckOdbc(settings);
        CreateHome();
        TrustedPaths.Verify(Home, true);
        using (var updateLock = OpenLock())
        {
            string worker = Path.Combine(Home, "WampAssistant.exe");
            if (File.Exists(worker)) TrustedPaths.Verify(worker);
            byte[] program = File.ReadAllBytes(executable);
            if (!File.Exists(worker) || !File.ReadAllBytes(worker).SequenceEqual(program))
                WriteAtomically(worker, program);
            if (File.Exists(Settings)) TrustedPaths.Verify(Settings);
            object task = CreateTask(scheduler, worker, settings.Hour, false);
            folder.RegisterTaskDefinition(TaskName, task, 6, SystemAccount, null, ServiceAccountLogon, null);
            object bootTask = CreateTask(scheduler, worker, settings.Hour, true);
            folder.RegisterTaskDefinition(BootTaskName, bootTask, 6, SystemAccount, null, ServiceAccountLogon, null);
            settings.Save(Settings);
        }
    }

    internal static object CreateTask(object schedulerObject, string worker, int hour, bool resumeAtBoot)
    {
        dynamic scheduler = schedulerObject;
        dynamic task = scheduler.NewTask(0);
        task.RegistrationInfo.Description = resumeAtBoot ? "Reprend la mise à jour PHP en attente après un redémarrage." :
            "Installe les nouveaux add-ons PHP selon les règles de WampAssistant.";
        task.Principal.UserId = SystemAccount;
        task.Principal.LogonType = ServiceAccountLogon;
        task.Settings.StartWhenAvailable = true;
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.ExecutionTimeLimit = "PT1H";
        task.Settings.MultipleInstances = 2; // TASK_INSTANCES_IGNORE_NEW
        if (resumeAtBoot)
        {
            dynamic trigger = task.Triggers.Create(8); // TASK_TRIGGER_BOOT
            trigger.Delay = "PT1M";
        }
        else
        {
            dynamic trigger = task.Triggers.Create(2); // TASK_TRIGGER_DAILY
            trigger.StartBoundary = DateTime.Today.AddHours(hour).ToString("yyyy-MM-dd'T'HH:mm:ss");
            trigger.DaysInterval = (short)1;
        }
        dynamic action = task.Actions.Create(0); // TASK_ACTION_EXEC
        action.Path = worker;
        action.Arguments = resumeAtBoot ? "--resume-auto-php" : "--auto-php";
        action.WorkingDirectory = Path.GetDirectoryName(worker);
        return task;
    }

    internal static void CheckOdbc(AutoPhpSettings settings)
    {
        if (!settings.Rules.Any(rule => rule.SqlServer)) return;
        if (settings.Rules.Any(rule => rule.SqlServer && SqlPackage.ForPhp(rule.Branch) == null))
            throw new InvalidOperationException("Une branche sélectionnée ne dispose pas de pilotes SQL Server compatibles.");
        if (SqlInstallation.FindOdbc() == null)
            throw new InvalidOperationException("Utilise d’abord le bouton SQL Server pour accepter la licence et installer ODBC. La tâche réutilisera ensuite ce pilote.");
    }

    internal static void CreateHome()
    {
        if (Directory.Exists(Home)) return;
        var admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var acl = new DirectorySecurity();
        var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        acl.SetAccessRuleProtection(true, false);
        acl.SetOwner(admin);
        acl.AddAccessRule(new FileSystemAccessRule(admin, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, inheritance, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(Home, acl);
    }

    internal static bool IsRestartPending()
    {
        string marker = VcPrerequisites.Marker(Home);
        if (!File.Exists(Settings) || !File.Exists(marker)) return false;
        TrustedPaths.VerifyAncestors(Home);
        TrustedPaths.Verify(Home, true);
        TrustedPaths.Verify(marker);
        return File.ReadAllText(marker).Trim() == VcPrerequisites.BootId();
    }

    internal static int Run(bool resumeOnly)
    {
        if (!IsAdministrator()) return 1;
        if (!File.Exists(Settings)) return 0;
        try
        {
            TrustedPaths.VerifyAncestors(Home);
            TrustedPaths.Verify(Home, true);
            TrustedPaths.Verify(Settings);
            using (var updateLock = OpenLock())
            {
                if (resumeOnly && !File.Exists(VcPrerequisites.Marker(Home))) return 0;
                VcPrerequisites.CheckRestart(Home);
                var settings = AutoPhpSettings.Read(Settings);
                TrustedPaths.VerifyAncestors(settings.Root);
                TrustedPaths.Verify(settings.Root, true);
                TrustedPaths.Verify(Path.Combine(settings.Root, "wampmanager.conf"));
                var wamp = WampInstallation.Read(settings.Root);
                if (wamp == null) throw new InvalidOperationException("Installation WampServer introuvable.");
                CheckWamp(settings.Root, wamp);
                return ApplyRules(settings, Home, true);
            }
        }
        catch (RestartRequiredException restart)
        {
            Log(restart.Message + " En attente de la confirmation d’un administrateur.");
            try
            {
                if (RestartWindows.AskConnectedAdministrator(restart.Message) && IsRestartPending())
                {
                    Log("Redémarrage autorisé par un administrateur.");
                    RestartWindows.Restart();
                }
            }
            catch (Exception error) { Log(error.Message); }
            return 3010;
        }
        catch (Exception error)
        {
            try { Log(error.Message); }
            catch (Exception logError)
            {
                if (!(logError is IOException) && !(logError is UnauthorizedAccessException)) throw;
            }
            return 1;
        }
    }

    internal static int ApplyRules(AutoPhpSettings settings, string stateDirectory, bool unattended)
    {
        string html = WampCatalog.ReadPage(WampCatalog.Home);
        var packages = WampCatalog.Parse(html);
        var prerequisites = new VcPrerequisites(html);
        bool successful = true;
        foreach (var rule in settings.Rules.OrderBy(rule => rule.Activation == PhpActivation.Always))
        {
            try { ApplyRule(settings.Root, rule, packages, prerequisites, stateDirectory, unattended); }
            catch (RestartRequiredException) { throw; }
            catch (Exception error)
            {
                successful = false;
                Log("PHP " + rule.Branch + " : " + error.Message, stateDirectory);
            }
        }
        return successful ? 0 : 1;
    }

    internal static Version SelectTarget(IEnumerable<Version> installed, IEnumerable<WampPackage> packages, PhpRule rule, Version pending)
    {
        var local = installed.Where(rule.Matches).OrderByDescending(v => v).FirstOrDefault();
        var newest = packages.Where(p => p.Component == "PHP" && rule.Matches(p.Version))
            .Select(p => p.Version).OrderByDescending(v => v).FirstOrDefault();
        if (newest != null && (local == null || newest > local)) return newest;
        return pending != null && rule.Matches(pending) && pending == local ? pending : null;
    }

    internal static Version PendingVersion(string stateDirectory, PhpRule rule)
    {
        string marker = Path.Combine(stateDirectory, "pending-" + rule.Branch + ".txt");
        if (File.Exists(marker))
        {
            TrustedPaths.Verify(marker);
            Version pending;
            Version.TryParse(File.ReadAllText(marker).Trim(), out pending);
            return pending;
        }
        return null;
    }

    private static void ApplyRule(string root, PhpRule rule, List<WampPackage> packages, VcPrerequisites prerequisites,
        string stateDirectory, bool unattended)
    {
        var wamp = WampInstallation.Read(root);
        if (wamp == null) throw new InvalidOperationException("Installation WampServer introuvable.");
        string marker = Path.Combine(stateDirectory, "pending-" + rule.Branch + ".txt");
        var installed = wamp.Installed("PHP").ToList();
        var target = SelectTarget(installed, packages, rule, PendingVersion(stateDirectory, rule));
        if (target == null)
        {
            Log("PHP " + rule.Branch + " : aucun correctif à appliquer.", stateDirectory);
            return;
        }
        var sql = rule.SqlServer ? SqlPackage.ForPhp(target) : null;
        if (rule.SqlServer && (sql == null || SqlInstallation.FindOdbc() == null))
            throw new InvalidOperationException("Les pilotes SQL Server compatibles ou le pilote ODBC sont indisponibles.");
        bool activate = rule.ShouldActivate(wamp.Php, target);
        if (activate) ApachePhpSwitch.Preflight(wamp);
        WriteAtomically(marker, Encoding.UTF8.GetBytes(target.ToString()));
        if (!installed.Contains(target))
        {
            var package = packages.First(p => p.Component == "PHP" && p.Version == target);
            int result = WampCatalog.Install(package, wamp, prerequisites, stateDirectory,
                message => Log(message, stateDirectory));
            if (result != 0) throw new InvalidOperationException("L’installateur officiel PHP s’est terminé avec le code " + result + ".");
        }
        string phpDirectory = Path.Combine(root, "bin", "php", "php" + target);
        if (unattended) TrustedPaths.VerifyTree(phpDirectory);
        WampOptions.VerifySqlTarget(wamp, target);
        if (rule.Certificate) WampOptions.ConfigureCertificate(wamp, target);
        if (sql != null) SqlInstallation.Apply(wamp, target, sql, null, stateDirectory);
        PhpAddons.Apply(wamp, target, rule.Addons);
        ApachePhpSwitch.VerifyPhp(wamp, target, rule.SqlServer);
        if (activate) ApachePhpSwitch.Activate(wamp, target);
        File.Delete(marker);
        Log("PHP " + target + (activate ? " installé et activé." : " installé et vérifié."), stateDirectory);
    }

    internal static FileStream OpenLock()
    {
        string path = Path.Combine(Home, "automation.lock");
        if (File.Exists(path)) TrustedPaths.Verify(path);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static void Log(string message)
    {
        Log(message, Home);
    }

    internal static void Log(string message, string directory)
    {
        TrustedPaths.VerifyAncestors(directory);
        TrustedPaths.Verify(directory, true);
        string journal = Path.Combine(directory, "mise-a-jour.log");
        if (File.Exists(journal)) TrustedPaths.Verify(journal);
        File.AppendAllText(journal, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  " + message + Environment.NewLine);
    }

    internal static void WriteAtomically(string path, byte[] data)
    {
        string next = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(next, data);
            if (File.Exists(path)) File.Replace(next, path, null);
            else File.Move(next, path);
        }
        finally { if (File.Exists(next)) File.Delete(next); }
    }
}

internal static class TrustedPaths
{
    private static readonly string[] Privileged = {
        "S-1-5-18", "S-1-5-32-544", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"
    };
    private const FileSystemRights Change = FileSystemRights.WriteData | FileSystemRights.AppendData |
        FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
    private const FileSystemRights Replace = FileSystemRights.DeleteSubdirectoriesAndFiles |
        FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    internal static void VerifyAncestors(string path)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (new DriveInfo(directory.Root.FullName).DriveType != DriveType.Fixed)
            throw new IOException("Les mises à jour automatiques requièrent un disque local fixe.");
        for (var parent = directory.Parent; parent != null; parent = parent.Parent)
            VerifyAccess(parent.FullName, true, Replace, false);
    }

    internal static void Verify(string path, bool directory = false)
    {
        VerifyAccess(path, directory, Change, true);
    }

    private static void VerifyAccess(string path, bool directory, FileSystemRights prohibited, bool owner)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Lien non autorisé pour une mise à jour système : " + path);
        FileSystemSecurity security = directory ? (FileSystemSecurity)Directory.GetAccessControl(path) : File.GetAccessControl(path);
        if ((owner && !Privileged.Contains(security.GetOwner(typeof(SecurityIdentifier)).Value)) ||
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(rule =>
                rule.AccessControlType == AccessControlType.Allow && (rule.PropagationFlags & PropagationFlags.InheritOnly) == 0 &&
                (rule.FileSystemRights & prohibited) != 0 && !Privileged.Contains(rule.IdentityReference.Value)))
            throw new UnauthorizedAccessException("Le mode sans session exige des fichiers protégés par les administrateurs et SYSTEM. Utilise le mode PC pour " + path);
    }

    internal static void VerifyTree(string root, string allowedLinks = null)
    {
        Verify(root, true);
        foreach (string file in Directory.EnumerateFiles(root))
        {
            if (allowedLinks != null && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            {
                string prefix = Path.GetFullPath(allowedLinks).TrimEnd('\\') + "\\";
                if (!ResolveFile(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Lien Apache hors du dossier PHP approuvé : " + file);
            }
            else Verify(file);
        }
        foreach (string directory in Directory.EnumerateDirectories(root)) VerifyTree(directory, allowedLinks);
    }

    internal static string ResolveFile(string file)
    {
        using (var input = File.OpenRead(file))
        {
            var target = new StringBuilder(32768);
            uint length = GetFinalPathNameByHandle(input.SafeFileHandle, target, (uint)target.Capacity, 0);
            if (length < 4 || length >= (uint)target.Capacity || !target.ToString().StartsWith(@"\\?\", StringComparison.Ordinal))
                throw new IOException("Impossible de vérifier la cible du fichier : " + file);
            return target.ToString().Substring(4);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        StringBuilder path, uint size, uint flags);
}
