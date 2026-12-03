using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class VcRuntime
{
    internal int Family;
    internal string Architecture;
    internal Version Version;
    internal CatalogDownload Download;

    public override string ToString()
    {
        return "Visual C++ " + (Family == 14 ? "v14" : (Family == 10 ? "2010" : Family == 11 ? "2012" : "2013")) +
            " " + Architecture + " (" + Version + ")";
    }
}

internal sealed class RestartRequiredException : IOException
{
    internal readonly string Boot;
    internal readonly bool PackageCompleted;

    internal RestartRequiredException(string message, string boot, bool packageCompleted = false) : base(message)
    {
        Boot = boot;
        PackageCompleted = packageCompleted;
    }
}

internal sealed class VcPrerequisites
{
    private static readonly string[] Architectures = { "x86", "x64" };
    private static readonly RegistryView[] RegistryViews = { RegistryView.Registry64, RegistryView.Registry32 };
    private static readonly Dictionary<int, Version> LegacyMinimum = new Dictionary<int, Version> {
        { 10, new Version(10, 0, 40219, 0) }, { 11, new Version(11, 0, 61030, 0) }, { 12, new Version(12, 0, 40664, 0) }
    };
    private const string RestartFile = "vc-restart-pending.txt";
    private readonly List<VcRuntime> available;

    internal VcPrerequisites(string html)
    {
        available = new List<VcRuntime>();
        foreach (var download in WampCatalog.Downloads(html))
        {
            var path = Regex.Match(download.Url.AbsolutePath,
                @"^/files/vcpackages/vcredist_(2010_sp1|2012_upd4|2013_upd5|v14)_(x86|x64)\.exe$", RegexOptions.IgnoreCase);
            if (!path.Success) continue;
            string kind = path.Groups[1].Value.ToLowerInvariant();
            int family = kind == "2010_sp1" ? 10 : kind == "2012_upd4" ? 11 : kind == "2013_upd5" ? 12 : 14;
            Version version;
            if (family == 14)
            {
                var match = Regex.Match(download.Title, @"\b14(?:\.\d+){2,3}\b");
                if (!Version.TryParse(match.Value, out version)) continue;
                version = Normalize(version);
            }
            else version = LegacyMinimum[family];
            available.Add(new VcRuntime { Family = family, Architecture = path.Groups[2].Value.ToLowerInvariant(),
                Version = version, Download = download });
        }
    }

    internal List<VcRuntime> Plan(WampPackage package, WampInstallation wamp, Func<int, string, Version> installed)
    {
        if (package.MinimumWampmanager != null && (wamp == null || wamp.Manager < package.MinimumWampmanager))
            throw new InvalidOperationException(package + " exige Wampmanager " + package.MinimumWampmanager + " ou plus récent.");

        var missing = new List<VcRuntime>();
        int[] families = package.Component == "Installation complète" ? new[] { 10, 11, 12, 14 } : new[] { 14 };
        foreach (int family in families)
        foreach (string architecture in Architectures)
        {
            var runtime = available.Where(item => item.Family == family && item.Architecture == architecture)
                .OrderByDescending(item => item.Version).FirstOrDefault();
            Version minimum = family != 14 ? LegacyMinimum[family] : package.MinimumVc14 != null ?
                Normalize(package.MinimumVc14) : runtime == null ? null : runtime.Version;
            if (minimum == null)
                throw new InvalidDataException("Le catalogue officiel ne publie pas de version Visual C++ v14 " + architecture + " vérifiable.");
            var present = installed(family, architecture);
            if (present != null && Normalize(present) >= minimum) continue;
            if (runtime == null || runtime.Version < minimum)
                throw new InvalidDataException("Le catalogue officiel ne fournit pas de runtime Visual C++ compatible pour " + architecture + " (" + minimum + " minimum).");
            missing.Add(new VcRuntime { Family = family, Architecture = architecture, Version = minimum, Download = runtime.Download });
        }
        return missing;
    }

    internal void Ensure(WampPackage package, WampInstallation wamp, string automaticDirectory, Action<string> log)
    {
        CheckRestart(automaticDirectory);
        var plan = Plan(package, wamp, InstalledVersion);
        if (plan.Count == 0) return;
        string boot = BootId();
        foreach (var runtime in plan)
        {
            var version = InstalledVersion(runtime.Family, runtime.Architecture);
            if (version != null && version >= runtime.Version) continue;
            if (log != null) log("Installation du prérequis " + runtime + ".");
            int code = RunInstaller(runtime, automaticDirectory);
            if (NeedsRestart(code)) DeferUntilRestart(runtime.ToString(), automaticDirectory, boot);
            if (code != 0 && code != 1638 && code != unchecked((int)0x80070666))
                throw new InvalidOperationException(runtime + " : le programme d’installation a renvoyé " + code + ".");
            version = InstalledVersion(runtime.Family, runtime.Architecture);
            if (version == null || version < runtime.Version)
                throw new InvalidOperationException(runtime + " : la version requise reste introuvable après l’installation (code " + code + ").");
            if (log != null) log(runtime + " vérifié dans le registre Windows.");
        }
    }

    internal static Version InstalledVersion(int family, string architecture)
    {
        Version newest = null;
        foreach (var view in RegistryViews)
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
        {
            if (family == 14)
            {
                using (var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\" + architecture))
                {
                    if (key == null || !Object.Equals(key.GetValue("Installed"), 1)) continue;
                    var version = ParseVersion(key.GetValue("Version") as string);
                    if (version != null && (newest == null || version > newest)) newest = version;
                }
                continue;
            }
            string year = family == 10 ? "2010" : family == 11 ? "2012" : "2013";
            using (var uninstall = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall == null) continue;
                foreach (string name in uninstall.GetSubKeyNames())
                using (var entry = uninstall.OpenSubKey(name))
                {
                    if (entry == null) continue;
                    string title = entry.GetValue("DisplayName") as string ?? "";
                    if (!title.StartsWith("Microsoft Visual C++ " + year + " ", StringComparison.OrdinalIgnoreCase) ||
                        !Regex.IsMatch(title, @"\b" + architecture + @"\b", RegexOptions.IgnoreCase) ||
                        title.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var version = ParseVersion(entry.GetValue("DisplayVersion") as string);
                    if (version != null && (newest == null || version > newest)) newest = version;
                }
            }
        }
        return newest;
    }

    private static Version ParseVersion(string text)
    {
        Version version;
        return text != null && Version.TryParse(text.Trim().TrimStart('v', 'V'), out version) ? Normalize(version) : null;
    }

    private static Version Normalize(Version version)
    {
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }

    private static int RunInstaller(VcRuntime runtime, string automaticDirectory)
    {
        bool automatic = automaticDirectory != null;
        string directory = Path.Combine(automaticDirectory ?? Path.GetTempPath(), "WampAssistant-VC-" + Guid.NewGuid().ToString("N"));
        string executable = Path.Combine(directory, Path.GetFileName(runtime.Download.Url.AbsolutePath));
        Directory.CreateDirectory(directory);
        try
        {
            using (var file = new FileStream(executable, FileMode.CreateNew, FileAccess.Write))
                WampCatalog.Download(runtime.Download.Url, file);
            using (var verified = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                WampCatalog.Verify(verified, runtime.Download.Hash);
                // These redistributables have different command-line interfaces.
                string args = runtime.Family == 10 ? "/q /norestart" :
                    (automatic ? "/install /quiet /norestart" : "/install /passive /norestart");
                if (automatic && runtime.Family != 10)
                {
                    string log = Path.Combine(automaticDirectory, "vc" + runtime.Family + "-" + runtime.Architecture + ".log");
                    if (File.Exists(log)) TrustedPaths.Verify(log);
                    args += " /log \"" + log + "\"";
                }
                var start = new ProcessStartInfo(executable, args) {
                    UseShellExecute = !automatic, CreateNoWindow = automatic, WorkingDirectory = directory,
                    Verb = automatic ? "" : "runas"
                };
                using (var process = Process.Start(start))
                {
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
        }
        finally
        {
            if (File.Exists(executable)) File.Delete(executable);
            Directory.Delete(directory);
        }
    }

    internal static bool NeedsRestart(int code) { return code == 3010 || code == 1641; }

    internal static void CheckRestart(string automaticDirectory)
    {
        if (automaticDirectory == null)
            CheckRestartFile(Path.Combine(AutomaticPhp.Home, RestartFile), true, false);
        CheckRestartFile(Marker(automaticDirectory), automaticDirectory != null, true);
    }

    private static void CheckRestartFile(string marker, bool protect, bool removeAfterRestart)
    {
        if (!File.Exists(marker)) return;
        if (protect) TrustedPaths.Verify(marker);
        string boot = File.ReadAllText(marker).Trim();
        if (boot == BootId())
            throw new RestartRequiredException("Un installateur demande un redémarrage de Windows.", boot);
        if (removeAfterRestart) File.Delete(marker);
    }

    internal static void DeferUntilRestart(string component, string automaticDirectory, string boot = null, bool packageCompleted = false)
    {
        string marker = Marker(automaticDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(marker));
        if (automaticDirectory != null && File.Exists(marker)) TrustedPaths.Verify(marker);
        boot = boot ?? BootId();
        AutomaticPhp.WriteAtomically(marker, Encoding.UTF8.GetBytes(boot));
        throw new RestartRequiredException(component + " demande un redémarrage de Windows.", boot, packageCompleted);
    }

    internal static string Marker(string automaticDirectory)
    {
        return Path.Combine(automaticDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WampAssistant"), RestartFile);
    }

    internal static string BootId()
    {
        using (var searcher = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
        using (var result = searcher.Get())
        foreach (ManagementObject system in result)
        using (system)
        {
            string boot = system["LastBootUpTime"] as string;
            if (!String.IsNullOrEmpty(boot)) return ManagementDateTimeConverter.ToDateTime(boot).ToUniversalTime().Ticks.ToString();
        }
        throw new InvalidOperationException("Impossible de vérifier la date du dernier démarrage de Windows.");
    }
}
