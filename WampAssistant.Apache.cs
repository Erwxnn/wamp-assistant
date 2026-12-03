using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;

internal static class ApachePhpSwitch
{
    private static string ApacheRoot(WampInstallation wamp)
    {
        return Path.Combine(wamp.Root, "bin", "apache", "apache" + wamp.Apache);
    }

    private static string PhpExe(WampInstallation wamp, Version version)
    {
        return Path.Combine(wamp.Root, "bin", "php", "php" + version, "php.exe");
    }

    private static string ManagerConfig(WampInstallation wamp) { return Path.Combine(wamp.Root, "wampmanager.conf"); }
    private static string HttpdConfig(WampInstallation wamp) { return Path.Combine(ApacheRoot(wamp), "conf", "httpd.conf"); }
    private static string HttpdExe(WampInstallation wamp) { return Path.Combine(ApacheRoot(wamp), "bin", "httpd.exe"); }
    private static string Quote(string value) { return "\"" + value + "\""; }

    private static string WampPhpExe(WampInstallation wamp)
    {
        var value = Regex.Match(File.ReadAllText(ManagerConfig(wamp)), @"(?im)^phpWampVersion\s*=\s*""([\d.]+)""");
        Version version;
        if (!Version.TryParse(value.Groups[1].Value, out version))
            throw new InvalidDataException("Version PHP interne de Wampmanager introuvable.");
        return PhpExe(wamp, version);
    }

    private static string ApacheService(WampInstallation wamp)
    {
        var value = Regex.Match(File.ReadAllText(ManagerConfig(wamp)), @"(?im)^apacheServiceInstallParams\s*=\s*""-n\s+([a-zA-Z0-9_-]+)\s");
        if (!value.Success) throw new InvalidDataException("Nom du service Apache WampServer introuvable.");
        string name = value.Groups[1].Value;
        using (var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
        {
            string command = service == null ? "" : ((string)service.GetValue("ImagePath") ?? "").Replace('/', '\\').Trim();
            string expected = HttpdExe(wamp);
            if (!command.StartsWith(Quote(expected) + " ", StringComparison.OrdinalIgnoreCase) &&
                !command.StartsWith(expected + " ", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(command.Trim('"'), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Le service Apache déclaré ne correspond pas à l’installation WampServer.");
        }
        return name;
    }

    internal static void Preflight(WampInstallation wamp)
    {
        if (!File.Exists(Path.Combine(wamp.Root, "scripts", "switchPhpVersion.php")) || !File.Exists(WampPhpExe(wamp)))
            throw new InvalidOperationException("Le script officiel de bascule PHP ou l’exécutable PHP de Wampmanager manque.");
        if (!Regex.IsMatch(File.ReadAllText(HttpdConfig(wamp)),
            @"(?im)^LoadModule[ \t]+(?:php_module|php7_module|php5_module)[ \t]+""[^""]+/bin/php/php[\d.]+/[^""]+\.dll"""))
            throw new InvalidOperationException("Le module PHP global Apache est introuvable. Les VirtualHosts FastCGI se règlent séparément.");
        using (var service = new ServiceController(ApacheService(wamp)))
        {
            if (service.Status != ServiceControllerStatus.Running && service.Status != ServiceControllerStatus.Stopped)
                throw new InvalidOperationException("Le service Apache est en transition. La bascule sera retentée au prochain passage.");
        }
        TestApache(wamp);
    }

    internal static void VerifyPhp(WampInstallation wamp, Version version, bool sql)
    {
        string executable = PhpExe(wamp, version);
        string code = sql ? "echo PHP_VERSION, (extension_loaded('sqlsrv') && extension_loaded('pdo_sqlsrv') ? '|sql' : '|missing');" : "echo PHP_VERSION;";
        string directory = Path.GetDirectoryName(executable);
        string result = Run(executable, "-c " + Quote(Path.Combine(directory, "php.ini")) + " -r " + Quote(code), directory);
        string reported = result.Split('|')[0];
        // Some WampServer security builds append a fourth catalog component to the upstream PHP version.
        if ((reported != version.ToString() && reported != version.ToString(3)) || (sql && !result.EndsWith("|sql", StringComparison.Ordinal)))
            throw new InvalidOperationException("Le contrôle PHP de la version " + version + " a renvoyé : " + result);
    }

    internal static void Activate(WampInstallation wamp, Version target)
    {
        Preflight(wamp);
        string manager = ManagerConfig(wamp);
        string httpd = HttpdConfig(wamp);
        byte[] previousManager = File.ReadAllBytes(manager);
        byte[] previousHttpd = File.ReadAllBytes(httpd);
        using (var service = new ServiceController(ApacheService(wamp)))
        {
            bool restart = service.Status == ServiceControllerStatus.Running;
            try
            {
                if (restart) Stop(service);
                Switch(wamp, target);
                TestApache(wamp);
                if (restart) Start(service);
            }
            catch (Exception error)
            {
                try
                {
                    service.Refresh();
                    if (service.Status == ServiceControllerStatus.StartPending)
                        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(45));
                    if (service.Status == ServiceControllerStatus.StopPending)
                        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(45));
                    service.Refresh();
                    if (service.Status == ServiceControllerStatus.Running) Stop(service);
                    AutomaticPhp.WriteAtomically(httpd, previousHttpd);
                    AutomaticPhp.WriteAtomically(manager, previousManager);
                    Switch(wamp, wamp.Php);
                    TestApache(wamp);
                    if (restart) Start(service);
                }
                catch (Exception rollback)
                {
                    throw new InvalidOperationException("Bascule PHP échouée et retour arrière incomplet : " + rollback.Message, error);
                }
                throw new InvalidOperationException("Bascule PHP annulée, version précédente restaurée : " + error.Message, error);
            }
        }
    }

    private static void Switch(WampInstallation wamp, Version target)
    {
        Run(WampPhpExe(wamp), "switchPhpVersion.php " + target, Path.Combine(wamp.Root, "scripts"));
        if (WampInstallation.Read(wamp.Root).Php != target ||
            !Regex.IsMatch(File.ReadAllText(HttpdConfig(wamp)), @"(?im)^LoadModule[ \t]+php(?:5|7)?_module[ \t]+""[^""]+/bin/php/php" +
                Regex.Escape(target.ToString()) + @"/"))
            throw new InvalidDataException("WampServer n’a pas appliqué la version PHP attendue.");
        string apacheIni = Path.Combine(ApacheRoot(wamp), "bin", "php.ini");
        string targetIni = Path.Combine(Path.GetDirectoryName(PhpExe(wamp, target)), "phpForApache.ini");
        if (!String.Equals(TrustedPaths.ResolveFile(apacheIni), targetIni, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Apache ne pointe pas vers le fichier INI de la nouvelle version PHP.");
    }

    private static void TestApache(WampInstallation wamp)
    {
        Run(HttpdExe(wamp), "-t -d " + Quote(ApacheRoot(wamp)) + " -f " + Quote(HttpdConfig(wamp)), ApacheRoot(wamp));
    }

    private static void Stop(ServiceController service)
    {
        service.Stop();
        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(45));
    }

    private static void Start(ServiceController service)
    {
        service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(45));
    }

    private static string Run(string executable, string arguments, string directory)
    {
        var start = new ProcessStartInfo(executable, arguments) {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        // Select the managed runtime's ini instead of inheriting a PHP override from the launching process.
        start.EnvironmentVariables.Remove("PHPRC");
        start.EnvironmentVariables["PHP_INI_SCAN_DIR"] = "";
        using (var process = Process.Start(start))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(45000))
            {
                process.Kill();
                throw new System.TimeoutException("Délai dépassé : " + Path.GetFileName(executable));
            }
            if (process.ExitCode != 0)
                throw new InvalidOperationException(Path.GetFileName(executable) + " : " + (errors.Result + output.Result).Trim());
            return output.Result.Trim();
        }
    }
}
