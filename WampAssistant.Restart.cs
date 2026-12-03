using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal sealed class InstallContinuation
{
    internal string Component, Root, Hash, Boot;
    internal Version Version;
    internal bool PackageCompleted;
    internal bool IsSql { get { return Component == "SQL Server"; } }

    private const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunValue = "WampAssistant-Reprise";
    private static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WampAssistant", "Resume");
    private static readonly string State = Path.Combine(Home, "installation.xml");

    internal bool Matches(WampPackage package)
    {
        return Component == package.Component && Version == package.Version &&
            String.Equals(Hash, package.Hash, StringComparison.OrdinalIgnoreCase);
    }

    internal bool IsReady(string currentBoot)
    {
        return !String.Equals(Boot, currentBoot, StringComparison.Ordinal);
    }

    internal static bool Exists() { return File.Exists(State); }

    internal static FileStream Lock()
    {
        Directory.CreateDirectory(Home);
        return new FileStream(Path.Combine(Home, "installation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal static InstallContinuation Load() { return Exists() ? Read(State) : null; }

    internal static InstallContinuation Read(string path)
    {
        var xml = XDocument.Load(path).Root;
        var pending = new InstallContinuation {
            Component = (string)xml.Attribute("component"), Root = (string)xml.Attribute("root"),
            Hash = (string)xml.Attribute("hash"), Version = Version.Parse((string)xml.Attribute("version")),
            Boot = (string)xml.Attribute("boot"), PackageCompleted = (bool)xml.Attribute("completed")
        };
        if (String.IsNullOrEmpty(pending.Root)) pending.Root = null;
        if (!new[] { "Installation complète", "Wampmanager", "Apache", "PHP", "SQL Server" }.Contains(pending.Component) ||
            (String.IsNullOrEmpty(pending.Root) ? pending.Component != "Installation complète" : !Path.IsPathRooted(pending.Root)) ||
            (!pending.IsSql && !Regex.IsMatch(pending.Hash ?? "", "^[0-9a-fA-F]{64}$")) ||
            !Regex.IsMatch(pending.Boot ?? "", @"^\d+$"))
            throw new InvalidDataException("Le fichier de reprise de l’installation est invalide.");
        return pending;
    }

    internal void Write(string path)
    {
        var xml = new XElement("resume", new XAttribute("component", Component), new XAttribute("root", Root ?? ""),
            new XAttribute("hash", Hash ?? ""), new XAttribute("version", Version), new XAttribute("boot", Boot),
            new XAttribute("completed", PackageCompleted));
        AutomaticPhp.WriteAtomically(path, Encoding.UTF8.GetBytes(xml.ToString()));
    }

    internal void Save(RestartRequiredException restart)
    {
        Boot = restart.Boot;
        PackageCompleted = PackageCompleted || restart.PackageCompleted;
        Write(State);
        Arm();
    }

    internal static string ResumeCommand(string executable) { return "\"" + executable + "\" --resume-install"; }

    internal static void Arm()
    {
        string worker = Path.Combine(Home, "WampAssistant.exe");
        WatchTask.StageExecutable(System.Windows.Forms.Application.ExecutablePath, worker);
        using (var key = Registry.CurrentUser.CreateSubKey(RunOnce))
            key.SetValue(RunValue, ResumeCommand(worker), RegistryValueKind.String);
    }

    internal static void Clear()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunOnce, true))
            if (key != null) key.DeleteValue(RunValue, false);
        if (File.Exists(State)) File.Delete(State);
    }

    internal bool IsInstalled(WampInstallation wamp)
    {
        if (wamp == null) return false;
        if (Component == "Installation complète" || Component == "Wampmanager") return wamp.Manager >= Version;
        return (Component == "Apache" || Component == "PHP") && wamp.Installed(Component).Contains(Version);
    }
}

internal static class RestartWindows
{
    internal const string Question = "Enregistre ton travail avant de continuer. Redémarrer Windows maintenant ?";

    internal static void Restart()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0 /d p:4:2") {
            UseShellExecute = false, CreateNoWindow = true
        };
        using (var command = Process.Start(start))
        {
            command.WaitForExit();
            if (command.ExitCode != 0)
                throw new InvalidOperationException("Windows a refusé le redémarrage (code " + command.ExitCode + "). Tu peux redémarrer manuellement.");
        }
    }

    internal static bool AskConnectedAdministrator(string detail)
    {
        IntPtr list;
        int count;
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out list, out count)) return false;
        try
        {
            int size = Marshal.SizeOf(typeof(Session));
            for (int index = 0; index < count; index++)
            {
                var session = (Session)Marshal.PtrToStructure(IntPtr.Add(list, index * size), typeof(Session));
                if (session.State != 0 || session.Id == 0 || !IsAdministrator(session.Id)) continue;
                const string title = "WampAssistant · Redémarrage du serveur";
                string message = detail + "\n\nLa mise à jour automatique reprendra au démarrage. " + Question;
                int answer;
                if (WTSSendMessage(IntPtr.Zero, session.Id, title, Encoding.Unicode.GetByteCount(title),
                    message, Encoding.Unicode.GetByteCount(message), 0x134, 90, out answer, true))
                    return answer == 6 && IsAdministrator(session.Id); // IDYES
            }
            return false;
        }
        finally { WTSFreeMemory(list); }
    }

    private static bool IsAdministrator(int session)
    {
        IntPtr token;
        if (!WTSQueryUserToken(session, out token)) return false;
        try
        {
            using (var user = new WindowsIdentity(token))
                if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return true;
            IntPtr linked;
            int size;
            if (!GetTokenInformation(token, 19, out linked, IntPtr.Size, out size)) return false; // TokenLinkedToken
            try
            {
                using (var user = new WindowsIdentity(linked))
                    return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
            }
            finally { CloseHandle(linked); }
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Session
    {
        internal int Id;
        internal IntPtr Name;
        internal int State;
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(int session, out IntPtr token);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSSendMessage(IntPtr server, int session, string title, int titleLength, string message, int messageLength,
        int style, int seconds, out int response, bool wait);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int kind, out IntPtr info, int capacity, out int size);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
