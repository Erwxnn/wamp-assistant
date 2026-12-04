using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class WampInstallation
{
    internal string Root;
    internal Version Manager, Php, Apache;

    internal static WampInstallation Find(string selectedRoot)
    {
        if (!String.IsNullOrEmpty(selectedRoot))
            return Read(Path.GetFullPath(selectedRoot));

        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (RegistryKey hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        foreach (string branch in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                                          @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            foreach (string location in RegisteredRoots(hive, branch))
                if (Path.IsPathRooted(location))
                    roots.Add(Path.GetFullPath(location).TrimEnd('\\', '/'));
        }
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed))
            roots.Add(Path.Combine(drive.RootDirectory.FullName, "wamp64"));

        var installations = roots.Select(Read).Where(item => item != null).ToList();
        if (installations.Count > 1)
            throw new InvalidOperationException("Plusieurs installations ont été détectées. Choisis le dossier WampServer à gérer.");
        return installations.SingleOrDefault();
    }

    private static RegistryKey ReadRegistryKey(RegistryKey hive, string path)
    {
        try { return hive.OpenSubKey(path); }
        catch (SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static IEnumerable<string> RegisteredRoots(RegistryKey hive, string branch)
    {
        using (var registry = ReadRegistryKey(hive, branch))
        {
            if (registry == null) yield break;
            foreach (string name in registry.GetSubKeyNames())
            using (var entry = ReadRegistryKey(registry, name))
            {
                if (entry == null) continue;
                string title = entry.GetValue("DisplayName") as string ?? "";
                string location = entry.GetValue("InstallLocation") as string ?? "";
                if (title.StartsWith("Wampserver", StringComparison.OrdinalIgnoreCase) && location.Length > 0)
                    yield return location.Trim('"');
            }
        }
    }

    internal static WampInstallation Read(string root)
    {
        string conf = Path.Combine(root, "wampmanager.conf");
        if (!File.Exists(conf) || !File.Exists(Path.Combine(root, "wampmanager.exe"))) return null;
        var text = File.ReadAllText(conf);
        if (!Regex.IsMatch(text, @"(?im)^wampserverMode\s*=\s*""64bit"""))
            throw new InvalidOperationException("Cette édition de l’assistant prend en charge WampServer x64.");
        return new WampInstallation {
            Root = Path.GetFullPath(root),
            Manager = ReadVersion(text, "wampserverVersion"),
            Php = ReadVersion(text, "phpVersion"),
            Apache = ReadVersion(text, "apacheVersion")
        };
    }

    private static Version ReadVersion(string text, string key)
    {
        var match = Regex.Match(text, @"(?im)^" + key + @"\s*=\s*""([\d.]+)""");
        Version parsed;
        if (!Version.TryParse(match.Groups[1].Value, out parsed))
            throw new InvalidDataException("Version introuvable dans wampmanager.conf (" + key + ").");
        return parsed;
    }

    internal IEnumerable<Version> Installed(string component)
    {
        string name = component.ToLowerInvariant();
        string directory = Path.Combine(Root, "bin", name);
        if (!Directory.Exists(directory)) yield break;
        foreach (string path in Directory.GetDirectories(directory, name + "*"))
        {
            Version version;
            if (Version.TryParse(Path.GetFileName(path).Substring(name.Length), out version))
                yield return version;
        }
    }
}

internal sealed class WampPackage
{
    internal string Component, Hash;
    internal Version Version, MinimumVc14, MinimumWampmanager;
    internal Uri Url;

    internal string DisplayName { get { return Component == "PHP" ? "PHP " + Version.ToString(2) : Component; } }

    public override string ToString()
    {
        return Component + " " + Version;
    }
}

internal sealed class CatalogDownload
{
    internal Uri Url;
    internal string Hash, Title, Notes;
}

internal static class WampCatalog
{
    internal static readonly Uri Home = new Uri("https://wampserver.aviatechno.net/");
    private const string PackagePaths =
        @"^/files/(?:(?<full>install)/wampserver(?<v>[\d.]+)_x64|(?<update>updates)/wampserver3_x64_update(?<v>[\d.]+)|(?<php>php)/wampserver3_x64_addon_php(?<v>[\d.]+)|(?<apache>apache)/wampserver3_x64_addon_apache(?<v>[\d.]+))\.exe$";
    private static readonly Regex NoteAfterDownload = new Regex(
        @"\G\s*<li\s+class\s*=\s*['""]note(?:scroll)?['""][^>]*>(?<note>[\s\S]*?)</li>", RegexOptions.IgnoreCase);

    internal static IEnumerable<CatalogDownload> Downloads(string html)
    {
        foreach (Match row in Regex.Matches(html, @"<li\b[^>]*>(?<row>(?:(?!<li\b)[\s\S])*?)</li>", RegexOptions.IgnoreCase))
        {
            string item = row.Groups["row"].Value;
            var link = Regex.Match(item, @"<a\b[^>]*\bhref\s*=\s*['""](?<url>[^'""]+)['""][^>]*>(?<title>[\s\S]*?)</a>", RegexOptions.IgnoreCase);
            Uri url;
            if (!link.Success || !Uri.TryCreate(Home, WebUtility.HtmlDecode(link.Groups["url"].Value), out url) ||
                url.Scheme != Uri.UriSchemeHttps || url.Authority != Home.Authority || url.UserInfo.Length > 0) continue;
            var hash = Regex.Match(item, @"SHA-256(?:\s|&nbsp;|<[^>]+>)+([0-9a-f]{64})(?![0-9a-f])", RegexOptions.IgnoreCase);
            if (!hash.Success) continue;
            // A vendor note belongs to the adjacent download, and must not be read across sections.
            var note = NoteAfterDownload.Match(html, row.Index + row.Length);
            yield return new CatalogDownload { Url = url, Hash = hash.Groups[1].Value,
                Title = PlainText(link.Groups["title"].Value), Notes = PlainText(note.Groups["note"].Value) };
        }
    }

    private static string PlainText(string html)
    {
        return WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]+>", " ")).Trim();
    }

    private static Version MentionedVersion(string text, string expression)
    {
        var match = Regex.Match(text, expression, RegexOptions.IgnoreCase);
        foreach (Group group in match.Groups.Cast<Group>().Skip(1))
        {
            Version version;
            if (group.Success && Version.TryParse(group.Value.TrimEnd('.'), out version)) return version;
        }
        return null;
    }

    internal static List<WampPackage> Parse(string html)
    {
        var packages = new List<WampPackage>();
        foreach (var download in Downloads(html))
        {
            var path = Regex.Match(download.Url.AbsolutePath, PackagePaths, RegexOptions.IgnoreCase);
            Version version;
            if (!path.Success || !Version.TryParse(path.Groups["v"].Value, out version)) continue;
            string component = path.Groups["full"].Success ? "Installation complète" :
                path.Groups["update"].Success ? "Wampmanager" : path.Groups["php"].Success ? "PHP" : "Apache";
            bool addon = component == "PHP" || component == "Apache";
            packages.Add(new WampPackage {
                Component = component, Version = version, Url = download.Url, Hash = download.Hash,
                MinimumVc14 = MentionedVersion(download.Notes, @"V14\s*[-–:]?\s*(14(?:\.\d+){2,3})"),
                MinimumWampmanager = addon ? MentionedVersion(download.Notes,
                    @"(?:Wampserver\s+([\d.]+)\s+update|(?:mise\s+à\s+jour\s+(?:de\s+)?Wampserver)\s+([\d.]+))") : null
            });
        }
        foreach (string component in new[] { "Installation complète", "Wampmanager", "PHP", "Apache" })
            if (!packages.Any(package => package.Component == component))
                throw new InvalidDataException("Le catalogue ne contient aucun paquet vérifiable pour " + component + ".");
        return packages.OrderByDescending(package => package.Version).ToList();
    }

    internal static List<WampPackage> Available(IEnumerable<WampPackage> packages, WampInstallation wamp, bool otherPhpBranches)
    {
        if (wamp == null) return packages.Where(p => p.Component == "Installation complète").Take(1).ToList();
        var result = packages.Where(p => p.Component == "Wampmanager" && p.Version > wamp.Manager).Take(1).ToList();
        foreach (string component in new[] { "PHP", "Apache" })
        {
            var installed = wamp.Installed(component).ToList();
            var candidates = packages.Where(p => p.Component == component && !installed.Contains(p.Version));
            foreach (var branch in candidates.GroupBy(p => new { p.Version.Major, p.Version.Minor }))
            {
                var existing = installed.Where(v => v.Major == branch.Key.Major && v.Minor == branch.Key.Minor).ToList();
                if (existing.Count == 0 && (component != "PHP" || !otherPhpBranches)) continue;
                var newest = branch.First();
                if (existing.All(v => newest.Version > v)) result.Add(newest);
            }
        }
        return result;
    }

    internal static void Download(Uri url, Stream destination, params string[] redirectHosts)
    {
        for (int hop = 0; hop < 5; hop++)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WampAssistant/1.0";
            request.AllowAutoRedirect = false;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using (Stream source = response.GetResponseStream()) source.CopyTo(destination);
                    return;
                }
                int code = (int)response.StatusCode;
                Uri next;
                string location = response.Headers[HttpResponseHeader.Location];
                if (code < 300 || code >= 400 || String.IsNullOrEmpty(location) || !Uri.TryCreate(url, location, out next) ||
                    next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    !redirectHosts.Contains(next.Host, StringComparer.OrdinalIgnoreCase))
                    throw new IOException("Téléchargement indisponible (" + code + ").");
                url = next;
            }
        }
        throw new IOException("Le téléchargement a dépassé le nombre de redirections autorisé.");
    }

    internal static string ReadPage(Uri url)
    {
        using (var data = new MemoryStream())
        {
            Download(url, data);
            return Encoding.UTF8.GetString(data.ToArray());
        }
    }

    internal static void Verify(Stream stream, string expected)
    {
        using (var sha = SHA256.Create())
        {
            string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Le SHA-256 du fichier diffère de celui publié.");
        }
    }

    internal static int Install(WampPackage package, WampInstallation wamp, VcPrerequisites prerequisites,
        string automaticDirectory = null, Action<string> log = null)
    {
        if (package.Component != "Installation complète" && wamp == null)
            throw new InvalidOperationException("WampServer est introuvable. Actualise la détection.");
        if (package.Component == "Installation complète" && WampInstallation.Find(null) != null)
            throw new InvalidOperationException("WampServer est déjà installé. Actualise la détection.");

        if (automaticDirectory != null && package.Component != "PHP")
            throw new InvalidOperationException("Le mode automatique est réservé aux add-ons PHP.");
        prerequisites.Ensure(package, wamp, automaticDirectory, log);
        string folder = Path.Combine(automaticDirectory ?? Path.GetTempPath(), "WampAssistant-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, Path.GetFileName(package.Url.AbsolutePath));
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) Download(package.Url, file);
            using (var verifiedFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Verify(verifiedFile, package.Hash);
                string args = wamp == null ? "" : "/DIR=\"" + wamp.Root.TrimEnd('\\') + "\"";
                var start = new ProcessStartInfo(path, args) { UseShellExecute = true, Verb = "runas" };
                start.Arguments += " /NORESTART /RESTARTEXITCODE=3010";
                if (automaticDirectory != null)
                {
                    string logPath = Path.Combine(automaticDirectory, "install-php-" + package.Version + ".log");
                    if (File.Exists(logPath)) TrustedPaths.Verify(logPath);
                    start.Arguments += " /SP- /VERYSILENT /SUPPRESSMSGBOXES /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /LOG=\"" + logPath + "\"";
                    start.UseShellExecute = false;
                    start.Verb = "";
                    start.CreateNoWindow = true;
                }
                using (var installer = Process.Start(start))
                {
                    installer.WaitForExit();
                    if (VcPrerequisites.NeedsRestart(installer.ExitCode))
                        VcPrerequisites.DeferUntilRestart(package.ToString(), automaticDirectory, packageCompleted: true);
                    return installer.ExitCode;
                }
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            Directory.Delete(folder);
        }
    }
}
