using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;

internal sealed class SqlPackage
{
    internal readonly string Release, Hash, EntryFolder;
    internal readonly Uri Url;

    private SqlPackage(string release, string hash, string legacyPhp)
    {
        Release = release;
        Hash = hash;
        EntryFolder = legacyPhp == null ? "Windows/" : "Windows-" + legacyPhp + "/x64/";
        string archive = legacyPhp == null ? "Windows_" + release + "RTW.zip" : "Windows-" + legacyPhp + ".zip";
        Url = new Uri("https://github.com/microsoft/msphpsql/releases/download/v" + release + "/" + archive);
    }

    // Compatibility: Microsoft PHP Drivers for SQL Server support matrix and Windows release assets.
    internal static SqlPackage ForPhp(Version php)
    {
        if (php.Major == 8)
        {
            switch (php.Minor)
            {
                case 6:
                case 5:
                case 4: return new SqlPackage("5.14.0", "34183dc2d56a6d1d4059e2e150270801cab14fe51888bdce3162484ea56a0b9c", null);
                case 3: return new SqlPackage("5.13.3", "1538292e1463dc706e0c3038d685b9e55781e592b0dc8634ecf54f44eef4d4d8", null);
                case 2:
                case 1: return new SqlPackage("5.12.0", "48c2067c8fc4683418d3096807af92a65660245be846a61bb65f93d28272ff71", null);
                case 0: return new SqlPackage("5.11.1", "4c79a0850d87535814f851bccf0be1dc5459143a76f58e639a4d39463a2d740d", "8.0");
            }
        }
        if (php.Major == 7 && php.Minor == 4)
            return new SqlPackage("5.10.1", "f61e1f784eebcce881dcf443643c261820be03d5efb5e1751421b5c0058adeae", "7.4");
        return null;
    }

    internal static string[] DriverNames(Version php)
    {
        string suffix = php.Major.ToString() + php.Minor + "_ts_x64.dll";
        return new[] { "php_sqlsrv_" + suffix, "php_pdo_sqlsrv_" + suffix };
    }

    internal void Extract(Stream archive, Version php, string folder)
    {
        WampCatalog.Verify(archive, Hash);
        archive.Position = 0;
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, true))
        foreach (string name in DriverNames(php))
        {
            string entryName = EntryFolder == "Windows/" ? name : name.Replace("_x64.dll", ".dll");
            var entry = zip.GetEntry(EntryFolder + entryName);
            if (entry == null)
                throw new InvalidDataException("DLL x64 Thread Safe absente du paquet Microsoft : " + name);
            using (Stream source = entry.Open())
            using (var target = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write))
                source.CopyTo(target);
        }
    }
}

internal static class SqlInstallation
{
    private const string OdbcKey = @"SOFTWARE\ODBC\ODBCINST.INI";
    private static readonly Uri OdbcMsi = new Uri("https://download.microsoft.com/download/d9e0faf1-98b7-4844-a0f1-0eef2b3e449c/amd64/1036/msodbcsql.msi");
    private const string OdbcHash = "32323c8cad776e2596910f453ee2dde866c75b6bfaf1f172a362fc9affd9de75";

    internal static string FindOdbc()
    {
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var drivers = machine.OpenSubKey(OdbcKey + @"\ODBC Drivers"))
        {
            if (drivers == null) return null;
            foreach (int major in new[] { 18, 17 })
            {
                string name = "ODBC Driver " + major + " for SQL Server";
                if (!String.Equals(drivers.GetValue(name) as string, "Installed", StringComparison.OrdinalIgnoreCase))
                    continue;
                using (var driver = machine.OpenSubKey(OdbcKey + "\\" + name))
                {
                    string path = driver == null ? null : driver.GetValue("Driver") as string;
                    if (String.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                    var info = FileVersionInfo.GetVersionInfo(path);
                    var version = new Version(info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart, info.ProductPrivatePart);
                    if (version.Major == major && version >= new Version(17, 4, 2, 0)) return name;
                }
            }
        }
        return null;
    }

    internal static string Apply(WampInstallation wamp, Version php, SqlPackage package, Func<string, bool> acceptOdbcLicense, string temporaryDirectory = null)
    {
        WampOptions.VerifySqlTarget(wamp, php);
        string folder = Path.Combine(temporaryDirectory ?? Path.GetTempPath(), "WampAssistant-Sql-" + Guid.NewGuid().ToString("N"));
        string msi = Path.Combine(folder, "msodbcsql.msi");
        Directory.CreateDirectory(folder);
        try
        {
            using (var archive = new MemoryStream())
            {
                WampCatalog.Download(package.Url, archive, "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com");
                archive.Position = 0;
                package.Extract(archive, php, folder);
            }
            string odbc = FindOdbc();
            if (odbc == null)
            {
                if (acceptOdbcLicense == null)
                    throw new InvalidOperationException("Le pilote ODBC a disparu depuis la confirmation. Relance l’installation SQL Server.");
                using (var download = new FileStream(msi, FileMode.CreateNew, FileAccess.Write))
                    WampCatalog.Download(OdbcMsi, download);
                if (!InstallOdbc(msi, acceptOdbcLicense)) return null;
                odbc = FindOdbc();
                if (odbc == null) throw new InvalidOperationException("Le pilote ODBC x64 est introuvable après l’installation.");
            }
            WampOptions.ConfigureSqlServer(wamp, php, folder);
            return odbc;
        }
        finally
        {
            foreach (string file in SqlPackage.DriverNames(php).Select(name => Path.Combine(folder, name)).Concat(new[] { msi }))
                if (File.Exists(file)) File.Delete(file);
            Directory.Delete(folder);
        }
    }

    internal static string ReadOdbcLicense(string msi)
    {
        dynamic windowsInstaller = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer"));
        dynamic database = null, view = null, row = null;
        try
        {
            database = windowsInstaller.OpenDatabase(msi, 0);
            view = database.OpenView("SELECT `Text` FROM `Control` WHERE `Dialog_`='LicenseAgreementDlg' AND `Control`='Memo'");
            view.Execute();
            row = view.Fetch();
            string license = row == null ? null : row.StringData[1];
            if (String.IsNullOrWhiteSpace(license) || !license.StartsWith(@"{\rtf", StringComparison.Ordinal))
                throw new InvalidDataException("Licence ODBC introuvable dans l’installateur Microsoft.");
            return license;
        }
        finally
        {
            foreach (object resource in new object[] { row, view, database, windowsInstaller })
                if (resource != null) Marshal.ReleaseComObject(resource);
        }
    }

    private static bool InstallOdbc(string msi, Func<string, bool> acceptLicense)
    {
        using (var verified = new FileStream(msi, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            WampCatalog.Verify(verified, OdbcHash);
            if (!acceptLicense(ReadOdbcLicense(msi))) return false;
            string windowsInstaller = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            var installer = new ProcessStartInfo(windowsInstaller,
                "/i \"" + msi + "\" /passive /norestart IACCEPTMSODBCSQLLICENSETERMS=YES") {
                UseShellExecute = true, Verb = "runas"
            };
            using (var process = Process.Start(installer))
            {
                process.WaitForExit();
                if (VcPrerequisites.NeedsRestart(process.ExitCode))
                    VcPrerequisites.DeferUntilRestart("Microsoft ODBC Driver 18", null);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("L’installateur ODBC s’est terminé avec le code " + process.ExitCode + ".");
            }
            return true;
        }
    }
}
