using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal static class WampOptions
{
    internal const string DriverDocs = "https://learn.microsoft.com/sql/connect/php/download-drivers-php-sql-server";
    internal static readonly Encoding IniEncoding = Encoding.GetEncoding(28591);

    internal static void ConfigureCertificate(WampInstallation wamp, Version version)
    {
        var url = new Uri("https://curl.se/ca/cacert.pem");
        string checksum = WampCatalog.ReadPage(new Uri(url + ".sha256"));
        var hash = Regex.Match(checksum, @"\A\s*([a-fA-F0-9]{64})(?:\s|$)");
        if (!hash.Success) throw new InvalidDataException("SHA-256 cURL introuvable.");
        byte[] certificate;
        using (var download = new MemoryStream())
        {
            WampCatalog.Download(url, download);
            download.Position = 0;
            WampCatalog.Verify(download, hash.Groups[1].Value);
            certificate = download.ToArray();
        }
        if (!Encoding.ASCII.GetString(certificate).Contains("-----BEGIN CERTIFICATE-----"))
            throw new InvalidDataException("Le fichier téléchargé ne contient aucun certificat PEM.");

        string target = Path.Combine(wamp.Root, "bin", "php", "cacert.pem");
        string iniPath = target.Replace('\\', '/');
        if (iniPath.Contains("\"") || IniEncoding.GetString(IniEncoding.GetBytes(iniPath)) != iniPath)
            throw new InvalidOperationException("Le chemin du certificat est incompatible avec l’encodage des fichiers INI.");
        var directives = new Dictionary<string, string> {
            { "curl.cainfo", "\"" + iniPath + "\"" },
            { "openssl.cafile", "\"" + iniPath + "\"" }
        };
        var changes = PrepareIni(wamp, version, directives, new string[0]);
        changes.Add(target, certificate);
        SaveChanges(wamp, changes);
    }

    internal static void VerifySqlTarget(WampInstallation wamp, Version version)
    {
        string phpRoot = PhpRoot(wamp, version);
        if (!File.Exists(Path.Combine(phpRoot, "php.exe")) || !File.Exists(Path.Combine(phpRoot, "php" + version.Major + "ts.dll")))
            throw new InvalidOperationException("PHP x64 Thread Safe est introuvable dans " + phpRoot + ".");
        foreach (string ini in new[] { "php.ini", "phpForApache.ini" })
        {
            string path = Path.Combine(phpRoot, ini);
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Fichier de configuration PHP absent ou lié : " + path);
        }
    }

    internal static void ConfigureSqlServer(WampInstallation wamp, Version version, string driverFolder)
    {
        string phpRoot = PhpRoot(wamp, version);
        string[] names = SqlPackage.DriverNames(version);
        string[] drivers = names.Select(name => Path.Combine(driverFolder, name)).ToArray();
        VerifySqlModules(Path.Combine(phpRoot, "php.exe"), drivers);
        var changes = PrepareIni(wamp, version, new Dictionary<string, string>(), names);
        for (int i = 0; i < names.Length; i++)
            changes.Add(Path.Combine(phpRoot, "ext", names[i]), File.ReadAllBytes(drivers[i]));
        SaveChanges(wamp, changes);
    }

    internal static void VerifySqlModules(string phpExe, string[] drivers)
    {
        var testInfo = new ProcessStartInfo(phpExe,
            "-n " + String.Join(" ", drivers.Select(path => "-d extension=\"" + path + "\"")) + " -m") {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var test = Process.Start(testInfo))
        {
            var output = test.StandardOutput.ReadToEndAsync();
            var errors = test.StandardError.ReadToEndAsync();
            if (!test.WaitForExit(15000))
            {
                test.Kill();
                throw new InvalidOperationException("Le test de chargement des pilotes PHP a expiré.");
            }
            string[] modules = output.Result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (test.ExitCode != 0 || !modules.Contains("sqlsrv") || !modules.Contains("pdo_sqlsrv"))
                throw new InvalidOperationException("PHP ne charge pas les deux pilotes choisis. " + errors.Result.Trim());
        }
    }

    internal static string PhpRoot(WampInstallation wamp, Version version)
    {
        return Path.Combine(wamp.Root, "bin", "php", "php" + version);
    }

    private static Dictionary<string, byte[]> PrepareIni(WampInstallation wamp, Version version,
        Dictionary<string, string> directives, string[] extensions)
    {
        var changes = new Dictionary<string, byte[]>();
        foreach (string name in new[] { "php.ini", "phpForApache.ini" })
        {
            string path = Path.Combine(PhpRoot(wamp, version), name);
            string ini = IniEncoding.GetString(File.ReadAllBytes(path));
            string newline = ini.Contains("\r\n") ? "\r\n" : "\n";
            foreach (var directive in directives)
            {
                var pattern = new Regex(@"(?im)^[ \t]*;?[ \t]*" + Regex.Escape(directive.Key) + @"[ \t]*=[^\r\n]*");
                string line = directive.Key + " = " + directive.Value;
                if (pattern.IsMatch(ini))
                {
                    bool first = true;
                    ini = pattern.Replace(ini, match => {
                        if (!first) return "; " + match.Value.TrimStart(' ', '\t', ';');
                        first = false;
                        return line;
                    });
                }
                else ini = line + newline + ini;
            }
            if (extensions.Length > 0)
            {
                ini = Regex.Replace(ini, @"(?im)^[ \t]*extension[ \t]*=[ \t]*""?(?:php_)?(?:pdo_)?sqlsrv(?:_[\w]+)?(?:\.dll)?""?[ \t]*(?:;[^\r\n]*)?(?:\r?\n|$)", "");
                ini = String.Join(newline, extensions.Select(extension => "extension=" + extension)) + newline + ini;
            }
            changes.Add(path, IniEncoding.GetBytes(ini));
        }
        return changes;
    }

    internal static void SaveChanges(WampInstallation wamp, Dictionary<string, byte[]> requested, Action verify = null)
    {
        var changes = requested.Where(entry => !File.Exists(entry.Key) ||
            !File.ReadAllBytes(entry.Key).SequenceEqual(entry.Value)).ToList();
        if (changes.Count == 0)
        {
            if (verify != null) verify();
            return;
        }
        string backup = Path.Combine(wamp.Root, "wamp-assistant-backups", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var originals = new Dictionary<string, string>();
        foreach (var entry in changes)
        {
            if (!File.Exists(entry.Key)) continue;
            if ((File.GetAttributes(entry.Key) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Le fichier suivant est un lien. Modification annulée. " + entry.Key);
            string copy = Path.Combine(backup, entry.Key.Substring(wamp.Root.TrimEnd('\\', '/').Length).TrimStart('\\', '/'));
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(entry.Key, copy);
            originals.Add(entry.Key, copy);
        }

        var written = new List<string>();
        try
        {
            foreach (var entry in changes)
            {
                Replace(entry.Key, entry.Value);
                written.Add(entry.Key);
            }
            if (verify != null) verify();
        }
        catch (Exception error)
        {
            var failures = new List<string>();
            foreach (string path in written)
            {
                try
                {
                    if (originals.ContainsKey(path)) Replace(path, File.ReadAllBytes(originals[path]));
                    else File.Delete(path);
                }
                catch (Exception rollback) { failures.Add(rollback.Message); }
            }
            if (failures.Count > 0)
                throw new IOException("Restauration incomplète. Sauvegardes dans " + backup +
                    Environment.NewLine + String.Join(Environment.NewLine, failures), error);
            throw;
        }
    }

    private static void Replace(string path, byte[] content)
    {
        string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(stage, content);
            if (File.Exists(path)) File.Replace(stage, path, null);
            else File.Move(stage, path);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }
}
