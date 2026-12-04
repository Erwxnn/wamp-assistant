using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

internal static class ExternalTools
{
    internal const string MailpitRelease = "1.34.1";
    internal const string OracleRelease = "19.33";
    internal const string MemuraiRelease = "4.1.2";
    internal const string MailpitWeb = "http://127.0.0.1:8025";
    internal const string OracleLicense = "https://www.oracle.com/downloads/licenses/instant-client-lic.html";
    internal const string MemuraiSite = "https://www.memurai.com/get-memurai";

    private const string MailpitArchiveHash = "6a562cb4d37d5806fa024e0614de7513e0b132934d47bd9b249bed1ff31eced3";
    private const string MailpitExeHash = "1651e3ce0fb6a4c3dea7278da48a07d56bf012f5eefcb63d510c2e44a4b53cf5";
    private const string OracleHash = "2f4df61a9d4be3d2227a7cbb540ec27780e6e4f7b2a274ca7a5c1d396377b3f6";
    private const string MemuraiHash = "11d009c8e93912e1899b5263d0e7d78907903913e1672b30020612ada6d27446";
    private static readonly string Home = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WampAssistant", "Tools");
    private static readonly string MailpitFolder = Path.Combine(Home, "Mailpit", MailpitRelease);
    private static readonly string MailpitExe = Path.Combine(MailpitFolder, "mailpit.exe");
    private static readonly string OracleArchive = Path.Combine(Home, "instantclient-basic-" + OracleRelease + "-x64.zip");
    private static readonly string MemuraiExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Memurai", "memurai.exe");
    private static Process mailpit;
    private static Process memurai;

    internal static bool MailpitInstalled { get { return File.Exists(MailpitExe); } }
    internal static bool MailpitRunning { get { return mailpit != null && !mailpit.HasExited; } }
    internal static bool OraclePrepared { get { return File.Exists(OracleArchive); } }
    internal static bool MemuraiInstalled { get { return File.Exists(MemuraiExe); } }
    internal static bool MemuraiRunning { get { return memurai != null && !memurai.HasExited; } }

    internal static void InstallMailpit()
    {
        string archive = Path.Combine(MailpitFolder, Guid.NewGuid().ToString("N") + ".zip");
        string pending = archive + ".exe";
        try
        {
            Download(archive, new Uri("https://github.com/axllent/mailpit/releases/download/v" +
                MailpitRelease + "/mailpit-windows-amd64.zip"), MailpitArchiveHash,
                "release-assets.githubusercontent.com", "objects.githubusercontent.com");
            using (var file = File.OpenRead(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            using (var source = RequiredEntry(zip, "mailpit.exe").Open())
            using (var target = new FileStream(pending, FileMode.CreateNew))
                source.CopyTo(target);
            using (var file = File.OpenRead(pending)) WampCatalog.Verify(file, MailpitExeHash);
            if (File.Exists(MailpitExe)) File.Replace(pending, MailpitExe, null);
            else File.Move(pending, MailpitExe);
        }
        finally { DeleteIfPresent(pending); DeleteIfPresent(archive); }
    }

    internal static void StartMailpit()
    {
        if (MailpitRunning) return;
        StopMailpit();
        if (!MailpitInstalled) InstallMailpit();
        var start = new ProcessStartInfo(MailpitExe, "--smtp 127.0.0.1:1025 --listen 127.0.0.1:8025 --disable-version-check --database \"" +
            Path.Combine(MailpitFolder, "mailpit.db") + "\"") {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = MailpitFolder
        };
        foreach (string key in start.EnvironmentVariables.Keys.Cast<string>().Where(key => key.StartsWith("MP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.EnvironmentVariables.Remove(key);
        // Keep the verified executable open while Windows starts it.
        using (var file = VerifiedMailpit())
        {
            mailpit = Process.Start(start);
        }
        try
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (mailpit.WaitForExit(200))
                    throw new IOException("Mailpit s’est arrêté au démarrage. Vérifie la disponibilité des ports locaux 1025 et 8025.");
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(MailpitWeb + "/livez");
                    request.Timeout = 500;
                    request.Proxy = null;
                    request.AllowAutoRedirect = false;
                    using (var response = (HttpWebResponse)request.GetResponse())
                        if (response.StatusCode == HttpStatusCode.OK && MailpitRunning) return;
                }
                catch (WebException) { }
            }
            throw new IOException("Mailpit n’a pas répondu au contrôle de démarrage.");
        }
        catch { StopMailpit(); throw; }
    }

    private static FileStream VerifiedMailpit()
    {
        try { return OpenVerified(MailpitExe, MailpitExeHash); }
        catch (InvalidDataException)
        {
            InstallMailpit();
            return OpenVerified(MailpitExe, MailpitExeHash);
        }
    }

    internal static void StopMailpit()
    {
        Stop(ref mailpit);
    }

    internal static int InstallMemurai()
    {
        string installer = Path.Combine(Home, Guid.NewGuid().ToString("N") + ".msi");
        try
        {
            Download(installer, new Uri("https://dist.memurai.com/releases/Memurai-Developer/" +
                MemuraiRelease + "/Memurai-Developer-v" + MemuraiRelease + ".msi"), MemuraiHash);
            using (var verified = File.OpenRead(installer))
            {
                WampCatalog.Verify(verified, MemuraiHash);
                string msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                using (var process = Process.Start(new ProcessStartInfo(msiexec, "/i \"" + installer +
                    "\" /norestart ADD_FIREWALL_RULE=0 ADD_INSTALLFOLDER_TO_PATH=0 INSTALL_SERVICE=0") {
                    UseShellExecute = true, Verb = "runas"
                }))
                {
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
        }
        finally { DeleteIfPresent(installer); }
    }

    internal static void StartMemurai()
    {
        if (MemuraiRunning) return;
        StopMemurai();
        if (!MemuraiInstalled) throw new FileNotFoundException("Memurai est introuvable dans le dossier Windows Program Files par défaut.");
        string folder = Path.Combine(Home, "Memurai");
        Directory.CreateDirectory(folder);
        memurai = Process.Start(new ProcessStartInfo(MemuraiExe, "--bind 127.0.0.1 --port 6379 --protected-mode yes") {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder
        });
        try
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (memurai.WaitForExit(200))
                    throw new IOException("Memurai s’est arrêté au démarrage. Vérifie si le port 6379 est déjà utilisé.");
                try
                {
                    TestRedis("127.0.0.1", 6379, false);
                    if (MemuraiRunning) return;
                }
                catch (SocketException) { }
            }
            throw new IOException("Memurai n’a pas répondu au contrôle de démarrage.");
        }
        catch { StopMemurai(); throw; }
    }

    internal static void StopMemurai()
    {
        Stop(ref memurai);
    }

    private static void Stop(ref Process tool)
    {
        if (tool == null) return;
        if (!tool.HasExited)
        {
            try { tool.Kill(); }
            catch (InvalidOperationException) { }
            if (!tool.WaitForExit(3000)) throw new IOException("Le processus ne s’est pas arrêté dans le délai prévu.");
        }
        tool.Dispose();
        tool = null;
    }

    internal static string TestRedis(string host, int port, bool tls)
    {
        host = host.Trim('[', ']');
        AddressFamily family = Uri.CheckHostName(host) == UriHostNameType.IPv6 ?
            AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        using (var client = new TcpClient(family))
        {
            var connection = client.ConnectAsync(host, port);
            if (Task.WhenAny(connection, Task.Delay(3000)).GetAwaiter().GetResult() != connection)
                throw new TimeoutException("Le serveur Redis ne répond pas à la connexion.");
            connection.GetAwaiter().GetResult();
            client.ReceiveTimeout = client.SendTimeout = 3000;
            using (var network = client.GetStream())
            using (var secure = tls ? new SslStream(network, true) : null)
            {
                if (secure != null) secure.AuthenticateAsClient(host);
                Stream stream = tls ? (Stream)secure : network;
                byte[] ping = Encoding.ASCII.GetBytes("*1\r\n$4\r\nPING\r\n");
                stream.Write(ping, 0, ping.Length);
                var line = new StringBuilder();
                var deadline = Stopwatch.StartNew();
                while (line.Length < 512 && deadline.ElapsedMilliseconds < 3000)
                {
                    int character = stream.ReadByte();
                    if (character < 0 || character == '\n') break;
                    line.Append((char)character);
                }
                string reply = line.ToString().TrimEnd('\r');
                if (reply == "+PONG") return "Redis répond à PING.";
                if (reply.StartsWith("-NOAUTH ", StringComparison.Ordinal)) return "Redis est joignable et demande une authentification.";
                if (reply.StartsWith("-NOPERM ", StringComparison.Ordinal)) return "Redis est joignable et refuse la commande PING.";
                throw new IOException("Le point de connexion n’a pas renvoyé la réponse Redis attendue.");
            }
        }
    }

    internal static void PrepareOracle()
    {
        using (OpenOracleArchive()) { }
    }

    private static FileStream OpenOracleArchive()
    {
        try { return OpenVerified(OracleArchive, OracleHash); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (InvalidDataException) { }
        string pending = OracleArchive + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Download(pending, new Uri("https://download.oracle.com/otn_software/nt/instantclient/1933000/" +
                "instantclient-basic-windows.x64-19.33.0.0.0dbru.zip"), OracleHash);
            if (File.Exists(OracleArchive)) File.Replace(pending, OracleArchive, null);
            else File.Move(pending, OracleArchive);
            return OpenVerified(OracleArchive, OracleHash);
        }
        finally { DeleteIfPresent(pending); }
    }

    internal static void ReadOracleLibraries(Action<string, ZipArchiveEntry> useLibrary)
    {
        using (var file = OpenOracleArchive())
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            foreach (string name in new[] { "oci.dll", "oraociei19.dll", "orannzsbb19.dll", "oraons.dll" })
                useLibrary(name, RequiredEntry(zip, "instantclient_19_33/" + name));
    }

    private static ZipArchiveEntry RequiredEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry == null) throw new InvalidDataException("Fichier absent du paquet : " + name);
        return entry;
    }

    private static void Download(string path, Uri url, string hash, params string[] redirects)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            WampCatalog.Download(url, file, redirects);
            file.Position = 0;
            WampCatalog.Verify(file, hash);
        }
    }

    private static FileStream OpenVerified(string path, string hash)
    {
        var file = File.OpenRead(path);
        try
        {
            WampCatalog.Verify(file, hash);
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
