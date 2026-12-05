// RDR2 Co-op Community Fixes (unofficial): the single-file installer. It carries a release's zip (the same file as that
// release's .zip download, byte for byte: its name and SHA-256 are printed and checked), and:
//  1. asks Windows for administrator rights once (the setup it runs needs them, and then doesn't ask again);
//  2. checks the zip it carries against the SHA-256 baked in when it was built;
//  3. unpacks it to a new temporary folder and runs the RDR2-Coop-Setup.exe in it, in this window, passing on any
//     options (see tools/community-install/Setup/Setup.cs: everything else happens there);
//  4. deletes the temporary folder once setup has finished. (Setup keeps its own uninstaller copy elsewhere.)
// Run again on a game that has co-op, it uninstalls too (U), which leaves the game folder safe for Red Dead Online.
// GPL-3.0, like the rest of the mod.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

static class Installer
{
    static int Main(string[] args)
    {
        bool noElevate = args.Any(a => a.Equals("--no-elevate", StringComparison.OrdinalIgnoreCase));
        bool noPause = args.Any(a => a.Equals("--no-pause", StringComparison.OrdinalIgnoreCase)) || Console.IsInputRedirected;
        string self = Process.GetCurrentProcess().MainModule.FileName;
        // Renamed to anything with "Uninstall" in it (RDR2-Coop-Uninstall.exe), it uninstalls; otherwise setup asks
        // (an installed game gets Enter: update, C: change, U: uninstall).
        if (Path.GetFileNameWithoutExtension(self).IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0
            && !args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
            args = args.Concat(new[] { "--uninstall" }).ToArray();
        if (!noElevate && !IsAdmin())
        {
            try
            {
                Process.Start(new ProcessStartInfo(self, string.Join(" ", args.Select(Quote))) { UseShellExecute = true, Verb = "runas" })?.Dispose();
                return 0;
            }
            catch (Win32Exception)
            {
                return Fail("The installer needs administrator rights for the game folder and the firewall rule. Run it again and click Yes.", noPause);
            }
        }
        string work = Path.Combine(Path.GetTempPath(), "rdr2-coop-installer-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            try { Console.Title = "RDR2 Co-op Community Fixes installer"; } catch (IOException) { }
            Console.WriteLine("RDR2 Co-op Community Fixes (unofficial) - single-file installer");
            Console.WriteLine("Carries " + Payload.Name + " (SHA-256 " + Payload.Sha256 + ").");
            using (var s = typeof(Installer).Assembly.GetManifestResourceStream("payload.zip"))
            {
                if (s == null) return Fail("This installer carries no package (a broken build).", noPause);
                string sha;
                using (var h = SHA256.Create()) sha = string.Concat(h.ComputeHash(s).Select(b => b.ToString("x2")));
                if (sha != Payload.Sha256) return Fail("The package inside this installer is damaged (SHA-256 " + sha + "). Download it again.", noPause);
                Console.WriteLine("Checked. Unpacking...");
                s.Position = 0;
                Directory.CreateDirectory(work);
                using (var zip = new ZipArchive(s, ZipArchiveMode.Read)) zip.ExtractToDirectory(work);
            }
            string setup = Directory.GetFiles(work, "RDR2-Coop-Setup.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (setup == null) return Fail("RDR2-Coop-Setup.exe isn't in the package (a broken build).", noPause);
            // Setup runs in this window, already as administrator (so it doesn't relaunch itself), and pauses at its end.
            using (var p = Process.Start(new ProcessStartInfo(setup, string.Join(" ", args.Select(Quote))) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setup) }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Exception e)
        {
            return Fail("The installer stopped: " + e.Message, noPause);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    static int Fail(string message, bool noPause)
    {
        var was = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine(message);
        Console.ForegroundColor = was;
        if (!noPause) { Console.Write("\nPress Enter to close."); Console.ReadLine(); }
        return 1;
    }

    static bool IsAdmin()
    {
        using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // Windows command-line quoting, so paths with spaces survive (as in Setup.cs).
    static string Quote(string s)
    {
        if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return s;
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in s)
        {
            if (c == '\\') { slashes++; continue; }
            b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            b.Append(c);
            slashes = 0;
        }
        b.Append('\\', slashes * 2).Append('"');
        return b.ToString();
    }
}
