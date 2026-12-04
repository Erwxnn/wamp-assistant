using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class PhpAddon
{
    internal readonly string Id, Title, Release;
    private readonly string hash82, hash83;

    internal PhpAddon(string id, string title, string release = null, string hash82 = null, string hash83 = null)
    {
        Id = id;
        Title = title;
        Release = release;
        this.hash82 = hash82;
        this.hash83 = hash83;
    }

    internal string Hash(Version php)
    {
        return php.Major == 8 && php.Minor == 2 ? hash82 : php.Major == 8 && php.Minor == 3 ? hash83 : null;
    }

    internal string Dll { get { return Id == "oci8" ? "php_oci8_19.dll" : "php_" + Id + ".dll"; } }
    internal string Module { get { return Id == "opcache" ? "Zend OPcache" : Id == "ioncube" ? "ionCube Loader" : Id; } }
    internal bool IsZend { get { return Id == "opcache" || Id == "xdebug" || Id == "ioncube"; } }
    internal bool IsOracle { get { return Id == "oci8" || Id == "pdo_oci"; } }
    public override string ToString() { return Title; }
}

internal static class PhpAddons
{
    private const string ComposerRelease = "2.11.3";
    private const string ComposerHash = "04f8b003da4e3a2459056591fbfebd02b4dc3e5adeb158616b90cf55a65113ec";
    private const string IonCubeHash = "0c3279fbc9fb35d791ff92b8f79d9b0542f9723a4ace1d745162c012af49a53f";
    private static readonly string[] IniNames = { "php.ini", "phpForApache.ini" };
    private static readonly Regex ExtensionLine = new Regex(
        @"^[ \t]*;?[ \t]*(?:zend_extension|extension)[ \t]*=[ \t]*[""']?(?<name>[^;""'\r\n]+)", RegexOptions.IgnoreCase);

    internal static readonly PhpAddon[] Catalog =
        "bcmath bz2 com_dotnet curl dba exif ffi fileinfo ftp gd gettext gmp intl ldap mbstring mysqli odbc opcache openssl pdo_mysql pdo_odbc pdo_pgsql pdo_sqlite pgsql shmop snmp soap sockets sodium sqlite3 tidy xsl zip"
        .Split(' ').Select(id => new PhpAddon(id, id)).Concat(new[] {
            new PhpAddon("xdebug", "Xdebug", "3.5.3", "56a62ebd342a143ced245f30de375f5b907ba50efaacf42801a5dd280006e127", "c178f05068a6f0cef4a37eaca6003a56120004bf4ac20db6ff20f6f1ce0b439e"),
            new PhpAddon("imagick", "Imagick", "3.8.1", "0ff60620895b652034fd87a23cd576ef27dffc3d9e24f8079ec5f5984a8ab4c3", "f99ac363f131740da38cf382008e77d6e9aca894e6900aa15fa08a2365354246"),
            new PhpAddon("redis", "Redis (extension PHP)", "6.3.0", "92ddf1e09011ada452c481e0c0e3551c6979d5ea865e2042651cd88216e5c4bf", "6d04d2b5db80c7c88e504c6fc8b969d42e4f9866eefccb08e949944107a501d3"),
            new PhpAddon("apcu", "APCu", "5.1.28", "a144f0c43f5b3f89ddb16a68290770e710a9a07136d6dacb855d1d16590636cd", "282a966a09e649bf2e2159b28c6d05ce837c5aa0972644dfe969bad4d95caecc"),
            new PhpAddon("mongodb", "MongoDB", "2.5.10", "443887d6f0aa3cc753d64873ffe1e33bb6427f3a1b1aa73b3a69f632c9c60540", "ad046f126304604f3bde0c730a440f7c122ec1329f65aad0ef2188c0a4ba6dfa"),
            new PhpAddon("ioncube", "ionCube Loader", "15.5.1", IonCubeHash, IonCubeHash),
            new PhpAddon("oci8", "Oracle OCI8", "3.4.1", "fd24b02d742afad157ec60c97e4e5cbf5e95aed67dd6d03b1421d018e7df88e3", "b2f366bc9afe86f900c9c12bb59134e8fbb7c6d0f4a6469ba55fbaaab21f11ad"),
            new PhpAddon("pdo_oci", "Oracle PDO_OCI"),
            new PhpAddon("composer", "Composer", ComposerRelease)
        }).ToArray();

    internal static bool CanSelect(PhpAddon addon, Version version)
    {
        if (addon.IsOracle) return false;
        return addon.Release == null || (addon.Id == "composer" ? version >= new Version(7, 2) : addon.Hash(version) != null);
    }

    internal static bool CanInstallManually(PhpAddon addon, Version version, string php)
    {
        if (addon.Id == "oci8") return addon.Hash(version) != null;
        if (addon.Id == "pdo_oci")
            return version.Major == 8 && version.Minor == 3 && File.Exists(Path.Combine(php, "ext", addon.Dll));
        return CanSelect(addon, version);
    }

    internal static HashSet<string> ReadModules(string phpDirectory, string ini)
    {
        string details;
        return ReadModules(phpDirectory, ini, out details);
    }

    private static HashSet<string> ReadModules(string phpDirectory, string ini, out string details)
    {
        var result = RunPhp(phpDirectory, "-c " + Quote(Path.Combine(phpDirectory, ini)) + " -m", phpDirectory);
        details = result.Text;
        if (result.Code != 0) throw new InvalidOperationException(ini + " : " + details);
        return new HashSet<string>(result.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    internal static string ComposerPath(string phpDirectory) { return Path.Combine(phpDirectory, "wamp-assistant", "composer.phar"); }

    internal static void Apply(WampInstallation wamp, Version version, IEnumerable<string> selected, bool allowOracle = false)
    {
        var ids = new HashSet<string>(selected, StringComparer.Ordinal);
        if (ids.Count == 0) return;
        if (ids.Except(Catalog.Select(item => item.Id)).Any())
            throw new InvalidDataException("Complément PHP inconnu.");
        WampOptions.VerifySqlTarget(wamp, version);
        string php = WampOptions.PhpRoot(wamp, version);
        var additions = new Dictionary<PhpAddon, string>();
        var changes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        bool composer = ids.Contains("composer");
        bool oracle = Catalog.Any(addon => addon.IsOracle && ids.Contains(addon.Id));
        if (oracle && !allowOracle) throw new InvalidOperationException("Configure Oracle depuis l’écran Compléments PHP.");
        var bundled = new Dictionary<string, HashSet<string>>();
        foreach (string ini in IniNames) bundled.Add(ini, ReadModules(php, ini));
        if (Catalog.Any(addon => ids.Contains(addon.Id) && addon.Hash(version) != null))
        {
            var build = RunPhp(php, "-n -r \"echo PHP_MAJOR_VERSION,'.',PHP_MINOR_VERSION,'|',PHP_ZTS,'|',PHP_INT_SIZE;\"", php);
            var info = RunPhp(php, "-n -i", php);
            if (build.Code != 0 || build.Text.Trim() != version.ToString(2) + "|1|8" || info.Code != 0 ||
                !Regex.IsMatch(info.Text, @"(?im)^PHP Extension Build\s*=>\s*API\d+,TS,VS16\s*$"))
                throw new InvalidOperationException("Le paquet exige PHP " + version.ToString(2) + " x64 Thread Safe compilé avec VS16.");
        }

        foreach (var addon in Catalog.Where(item => ids.Contains(item.Id)))
        {
            if (!(allowOracle ? CanInstallManually(addon, version, php) : CanSelect(addon, version)))
                throw new InvalidOperationException(addon + " : aucun paquet vérifié disponible pour PHP " + version + ".");
            if (addon.Id == "composer")
            {
                string target = ComposerPath(php);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                changes.Add(target, Download(new Uri("https://getcomposer.org/download/" + ComposerRelease + "/composer.phar"), ComposerHash));
                continue;
            }

            string dll = Path.Combine(php, "ext", addon.Dll);
            if (addon.Release == null)
            {
                if (!addon.IsOracle && IniNames.All(ini => bundled[ini].Contains(addon.Module))) continue;
                if (!File.Exists(dll)) throw new FileNotFoundException(addon + " : DLL fournie par PHP introuvable.", dll);
            }
            else
            {
                string directory = Path.Combine(php, "ext", "wampassistant", addon.Id);
                Directory.CreateDirectory(directory);
                dll = Path.Combine(directory, addon.Dll);
                PlanDownload(addon, version, wamp, php, dll, changes);
            }
            additions.Add(addon, dll);
        }
        if (oracle) PlanOracle(wamp, php, changes);

        foreach (string ini in IniNames)
        {
            string path = Path.Combine(php, ini);
            string previous = WampOptions.IniEncoding.GetString(File.ReadAllBytes(path));
            changes.Add(path, WampOptions.IniEncoding.GetBytes(WithExtensions(previous, additions)));
        }
        WampOptions.SaveChanges(wamp, changes, () => {
            foreach (string ini in IniNames)
            {
                string details;
                var modules = ReadModules(php, ini, out details);
                foreach (var addon in Catalog.Where(item => ids.Contains(item.Id) && item.Id != "composer"))
                    if (!modules.Contains(addon.Module))
                        throw new InvalidOperationException(addon + " ne se charge pas avec " + ini + ". " + details);
                if (ids.Contains("imagick"))
                {
                    var image = RunPhp(php, "-c " + Quote(Path.Combine(php, ini)) +
                        " -r \"$i=new Imagick();$i->newImage(1,1,'white');$i->setImageFormat('png');echo strlen($i->getImageBlob())>0?'__WAMP_PNG_OK__':'ERROR';\"", php);
                    if (image.Code != 0 || !image.Text.Contains("__WAMP_PNG_OK__")) throw new InvalidOperationException("Imagick ne peut pas produire de PNG avec " + ini + ". " + image.Text);
                }
            }
            if (composer)
            {
                var check = RunPhp(php, "-c " + Quote(Path.Combine(php, "php.ini")) + " " + Quote(ComposerPath(php)) + " --version --no-ansi", php);
                if (check.Code != 0 || !check.Text.Contains("Composer version " + ComposerRelease))
                    throw new InvalidOperationException("Composer ne démarre pas avec cette version de PHP. " + check.Text);
            }
        });
    }

    internal static string WithExtensions(string ini, Dictionary<PhpAddon, string> additions)
    {
        if (additions.Count == 0) return ini;
        string newline = ini.Contains("\r\n") ? "\r\n" : "\n";
        var scope = Regex.Match(ini, @"(?im)^[ \t]*\[(?:PATH|HOST)[ \t]*=");
        string global = scope.Success ? ini.Substring(0, scope.Index) : ini;
        string tail = scope.Success ? ini.Substring(scope.Index) : "";
        var kept = Regex.Split(global, "\\r?\\n").Where(line => !additions.Keys.Any(item => IsDirectiveFor(line, item))).ToList();
        if (kept.Count > 0 && kept.Last().Length == 0) kept.RemoveAt(kept.Count - 1);
        foreach (var entry in additions.OrderBy(pair => pair.Key.Id == "ioncube" ? 0 : pair.Key.Id == "opcache" ? 1 : 2))
        {
            string line = (entry.Key.IsZend ? "zend_extension" : "extension") + "=\"" + entry.Value.Replace('\\', '/') + "\"";
            int before = -1;
            if (entry.Key.Id == "ioncube")
                before = kept.FindIndex(existing => Regex.IsMatch(existing, @"^[ \t]*;?[ \t]*zend_extension[ \t]*=", RegexOptions.IgnoreCase));
            else if (entry.Key.Id == "opcache")
                before = kept.FindIndex(existing => IsDirectiveFor(existing, Xdebug));
            if (before < 0) kept.Add(line);
            else kept.Insert(before, line);
        }
        return String.Join(newline, kept) + newline + tail;
    }

    private static PhpAddon Xdebug { get { return Catalog.First(addon => addon.Id == "xdebug"); } }

    private static bool IsDirectiveFor(string line, PhpAddon addon)
    {
        var match = ExtensionLine.Match(line);
        if (!match.Success) return false;
        string value = match.Groups["name"].Value.Trim();
        string basename = value.Substring(Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\')) + 1);
        return basename.Equals(addon.Id, StringComparison.OrdinalIgnoreCase) ||
            basename.Equals(addon.Dll, StringComparison.OrdinalIgnoreCase) ||
            (addon.Id == "ioncube" && Regex.IsMatch(basename, @"^ioncube_loader_win_\d+\.\d+(?:_ts)?\.dll$", RegexOptions.IgnoreCase)) ||
            (addon.Id == "oci8" && Regex.IsMatch(basename, @"^(?:php_)?oci8(?:_\d+[a-z]*)?(?:\.dll)?$", RegexOptions.IgnoreCase)) ||
            (addon.Id == "xdebug" && basename.StartsWith("php_xdebug-", StringComparison.OrdinalIgnoreCase) &&
                basename.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
    }

    private static void PlanDownload(PhpAddon addon, Version version, WampInstallation wamp, string php, string dll,
        Dictionary<string, byte[]> changes)
    {
        string prefix = "php_" + addon.Id + "-" + addon.Release + "-" + version.ToString(2) + "-ts-vs16-";
        if (addon.Id == "xdebug")
        {
            changes.Add(dll, Download(new Uri("https://xdebug.org/files/" + prefix + "x86_64.dll"), addon.Hash(version)));
            return;
        }
        var url = addon.Id == "ioncube"
            ? new Uri("https://downloads.ioncube.com/loader_downloads/ioncube_loaders_win_vc16_x86-64.zip")
            : new Uri("https://downloads.php.net/~windows/pecl/releases/" + addon.Id + "/" + addon.Release + "/" + prefix + "x64.zip");
        using (var input = new MemoryStream(Download(url, addon.Hash(version)), false))
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read))
        {
            var entry = zip.GetEntry(addon.Id == "ioncube" ? "ioncube/ioncube_loader_win_" + version.ToString(2) + ".dll" : addon.Dll);
            if (entry == null) throw new InvalidDataException("DLL introuvable dans le paquet " + addon + ".");
            changes.Add(dll, Extract(entry));
            if (addon.Id != "imagick") return;
            string apacheBin = Path.Combine(wamp.Root, "bin", "apache", "apache" + wamp.Apache, "bin");
            if (!File.Exists(Path.Combine(apacheBin, "httpd.exe")))
                throw new FileNotFoundException("Apache actif est introuvable pour l’installation des bibliothèques ImageMagick.");
            foreach (var library in zip.Entries.Where(file => Regex.IsMatch(file.FullName,
                @"^(?:CORE_RL_|IM_MOD_RL_|FILTER_)[A-Za-z0-9_+.-]+\.dll$", RegexOptions.IgnoreCase)))
            {
                byte[] data = Extract(library);
                foreach (string target in new[] { Path.Combine(php, library.Name), Path.Combine(apacheBin, library.Name) })
                {
                    if (File.Exists(target) && !File.ReadAllBytes(target).SequenceEqual(data))
                        throw new IOException("Une autre version d’une bibliothèque ImageMagick est déjà présente : " + target);
                    changes.Add(target, data);
                }
            }
        }
    }

    private static void PlanOracle(WampInstallation wamp, string php, Dictionary<string, byte[]> changes)
    {
        string apacheBin = Path.Combine(wamp.Root, "bin", "apache", "apache" + wamp.Apache, "bin");
        if (!File.Exists(Path.Combine(apacheBin, "httpd.exe")))
            throw new FileNotFoundException("Apache actif est introuvable pour l’installation des bibliothèques Oracle.");
        if (VcPrerequisites.InstalledVersion(14, "x64") == null)
            throw new InvalidOperationException("Installe le runtime Microsoft Visual C++ v14 x64 requis par Oracle Instant Client.");
        ExternalTools.ReadOracleLibraries((name, entry) => {
            byte[] data = Extract(entry);
            foreach (string target in new[] { Path.Combine(php, name), Path.Combine(apacheBin, name) })
            {
                if (!File.Exists(target)) changes.Add(target, data);
                else
                {
                    using (var present = File.OpenRead(target))
                    using (var staged = new MemoryStream(data, false))
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                        if (!hash.ComputeHash(present).SequenceEqual(hash.ComputeHash(staged)))
                            throw new IOException("Une autre version d’une bibliothèque Oracle est déjà présente : " + target);
                }
            }
        });
    }

    private static byte[] Extract(ZipArchiveEntry entry)
    {
        using (var source = entry.Open())
        using (var result = new MemoryStream())
        {
            source.CopyTo(result);
            return result.ToArray();
        }
    }

    private static byte[] Download(Uri url, string hash)
    {
        using (var data = new MemoryStream())
        {
            WampCatalog.Download(url, data);
            data.Position = 0;
            WampCatalog.Verify(data, hash);
            return data.ToArray();
        }
    }

    internal static string CheckProject(string phpDirectory, string project)
    {
        string phar = ComposerPath(phpDirectory);
        if (!File.Exists(phar)) throw new FileNotFoundException("Installe d’abord Composer pour ce PHP.");
        if (!File.Exists(Path.Combine(project, "composer.lock")))
            throw new FileNotFoundException("Le dossier choisi doit contenir composer.lock.");
        var result = RunPhp(phpDirectory, "-c " + Quote(Path.Combine(phpDirectory, "php.ini")) + " " + Quote(phar) +
            " --no-plugins --no-scripts --no-interaction --no-ansi check-platform-reqs --lock", project);
        return (result.Code == 0 ? "Prérequis satisfaits." : "Des prérequis manquent ou sont incompatibles.") +
            Environment.NewLine + Environment.NewLine + result.Text;
    }

    private static string Quote(string argument) { return "\"" + argument + "\""; }

    private static ProcessResult RunPhp(string php, string args, string workingDirectory)
    {
        var start = new ProcessStartInfo(Path.Combine(php, "php.exe"), args) {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.EnvironmentVariables.Remove("PHPRC");
        start.EnvironmentVariables["PHP_INI_SCAN_DIR"] = "";
        using (var process = Process.Start(start))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill();
                throw new TimeoutException("Le diagnostic PHP a dépassé 30 secondes.");
            }
            return new ProcessResult { Code = process.ExitCode, Text = (output.Result + errors.Result).Trim() };
        }
    }

    private sealed class ProcessResult
    {
        internal int Code;
        internal string Text;
    }
}
