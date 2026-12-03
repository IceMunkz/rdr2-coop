// RDR2 Co-op Community Fixes (unofficial): setup. Double-click RDR2-Coop-Setup.exe in the unpacked download.
// It does the whole install by itself and asks whether you host or join (and a host: over Tailscale or their own IP):
//  1. finds Red Dead Redemption 2: Steam libraries, Rockstar Games Launcher, Epic, Windows' list of installed programs,
//     then the usual game folders on every drive (you pick the folder only if all of that fails);
//  2. waits for the game to close, then backs up your story saves (Documents\Rockstar Games\Red Dead Redemption 2\Profiles);
//  3. installs ScriptHookRDR2 1.0.1491.17 if it's missing or older. Its author doesn't allow it to be bundled, so your
//     browser opens its official page; you click Download and setup picks the zip up from Downloads by itself, after
//     checking its SHA-256 against the exact file this build was tested with;
//  4. copies the co-op mod into the game folder (RDR2Coop.asi, RDR2Coop\) and removes Windows' "downloaded from the
//     internet" mark from those files only;
//  5. if none of your saves is past Chapter 1 (you can't join a friend from the snowy mountains), puts a Chapter 2
//     starter save into an EMPTY save slot (it never replaces a save);
//  6. Tailscale, so nobody sees your IP (a host can choose their own internet IP instead): installs it with winget,
//     and you sign in in your browser;
//  7. host: makes a room password and a Windows Firewall rule (RDR2.exe, UDP 27460) and gives you a join code to send;
//     join: asks for your host's join code;
//  8. offers to start the game.
// Run it again to update (your settings are kept), switch between host and join, or uninstall.
// Setup downloads nothing itself (winget fetches Tailscale only if you say yes) and sends nothing anywhere.
// Based on tools/WinSetup by BigCheeseThe3st. GPL-3.0, like the rest of the mod.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

static class Setup
{
    const string ShrPage = "https://www.dev-c.com/rdr2/scripthookrdr2/";
    const string ShrZipName = "ScriptHookRDR2_1.0.1491.17.zip";
    // Runs inside the game, so only the exact file this build was tested with is installed.
    const string ShrSha256 = "a3be69dcd33e6cffe316d7c17ee5c4f7fcedf0c7b7fa8cf68177398e6594c39f";
    static readonly Version ShrVersion = new Version(1, 0, 1491, 17);
    const string GameVersion = "1.0.1491.50";
    const int DefaultPort = 27460;
    const string FirewallRule = "RDR2 Co-op server";
    const string SteamRun = "steam://rungameid/1174180";
    const string TailscaleDownload = "https://tailscale.com/download/windows";
    const string TailscaleMachines = "https://login.tailscale.com/admin/machines";
    // Chapter 1's story missions, as a save's title names them: a save titled with one of these is still in the mountains.
    static readonly Regex Chapter1 = new Regex(@"^(\(Autosave\) )?(Outlaws from the West|Enter, Pursued by a Memory|Old Friends|Who the Hell is Leviticus Cornwall\?)");

    static readonly string Here = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Files = Path.Combine(Here, "files");
    static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "rdr2-coop-community");

    // Options, for scripted runs and tests; a double-click uses none of them.
    static string OptGame, OptProfiles, OptDownloads, OptName, OptJoin, OptNetwork;
    static bool OptHost, OptUninstall, OptKeep, OptNoElevate, OptNoFirewall, OptNoTailscale, OptNoPause, OptNoLaunch, OptFind, OptNoStarter, OptNoBackup, OptNoRegister;
    static string Self => Process.GetCurrentProcess().MainModule.FileName;
    // Where Windows' app list finds the uninstaller.
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RDR2CoopCommunityFixes";
    const string AppName = "RDR2 Co-op Community Fixes (unofficial)";

    const string Usage =
        "RDR2-Coop-Setup.exe [--host [--network tailscale|ip] | --join CODE | --keep | --uninstall] [--name NAME] [--game FOLDER]\n" +
        "  [--profiles FOLDER] [--downloads FOLDER] [--no-tailscale] [--no-firewall] [--no-starter-save] [--no-backup]\n" +
        "  [--no-register] [--no-launch] [--no-pause] [--no-elevate] [--find]\n" +
        "CODE is the host's join code: address:port/password (the port may be left out).";

    [STAThread]
    static int Main(string[] args)
    {
        bool pause = true;
        try
        {
            ParseArgs(args);
            // The copy listed in Windows' app list is called RDR2-Coop-Uninstall.exe: double-clicked, it uninstalls.
            if (Path.GetFileNameWithoutExtension(Self).IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0 && !OptHost && OptJoin == null)
                OptUninstall = true;
            pause = !OptNoPause && !Console.IsInputRedirected;
            if (!OptNoElevate && !OptFind && !IsAdmin())
            {
                // One Windows prompt: the game folder may be under Program Files, and the firewall rule needs it.
                if (Elevate(args)) { pause = false; return 0; }
                throw new Exception("setup needs administrator rights for the game folder and the firewall rule. Run it again and click Yes.");
            }
            try { Console.Title = "RDR2 Co-op Community Fixes setup"; } catch (IOException) { }
            string v = Path.Combine(Here, "VERSION.txt");
            White("RDR2 Co-op Community Fixes " + (File.Exists(v) ? File.ReadAllText(v).Trim() : "") + " (unofficial) - setup");
            Say("Story mode only. Never use mods in Red Dead Online (ScriptHookRDR2 closes the game if you try).");
            Say("Run this again any time to update, change your settings, or uninstall (U): uninstalling makes the game safe for Red Dead Online again.");
            if (!OptUninstall && !File.Exists(Path.Combine(Files, "RDR2Coop.asi")))
                throw new Exception("the 'files' folder isn't next to this program. Unpack the whole zip first (right-click it > Extract All), " +
                                    "then run RDR2-Coop-Setup.exe from the unpacked folder.");

            string game;
            try { game = FindGame(); }
            catch (Exception e) when (OptUninstall && OptGame != null)
            {
                // Uninstalling from Windows' app list after the game itself was removed: saves and the list entry only.
                Yellow("  " + e.Message + ". The game seems to be gone, so only your saves and the app-list entry are left to deal with.");
                PutSavesBack(null);
                if (!OptNoRegister) UnregisterUninstaller();
                return 0;
            }
            if (OptFind) { pause = false; return game == null ? 1 : 0; }
            WaitForGameToClose(game);

            string ini = Path.Combine(game, "scripts", "RDR2Coop.ini");
            var cur = ReadIni(ini);
            bool installed = File.Exists(Path.Combine(game, "RDR2Coop.asi"));
            bool hosts = Get(cur, "RunServer").StartsWith("y", StringComparison.OrdinalIgnoreCase);
            bool configured = installed && (hosts || Get(cur, "Server").Length > 0);

            if (OptUninstall) { Uninstall(game); return 0; }
            bool change = !configured || OptHost || OptJoin != null;
            // Installed already (set up or not): this same program updates, changes the settings, or uninstalls.
            if (installed && !OptKeep && !OptHost && OptJoin == null)
            {
                Step("Already installed");
                if (configured)
                    Say("  RDR2 Co-op is already installed here, set up to " + (hosts ? "HOST " + (HostsByIp(cur) ? "on your own IP" : "over Tailscale") : "JOIN " + Get(cur, "Server")) + ".");
                else Say("  RDR2 Co-op is already installed here, but not set up to host or join yet.");
                Say("  U uninstalls it: every file co-op added to the game goes (ScriptHookRDR2 too), your saves can go back");
                Say("  to how they were before co-op, and the game folder is checked so Red Dead Online is safe to play again.");
                char c = Choice(configured
                    ? "  Press Enter to update it and keep your settings, C to change them (host/join, Tailscale/your IP), or U to uninstall"
                    : "  Press Enter to set it up, or U to uninstall", configured ? "CU" : "U");
                if (c == 'U') { Uninstall(game); return 0; }
                if (configured) change = c == 'C';
            }

            // The one question, up front, so the rest can run by itself.
            bool host = hosts;
            string server = Get(cur, "Server"), password = Get(cur, "Password");
            int port = int.TryParse(Get(cur, "Port"), out int p) && p > 0 && p < 65536 ? p : DefaultPort;
            if (change)
            {
                Step("Host or join?");
                Say("  The HOST's story and missions are the shared ones; everyone else JOINS them.");
                if (OptHost) host = true;
                else if (OptJoin != null) host = false;
                else host = Choice("  Type H if you host, or J if you join a friend's game", "HJ", require: true) == 'H';
                if (host) { server = ""; password = NewPassword(); port = DefaultPort; }
                else AskJoinCode(ref server, ref port, ref password);
            }
            if (host && password.Length == 0) password = NewPassword();
            // A host's friends reach them over Tailscale or on the host's own internet IP: asked with the rest, kept on an update.
            bool viaIp = false;
            if (host)
            {
                if (OptNetwork != null) viaIp = OptNetwork == "ip";
                else if (OptNoTailscale) viaIp = true;
                else if (change) viaIp = AskHostNetwork();
                else viaIp = HostsByIp(cur);
            }

            BackUpSaves(installed ? "backup" : "before-coop");   // the first install's backup is what uninstalling can put back
            InstallScriptHook(game);
            InstallMod(game, ini);
            if (!OptNoRegister) RegisterUninstaller(game);
            bool starterPending = AddStarterSave();

            // Tailscale: a host who chose it (no "install it?" question: they just did), or a guest whose host is on a
            // Tailscale address (100.64.0.0/10).
            string tsIp = null;
            bool wantTs = host ? !viaIp : !OptNoTailscale && IsTailscaleAddress(server);
            if (wantTs) tsIp = SetUpTailscale(host);
            if (host && !viaIp && tsIp == null) Yellow("  Going on without Tailscale: your friends join your own internet IP instead.");
            if (!host && tsIp != null) CheckHostReachable(server);

            Step("Your settings");
            string name = PlayerName(cur);
            var values = new Dictionary<string, string> { { "Name", name }, { "Port", port.ToString() }, { "UpdateCheck", "No" }, { "Public", "No" } };
            if (host)
            {
                values["RunServer"] = "Yes"; values["PreferHost"] = "Yes"; values["Server"] = ""; values["Password"] = password;
                values["UPnP"] = tsIp != null ? "No" : "Yes";   // Tailscale: no router port opened
            }
            else
            {
                values["RunServer"] = "No"; values["PreferHost"] = "No"; values["Server"] = server; values["Password"] = password; values["UPnP"] = "No";
            }
            SetIni(ini, values);
            Ok("  Your name in the game: " + name + "   (change Name= in " + ini + ")");
            if (host && !OptNoFirewall) AllowThroughFirewall(game, port);

            Step("All set");
            if (host)
            {
                if (tsIp != null)
                {
                    string code = tsIp + ":" + port + "/" + password;
                    White("  Your join code (it's on your clipboard too):");
                    White("      " + code);
                    Say("  Send it to your friend privately: it has your room password in it.");
                    Say("  Your friend's PC must also reach yours on Tailscale: on Tailscale's Machines page, click ... next to");
                    Say("  this PC > Share..., and send them that link (or invite them to your tailnet). Machines page: " + TailscaleMachines);
                    ToClipboard(code);
                    if (change) OpenAsUser(TailscaleMachines);
                }
                else
                {
                    White("  Room password (it's on your clipboard too): " + password);
                    Say("  Your friends join your internet address, which the co-op menu shows (F10 twice) once your save is loaded.");
                    Say("  Their join code is that address followed by :" + port + "/" + password + "   (UPnP opens UDP " + port + " on your router.)");
                    ToClipboard(password);
                }
                Say("  Load your save first; your friends load theirs after you.");
            }
            else Say("  You join " + server + ":" + port + ". Wait until your host has loaded their save, then load yours: a subtitle says when you've joined.");
            if (starterPending)
                Yellow("  For the starter save: start RDR2 once (to the main menu), quit, and run this setup again (press Enter to keep your settings).");
            Say("  In the game: load a story save that is past Chapter 1, then press F10 twice for the co-op menu.");
            Say("  Everyone needs this same build. Problems: send scripts\\RDR2Coop.log from the game folder.");

            if (!OptNoLaunch && YesNo("  Start Red Dead Redemption 2 now?", true))
                OpenAsUser(game.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0 ? SteamRun : Path.Combine(game, "RDR2.exe"));
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine();
            Red("Setup stopped: " + e.Message);
            if (e is UnauthorizedAccessException) Red("Run RDR2-Coop-Setup.exe again and click Yes when Windows asks for administrator rights.");
            return 1;
        }
        finally
        {
            if (pause) { Console.Write("\nPress Enter to close."); Console.ReadLine(); }
        }
    }

    static void ParseArgs(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
        {
            string Next() => i + 1 < a.Length ? a[++i] : throw new ArgumentException(a[i] + " needs a value.\n" + Usage);
            switch (a[i].ToLowerInvariant())
            {
                case "--host": OptHost = true; break;
                case "--join": OptJoin = Next(); break;
                case "--keep": OptKeep = true; break;
                case "--uninstall": OptUninstall = true; break;
                case "--name": OptName = Next(); break;
                case "--game": OptGame = Next(); break;
                case "--profiles": OptProfiles = Next(); break;
                case "--downloads": OptDownloads = Next(); break;
                case "--no-tailscale": OptNoTailscale = true; break;
                case "--network":
                    OptNetwork = Next().ToLowerInvariant();
                    if (OptNetwork != "tailscale" && OptNetwork != "ip") throw new ArgumentException("--network is tailscale or ip.\n" + Usage);
                    break;
                case "--no-firewall": OptNoFirewall = true; break;
                case "--no-starter-save": OptNoStarter = true; break;
                case "--no-backup": OptNoBackup = true; break;
                case "--no-register": OptNoRegister = true; break;
                case "--no-launch": OptNoLaunch = true; break;
                case "--no-pause": OptNoPause = true; break;
                case "--no-elevate": OptNoElevate = true; break;
                case "--find": OptFind = true; break;
                default: throw new ArgumentException("unknown option " + a[i] + "\n" + Usage);
            }
        }
        if (OptHost && OptJoin != null) throw new ArgumentException("--host or --join, not both.");
    }

    // ------------------------------------------------------------ finding the game
    static string FindGame()
    {
        Step("Finding Red Dead Redemption 2");
        if (OptGame != null)
        {
            string g = Normal(OptGame);
            if (!IsGame(g)) throw new Exception("there's no RDR2.exe in " + g);
            Ok("  " + g);
            return g;
        }
        var games = Candidates().Where(d => !string.IsNullOrWhiteSpace(d)).Select(Normal).Where(IsGame)
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .OrderByDescending(g => File.Exists(Path.Combine(g, "RDR2Coop.asi")))       // the copy that has the mod
                                .ThenByDescending(g => File.GetLastWriteTimeUtc(Path.Combine(g, "RDR2.exe"))) // else the newest
                                .ToList();
        if (OptFind)
        {
            foreach (var g in games) Say("  " + g);
            if (games.Count == 0) Yellow("  not found");
            return games.FirstOrDefault();
        }
        if (games.Count == 0)
        {
            Yellow("  Couldn't find it by itself. Pick the folder that has RDR2.exe in it.");
            while (true)
            {
                string pick = PickFolder();
                if (pick == null) throw new Exception("no game folder picked.");
                pick = Normal(pick);
                if (IsGame(pick)) { games.Add(pick); break; }
                Yellow("  There's no RDR2.exe in " + pick + ". Try again.");
            }
        }
        Ok("  " + games[0]);
        foreach (var other in games.Skip(1)) Say("  (Also found " + other + ". To use that one: RDR2-Coop-Setup.exe --game \"" + other + "\")");
        string ver = "";
        try { ver = FileVersionInfo.GetVersionInfo(Path.Combine(games[0], "RDR2.exe")).FileVersion ?? ""; } catch (Exception) { }
        if (ver.Length > 0 && ver != GameVersion)
            Yellow("  Game version " + ver + ": the mod is made for " + GameVersion + ". It may still work; if it doesn't, that's why.");
        return games[0];
    }

    static bool IsGame(string d)
    {
        try { return File.Exists(Path.Combine(d, "RDR2.exe")); } catch (Exception) { return false; }
    }

    static string Normal(string p)
    {
        p = Path.GetFullPath(p.Trim().Trim('"'));
        return p.Length > 3 ? p.TrimEnd('\\') : p;
    }

    static readonly string[] UsualFolders =
    {
        @"SteamLibrary\steamapps\common\Red Dead Redemption 2", @"Steam\steamapps\common\Red Dead Redemption 2",
        @"Program Files (x86)\Steam\steamapps\common\Red Dead Redemption 2", @"Program Files\Steam\steamapps\common\Red Dead Redemption 2",
        @"Games\SteamLibrary\steamapps\common\Red Dead Redemption 2", @"Games\Steam\steamapps\common\Red Dead Redemption 2",
        @"Program Files\Rockstar Games\Red Dead Redemption 2", @"Rockstar Games\Red Dead Redemption 2", @"Games\Rockstar Games\Red Dead Redemption 2",
        @"Program Files\Epic Games\RedDeadRedemption2", @"Epic Games\RedDeadRedemption2", @"Games\Epic Games\RedDeadRedemption2",
        @"Games\Red Dead Redemption 2", @"Red Dead Redemption 2",
    };

    static List<string> Candidates()
    {
        var found = new List<string>();
        // Steam: every library in libraryfolders.vdf.
        foreach (var steam in SteamFolders())
        {
            found.Add(Path.Combine(steam, "steamapps", "common", "Red Dead Redemption 2"));
            try
            {
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        found.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps", "common", "Red Dead Redemption 2"));
            }
            catch (Exception) { }
        }
        // Rockstar Games Launcher.
        found.Add(Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Rockstar Games\Red Dead Redemption 2", "InstallFolder"));
        found.Add(Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\Rockstar Games\Red Dead Redemption 2", "InstallFolder"));
        // Windows' list of installed programs (Steam, Rockstar and Epic all add to it).
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        if (list != null)
                            foreach (var n in list.GetSubKeyNames())
                                using (var k = list.OpenSubKey(n))
                                    if (k != null && ((k.GetValue("DisplayName") as string) ?? "").IndexOf("Red Dead Redemption 2", StringComparison.OrdinalIgnoreCase) >= 0
                                        && k.GetValue("InstallLocation") is string loc && loc.Length > 0)
                                        found.Add(loc.Trim('"'));
                }
                catch (Exception) { }
        // Epic Games Launcher manifests.
        try
        {
            string epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (Directory.Exists(epic))
                foreach (var item in Directory.GetFiles(epic, "*.item"))
                {
                    string text = File.ReadAllText(item);
                    var m = Regex.Match(text, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success && text.IndexOf("Red Dead", StringComparison.OrdinalIgnoreCase) >= 0) found.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
        }
        catch (Exception) { }
        // The usual folders on every drive.
        foreach (var drive in DriveInfo.GetDrives())
        {
            try { if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue; } catch (Exception) { continue; }
            foreach (var rel in UsualFolders) found.Add(Path.Combine(drive.RootDirectory.FullName, rel));
        }
        return found;
    }

    static IEnumerable<string> SteamFolders() =>
        new[] { Reg(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"), Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                Reg(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath") }
            .Where(s => !string.IsNullOrEmpty(s) && Directory.Exists(s)).Select(s => s.Replace('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase);

    static string Reg(string key, string value)
    {
        try { return Registry.GetValue(key, value, null) as string; } catch (Exception) { return null; }
    }

    static string PickFolder()
    {
        if (Console.IsInputRedirected) { string l = Console.ReadLine(); return string.IsNullOrWhiteSpace(l) ? null : l; }
        using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Pick the Red Dead Redemption 2 folder (the one with RDR2.exe in it)", ShowNewFolderButton = false })
            return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? d.SelectedPath : null;
    }

    static void WaitForGameToClose(string game)
    {
        if (!GameRunning(game)) return;
        Yellow("  Red Dead Redemption 2 is running. Save and quit it: setup carries on by itself once it has closed.");
        while (GameRunning(game)) Thread.Sleep(1000);
        Thread.Sleep(3000);   // let it finish writing its files
        Ok("  It has closed.");
    }

    // An RDR2.exe running from this game folder (one whose path can't be read counts as this one, to be safe).
    static bool GameRunning(string game)
    {
        string exe = Path.Combine(game, "RDR2.exe");
        bool running = false;
        foreach (var p in Process.GetProcessesByName("RDR2"))
        {
            try { if (string.Equals(Path.GetFullPath(p.MainModule.FileName), exe, StringComparison.OrdinalIgnoreCase)) running = true; }
            catch (Exception) { running = true; }
            finally { p.Dispose(); }
        }
        return running;
    }

    // ------------------------------------------------------------ saves
    static string ProfilesDir => OptProfiles ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rockstar Games", "Red Dead Redemption 2", "Profiles");

    // kind: "before-coop" (the first install's copy, which uninstalling offers to put back), "backup" (any later run)
    // or "before-restore" (the saves an uninstall replaced). Saved next to Profiles as Profiles-<kind>-<date>.
    static void BackUpSaves(string kind)
    {
        if (OptNoBackup) return;
        Step("Backing up your saves");
        string profiles = ProfilesDir.TrimEnd('\\');
        if (!Directory.Exists(profiles)) { Say("  No saves yet (the game makes that folder the first time it runs): nothing to back up."); return; }
        string bak = NewBackupPath(kind);
        CopyDir(profiles, bak);
        Ok("  Copied to " + bak);
    }

    static string NewBackupPath(string kind)
    {
        string bak = ProfilesDir.TrimEnd('\\') + "-" + kind + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string first = bak;
        for (int n = 2; Directory.Exists(bak); n++) bak = first + "-" + n;
        return bak;
    }

    sealed class SaveBackup { public string Path, Kind; public DateTime When; }

    // The save backups setup (and the earlier PowerShell installer) made, oldest first.
    static List<SaveBackup> SaveBackups()
    {
        var list = new List<SaveBackup>();
        string profiles = ProfilesDir.TrimEnd('\\'), parent = Path.GetDirectoryName(profiles), name = Path.GetFileName(profiles);
        if (parent == null || !Directory.Exists(parent)) return list;
        var re = new Regex("^" + Regex.Escape(name) + @"-(before-coop|backup|before-restore)-(\d{8}-\d{6})(?:-\d+)?$", RegexOptions.IgnoreCase);
        foreach (var d in Directory.GetDirectories(parent))
        {
            var m = re.Match(Path.GetFileName(d));
            if (!m.Success) continue;
            DateTime.TryParseExact(m.Groups[2].Value, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                                   System.Globalization.DateTimeStyles.None, out DateTime when);
            list.Add(new SaveBackup { Path = d, Kind = m.Groups[1].Value.ToLowerInvariant(), When = when });
        }
        return list.OrderBy(b => b.When).ThenBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static List<FileInfo> SaveFiles(string profiles) =>
        Directory.Exists(profiles)
            ? new DirectoryInfo(profiles).GetDirectories().SelectMany(d => d.GetFiles("SRDR3*")).ToList()
            : new List<FileInfo>();

    // "3 saves, newest: Eastward Bound (7.2%) - 12/01/22 14:56:52"
    static string DescribeSaves(string profiles)
    {
        var saves = SaveFiles(profiles);
        if (saves.Count == 0) return "no saves";
        string t = SaveTitle(saves.OrderByDescending(f => f.LastWriteTimeUtc).First().FullName);
        return saves.Count + (saves.Count == 1 ? " save" : " saves") + (t.Length > 0 ? ", newest: " + t : "");
    }

    // The starter save goes into the profile the game used last, in the first empty manual slot. True if it's
    // still to do because the game hasn't made a profile folder yet.
    static bool AddStarterSave()
    {
        string starter = Path.Combine(Files, "starter-save", "SRDR30000");
        if (OptNoStarter || !File.Exists(starter)) return false;
        Step("A save past Chapter 1");
        DirectoryInfo active = null;
        if (Directory.Exists(ProfilesDir))
            active = new DirectoryInfo(ProfilesDir).GetDirectories().Where(d => Regex.IsMatch(d.Name, "^[0-9A-Fa-f]{8}$"))
                         .OrderByDescending(d => d.GetFiles().Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max())
                         .FirstOrDefault();
        if (active == null)
        {
            Yellow("  RDR2 hasn't made your profile folder yet, so there's nowhere to put the starter save.");
            return true;
        }
        var titles = active.GetFiles().Where(f => Regex.IsMatch(f.Name, @"^SRDR3\d{4}$")).Select(f => SaveTitle(f.FullName)).Where(t => t.Length > 0).ToList();
        if (titles.Any(t => !Chapter1.IsMatch(t))) { Ok("  You already have a save past Chapter 1, so none is added."); return false; }
        string slot = Enumerable.Range(0, 15).Select(i => "SRDR3" + i.ToString("D4")).FirstOrDefault(s => !File.Exists(Path.Combine(active.FullName, s)));
        if (slot == null) { Yellow("  None of your saves is past Chapter 1, and all 15 save slots are used: free one and run setup again."); return false; }
        string to = Path.Combine(active.FullName, slot);
        File.Copy(starter, to);
        Unblock(to);
        Ok("  None of your saves was past Chapter 1 (the snowy mountains), and you can't join a friend from there,");
        Ok("  so a starter save at the start of Chapter 2 was added as " + slot + " (an empty slot; your saves are as they were).");
        Ok("  In the game: Story > Load Game > \"Eastward Bound (7.2%)\".");
        Say("  (Save by HolkHugar88, Nexus Mods mod 1822, shared with permission: see files\\starter-save\\CREDITS.txt.)");
        return false;
    }

    // A save's title as the game's Load menu shows it ("Eastward Bound (7.2%) - 12/01/22 14:56:52"): UTF-16 text after a
    // 4-byte header. Empty if it doesn't look like one.
    static string SaveTitle(string path)
    {
        try
        {
            var b = new byte[512];
            int n;
            using (var f = File.OpenRead(path)) n = f.Read(b, 0, b.Length);
            if (n < 8) return "";
            return Regex.Match(Encoding.Unicode.GetString(b, 4, (n - 4) & ~1), @"^[\x20-\x7E]{3,}").Value;
        }
        catch (Exception) { return ""; }
    }

    // ------------------------------------------------------------ ScriptHookRDR2
    static void InstallScriptHook(string game)
    {
        Step("ScriptHookRDR2 (the mod loader)");
        string shr = Path.Combine(game, "ScriptHookRDR2.dll"), din = Path.Combine(game, "dinput8.dll");
        Version have = FileVer(shr);
        if (have != null && File.Exists(din) && have >= ShrVersion) { Ok("  Already installed (" + have + ")."); return; }
        if (have != null) Say("  Yours is " + have + "; this mod needs " + ShrVersion + ".");

        var rejected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string zip = FindShrZip(rejected);
        if (zip == null)
        {
            Say("  Its author doesn't allow it to be bundled, so it comes from their site (it's free):");
            Say("    1. Your browser opens " + ShrPage);
            Say("    2. Click Download. Setup picks the zip up from your Downloads folder by itself.");
            Say("  (Saved it somewhere else? Drag the zip into this window and press Enter.)");
            OpenAsUser(ShrPage);
            bool got = WaitFor(() => (zip = FindShrZip(rejected)) != null, 1500, line =>
            {
                string path = line.Trim().Trim('"');
                if (File.Exists(path) && Sha256(path) == ShrSha256) { zip = path; return true; }
                Yellow("  That isn't " + ShrZipName + " (or its checksum doesn't match). Try again, or keep waiting for the download.");
                return false;
            });
            if (!got) throw new Exception("ScriptHookRDR2 wasn't downloaded. Run setup again when you have it.");
        }
        Ok("  Found " + zip + " (SHA-256 checked: it's the exact file this build was tested with).");
        Directory.CreateDirectory(Cache);
        string cached = Path.Combine(Cache, ShrZipName);
        if (!string.Equals(Path.GetFullPath(zip), cached, StringComparison.OrdinalIgnoreCase)) File.Copy(zip, cached, true);   // for next time
        using (var z = ZipFile.OpenRead(cached))
            foreach (var name in new[] { "ScriptHookRDR2.dll", "dinput8.dll" })
            {
                var e = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals("bin/" + name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new Exception(name + " isn't in the ScriptHookRDR2 zip.");
                string dst = Path.Combine(game, name);
                if (File.Exists(dst) && !File.Exists(dst + ".before-coop")) File.Copy(dst, dst + ".before-coop");   // another mod's copy: kept
                e.ExtractToFile(dst, true);
            }
        Ok("  Installed dinput8.dll and ScriptHookRDR2.dll " + ShrVersion + " (not its sample trainer).");
    }

    // The tested ScriptHookRDR2 zip from setup's cache, setup's folder or Downloads (whatever the browser named it).
    static string FindShrZip(HashSet<string> rejected)
    {
        var places = new List<string>();
        string cached = Path.Combine(Cache, ShrZipName);
        if (File.Exists(cached)) places.Add(cached);
        foreach (var dir in new[] { Here, Downloads() })
            try
            {
                if (Directory.Exists(dir))
                    places.AddRange(new DirectoryInfo(dir).GetFiles("*.zip").Where(f => f.Name.IndexOf("ScriptHook", StringComparison.OrdinalIgnoreCase) >= 0)
                                                           .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName));
            }
            catch (Exception) { }
        foreach (var f in places)
        {
            string key = f + "|" + SafeLength(f) + "|" + File.GetLastWriteTimeUtc(f).Ticks;
            if (rejected.Contains(key)) continue;
            string h;
            try { h = Sha256(f); } catch (IOException) { continue; }   // still being written
            if (h == ShrSha256) return f;
            rejected.Add(key);
            Yellow("  " + f + " isn't the tested ScriptHookRDR2 " + ShrVersion + " (SHA-256 " + h.Substring(0, 16) + "...): not used.");
        }
        return null;
    }

    static long SafeLength(string f)
    {
        try { return new FileInfo(f).Length; } catch (Exception) { return -1; }
    }

    static Version FileVer(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var i = FileVersionInfo.GetVersionInfo(path);
            return new Version(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart, i.FilePrivatePart);
        }
        catch (Exception) { return null; }
    }

    // ------------------------------------------------------------ the mod
    static void InstallMod(string game, string ini)
    {
        Step("Installing the co-op mod");
        string scripts = Path.Combine(game, "scripts");
        Directory.CreateDirectory(scripts);
        string old = Path.Combine(scripts, "RDR2Coop.dll");
        if (File.Exists(old)) { MoveOver(old, old + ".old"); Say("  An older copy (scripts\\RDR2Coop.dll) was renamed to .old: two copies would fight."); }
        string shdn = Path.Combine(game, "ScriptHookRDRDotNet.asi");
        if (File.Exists(shdn)) { MoveOver(shdn, shdn + ".off"); Say("  ScriptHookRDRDotNet.asi switched off (.off): the co-op loader runs your scripts mods itself."); }
        string folder = Path.Combine(game, "RDR2Coop");
        ClearKeepingBackup(folder);   // a clean copy, so an older runtime doesn't pile up beside the new one
        CopyDir(Path.Combine(Files, "RDR2Coop"), folder);
        File.Copy(Path.Combine(Files, "RDR2Coop.asi"), Path.Combine(game, "RDR2Coop.asi"), true);
        Unblock(Path.Combine(game, "RDR2Coop.asi"));
        foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) Unblock(f);
        if (!File.Exists(ini)) { File.Copy(Path.Combine(Files, "scripts", "RDR2Coop.ini"), ini); Unblock(ini); }
        Ok("  RDR2Coop.asi and the RDR2Coop folder are in the game folder.");
    }

    // Empties the mod's folder except backup\ (a guest's own story checkpoint and save backups live there).
    static void ClearKeepingBackup(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var d in Directory.GetDirectories(folder))
            if (!string.Equals(Path.GetFileName(d), "backup", StringComparison.OrdinalIgnoreCase)) Directory.Delete(d, true);
        foreach (var f in Directory.GetFiles(folder)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
    }

    // ------------------------------------------------------------ host and join
    static void AskJoinCode(ref string server, ref int port, ref string password)
    {
        string code = OptJoin;
        while (true)
        {
            if (code == null)
            {
                Say("  Your host's setup gave them a join code that looks like 100.101.102.103:27460/Ab3dE7fG9hJ2kL4m");
                code = Ask("  Paste it here (right-click pastes)", "");
            }
            var m = Regex.Match(code.Trim(), @"^([A-Za-z0-9.\-]+)(?::(\d{1,5}))?(?:/(\S+))?$");
            if (m.Success)
            {
                server = m.Groups[1].Value;
                port = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int p) && p > 0 && p < 65536 ? p : DefaultPort;
                password = m.Groups[3].Success ? m.Groups[3].Value : "";
                while (password.Length == 0)
                {
                    if (OptJoin != null) throw new Exception("the join code has no password after the /.");
                    password = Ask("  And the room password", "");
                }
                Ok("  Joining " + server + ":" + port + ".");
                return;
            }
            if (OptJoin != null) throw new Exception("that isn't a join code: " + code);
            Yellow("  That doesn't look like a join code. Ask your host to copy it from their setup window again.");
            code = null;
        }
    }

    static string NewPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";   // no look-alikes (0/O, 1/l/I)
        var b = new byte[16];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        return new string(b.Select(x => chars[x % chars.Length]).ToArray());
    }

    static string PlayerName(Dictionary<string, string> cur)
    {
        string n = OptName ?? Get(cur, "Name");
        if (n.Length == 0 || n == "Player") n = SteamName() ?? Environment.UserName;
        n = Regex.Replace(n, @"[\r\n=\[\];]", "").Trim();
        return n.Length == 0 ? "Player" : n.Length > 24 ? n.Substring(0, 24) : n;
    }

    // The Steam name of whoever signed in to Steam last on this PC (read from Steam's own loginusers.vdf).
    static string SteamName()
    {
        foreach (var steam in SteamFolders())
            try
            {
                string vdf = Path.Combine(steam, "config", "loginusers.vdf");
                if (!File.Exists(vdf)) continue;
                var users = Regex.Matches(File.ReadAllText(vdf), "\"\\d{17}\"\\s*\\{([^}]*)\\}").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
                string u = users.FirstOrDefault(b => Regex.IsMatch(b, "\"MostRecent\"\\s+\"1\"")) ?? users.FirstOrDefault();
                var name = u == null ? null : Regex.Match(u, "\"PersonaName\"\\s+\"([^\"]+)\"");
                if (name != null && name.Success) return name.Groups[1].Value;
            }
            catch (Exception) { }
        return null;
    }

    // The game's own server: let RDR2.exe receive on the co-op port (otherwise Windows asks the first time, and that
    // prompt hides behind the game).
    static void AllowThroughFirewall(string game, int port)
    {
        Step("Windows Firewall");
        Netsh("advfirewall firewall delete rule name=\"" + FirewallRule + "\"");
        bool ok = Netsh("advfirewall firewall add rule name=\"" + FirewallRule + "\" dir=in action=allow protocol=UDP localport=" + port +
                        " program=\"" + Path.Combine(game, "RDR2.exe") + "\" profile=any");
        if (ok) Ok("  Added a rule so friends can reach RDR2.exe on UDP " + port + " (only that program, only that port).");
        else Yellow("  Couldn't add the rule: click Allow when Windows asks the first time you host.");
    }

    static bool Netsh(string args) => Run("netsh", args, 20000, out _) == 0;

    // ------------------------------------------------------------ Tailscale
    static bool IsTailscaleAddress(string a)
    {
        var m = Regex.Match(a ?? "", @"^100\.(\d{1,3})\.\d{1,3}\.\d{1,3}$");
        return m.Success && int.Parse(m.Groups[1].Value) >= 64 && int.Parse(m.Groups[1].Value) <= 127;
    }

    static string TailscaleExe()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"C:\Program Files" })
        {
            string p = Path.Combine(root, "Tailscale", "tailscale.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    static string TailscaleIp(string exe)
    {
        if (exe == null || Run(exe, "ip -4", 10000, out string output) != 0) return null;
        var m = Regex.Match(output, @"\b100\.\d{1,3}\.\d{1,3}\.\d{1,3}\b");
        return m.Success ? m.Value : null;
    }

    // Asked of a host when setting up: true = friends join the host's own internet IP, false = over Tailscale.
    static bool AskHostNetwork()
    {
        Step("How will your friends reach your game?");
        Say("  T = Tailscale (suggested): your IP isn't shown to anyone and there's no router setup, but each friend");
        Say("      installs Tailscale too (free; setup does it for them).");
        Say("  I = your own internet IP: friends install nothing. Your router opens UDP " + DefaultPort + " by itself (UPnP),");
        Say("      and the friends you give the join code to can see your IP (roughly your town and your internet provider).");
        bool ip = Choice("  Type T or I (Enter = T)", "TI") == 'I';
        Ok(ip ? "  Your own IP." : "  Tailscale.");
        return ip;
    }

    // A host's settings that use the host's own IP: UPnP on (setup turns it off for Tailscale).
    static bool HostsByIp(Dictionary<string, string> cur) => Get(cur, "UPnP").StartsWith("y", StringComparison.OrdinalIgnoreCase);

    // Returns this PC's Tailscale address, or null to go without Tailscale.
    static string SetUpTailscale(bool host)
    {
        Step("Tailscale (a private link between your PCs: nobody sees your IP, no router setup)");
        string exe = TailscaleExe();
        if (exe == null)
        {
            if (!host)
            {
                Say("  It isn't installed, and your host's address is a Tailscale one, so you need it.");
                if (!YesNo("  Install Tailscale now? It's free; you sign in with Google, Microsoft, GitHub or Apple", true)) return null;
            }
            Say("  Installing with winget (Windows' app installer), which accepts Tailscale's terms for you...");
            int code = RunVisible("winget", "install --id Tailscale.Tailscale --exact --source winget --silent --accept-package-agreements --accept-source-agreements");
            exe = TailscaleExe();
            if (exe == null)
            {
                Yellow("  winget couldn't install it" + (code == -1 ? " (winget isn't on this PC)" : "") + ". Install it from the page that opens:");
                Say("  setup carries on by itself once Tailscale is installed (Esc goes on without it).");
                OpenAsUser(TailscaleDownload);
                if (!WaitFor(() => TailscaleExe() != null, 2000)) return null;
                exe = TailscaleExe();
            }
            Ok("  Tailscale is installed.");
        }
        string ip = TailscaleIp(exe);
        if (ip == null)
        {
            Say("  Sign in to Tailscale in the browser window that opens" + (host ? "" : " (with the account your host shared their PC with, or any account if they'll share it with you)") + ".");
            Say("  Setup carries on by itself once you're in (Esc goes on without Tailscale).");
            string gui = Path.Combine(Path.GetDirectoryName(exe), "tailscale-ipn.exe");
            if (File.Exists(gui) && Process.GetProcessesByName("tailscale-ipn").Length == 0) OpenAsUser(gui);
            var login = StartLogin(exe);
            bool ok = WaitFor(() => (ip = TailscaleIp(exe)) != null, 3000);
            try { if (login != null && !login.HasExited) login.Kill(); } catch (Exception) { }
            if (!ok) return null;
        }
        Ok("  This PC's Tailscale address: " + ip);
        return ip;
    }

    // "tailscale login" prints a sign-in link; it's opened in the browser.
    static Process StartLogin(string exe)
    {
        try
        {
            var p = new Process { StartInfo = new ProcessStartInfo(exe, "login") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
            int opened = 0;
            DataReceivedEventHandler seen = (s, e) =>
            {
                var m = Regex.Match(e.Data ?? "", @"https://login\.tailscale\.com/\S+");
                if (m.Success && Interlocked.Exchange(ref opened, 1) == 0) OpenAsUser(m.Value);
            };
            p.OutputDataReceived += seen; p.ErrorDataReceived += seen;
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            return p;
        }
        catch (Exception) { return null; }
    }

    static void CheckHostReachable(string server)
    {
        string exe = TailscaleExe();
        if (exe == null) return;
        Say("  Checking that your PC can reach your host's PC on Tailscale...");
        Run(exe, "ping --c 2 --timeout 5s " + server, 20000, out string output);
        if (output.IndexOf("pong", StringComparison.OrdinalIgnoreCase) >= 0) Ok("  It can.");
        else Yellow("  Not yet. Open the Share link your host sent you and accept it (signed in to the same Tailscale account as here). The game connects once you can reach them.");
    }

    // ------------------------------------------------------------ uninstall
    static void Uninstall(string game)
    {
        PutSavesBack(game);
        Step("Uninstalling RDR2 Co-op");
        string scripts = Path.Combine(game, "scripts");
        string asi = Path.Combine(game, "RDR2Coop.asi");
        if (File.Exists(asi)) { File.Delete(asi); Say("  removed RDR2Coop.asi"); }
        string folder = Path.Combine(game, "RDR2Coop");
        ClearKeepingBackup(folder);
        if (Directory.Exists(Path.Combine(folder, "backup"))) Say("  removed the mod from RDR2Coop\\ (RDR2Coop\\backup is kept: it holds your own story's checkpoint from co-op sessions)");
        else if (Directory.Exists(folder)) { Directory.Delete(folder, true); Say("  removed RDR2Coop\\"); }
        foreach (var f in new[] { "RDR2Coop.log", "RDR2Coop.Host.log", "RDR2Coop.Core.log" })
            if (File.Exists(Path.Combine(scripts, f))) File.Delete(Path.Combine(scripts, f));
        string ini = Path.Combine(scripts, "RDR2Coop.ini");
        if (File.Exists(ini) && YesNo("  Also remove your co-op settings (scripts\\RDR2Coop.ini)?", false)) { File.Delete(ini); Say("  removed scripts\\RDR2Coop.ini"); }
        // ScriptHookRDR2 goes too unless the player keeps it for other story-mode mods: Red Dead Online must never see it.
        if (File.Exists(Path.Combine(game, "ScriptHookRDR2.dll")) || File.Exists(Path.Combine(game, "dinput8.dll")))
        {
            Say("  ScriptHookRDR2 (dinput8.dll and ScriptHookRDR2.dll) loads mods into the game. Removing it makes the game");
            Say("  safe for Red Dead Online again; keep it only if you use other story-mode mods.");
            // Other mods it loads (Lenny's Mod Loader's vfs.asi, Head Bleed V2...): named, and kept unless the player says so.
            var others = Directory.GetFiles(game, "*.asi").Select(Path.GetFileName)
                .Where(n => !n.Equals("RDR2Coop.asi", StringComparison.OrdinalIgnoreCase)).Select(Labelled).ToList();
            if (others.Count > 0) Yellow("  Other mods here load through it and stop working without it: " + string.Join(", ", others) + ".");
            if (YesNo("  Remove ScriptHookRDR2?", others.Count == 0))
                foreach (var f in new[] { "dinput8.dll", "ScriptHookRDR2.dll" })
                {
                    string t = Path.Combine(game, f);
                    if (File.Exists(t)) { File.Delete(t); Say("  removed " + f); }
                    // Another mod's copy from before co-op stays aside (.before-coop): putting it back would load mods again.
                    if (File.Exists(t + ".before-coop")) Say("  " + f + ".before-coop (another mod's copy from before co-op) is left as it is, switched off");
                }
        }
        string shdn = Path.Combine(game, "ScriptHookRDRDotNet.asi");
        if (File.Exists(shdn + ".off") && !File.Exists(shdn)) Say("  ScriptHookRDRDotNet.asi (another mod loader) stays switched off (ScriptHookRDRDotNet.asi.off)");
        if (!OptNoFirewall && Netsh("advfirewall firewall delete rule name=\"" + FirewallRule + "\"")) Say("  removed the firewall rule");
        if (!OptNoRegister) UnregisterUninstaller();
        CheckOnlineSafe(game);
        Ok("  Done. Your save backups are kept (Documents\\Rockstar Games\\Red Dead Redemption 2\\Profiles-*): delete them yourself");
        Ok("  once you're happy. Tailscale stays installed (remove it in Windows Settings > Apps if you like).");
    }

    // After uninstalling: anything left in the game folder that loads code into the game (ours or another mod's).
    // Red Dead Online is only safe with none of it; the list says what to remove. Only listed: setup never moves or
    // deletes another mod's files (Lenny's Mod Loader and its lml\ folder, Head Bleed V2 and HeadBleedFiles\...).
    static void CheckOnlineSafe(string game)
    {
        Step("Red Dead Online check");
        var left = new List<string>();
        foreach (var name in new[] { "dinput8.dll", "ScriptHookRDR2.dll", "version.dll", "winmm.dll", "RDR2Coop.asi", "ScriptHookRDRDotNet.asi",
                                     "ModManager.Core.dll", "ModManager.NativeInterop.dll" })
            if (File.Exists(Path.Combine(game, name))) left.Add(name);
        foreach (var f in Directory.GetFiles(game, "*.asi")) if (!left.Contains(Path.GetFileName(f))) left.Add(Path.GetFileName(f));
        foreach (var dir in new[] { "lml", "RDR2Coop" })
            if (Directory.Exists(Path.Combine(game, dir)) && Directory.EnumerateFiles(Path.Combine(game, dir), "*.dll", SearchOption.AllDirectories).Any())
                left.Add(dir + "\\ (has .dll files)");
        string scripts = Path.Combine(game, "scripts");
        if (Directory.Exists(scripts) && Directory.EnumerateFiles(scripts, "*.dll", SearchOption.AllDirectories).Any()) left.Add("scripts\\ (has .dll files)");
        // Other mods' data, harmless without a loader: named so nobody wonders, and left where they are.
        var data = new List<string>();
        if (Directory.Exists(Path.Combine(game, "lml")) && !left.Contains("lml\\ (has .dll files)")) data.Add("lml\\ (Lenny's Mod Loader's mods: only loaded by its vfs.asi)");
        if (Directory.Exists(Path.Combine(game, "HeadBleedFiles"))) data.Add("HeadBleedFiles\\ (Head Bleed V2's settings: only read by HeadBleedV2.asi)");
        if (left.Count == 0)
        {
            Ok("  No mod loaders or mod files are left in the game folder: Red Dead Online is safe to play again.");
            foreach (var d in data) Say("  Left as it is: " + Path.Combine(game, d));
            return;
        }
        Yellow("  These still load mods into the game (another mod's, or ones you chose to keep). Setup leaves them alone:");
        foreach (var l in left) Yellow("    " + Path.Combine(game, Labelled(l)));
        foreach (var d in data) Say("    " + Path.Combine(game, d));
        Yellow("  Move them out of the game folder before you play Red Dead Online: mods aren't allowed there.");
    }

    // A game-folder file with the mod it belongs to, when it's one we know by name (what each mod installs: their pages).
    static string Labelled(string name)
    {
        string n = name.ToLowerInvariant();
        string what = n == "vfs.asi" || n.StartsWith("modmanager.") ? "Lenny's Mod Loader"
            : n.StartsWith("headbleedv2") && n.EndsWith(".asi") ? "Head Bleed V2"
            : n.StartsWith("peddamageoverhaul") ? "Ped Damage Overhaul"
            : n == "scripthookrdrdotnet.asi" ? "ScriptHookRDR2DotNet"
            : n == "rdr2coop.asi" ? "RDR2 Co-op"
            : n == "dinput8.dll" ? "the .asi loader, ScriptHookRDR2's or another's"
            : n == "scripthookrdr2.dll" ? "ScriptHookRDR2" : null;
        return what == null ? name : name + " (" + what + ")";
    }

    // ------------------------------------------------------------ putting saves back
    static void PutSavesBack(string game)
    {
        Step("Your saves");
        if (game != null) FinishGuestSession(game);
        var backups = SaveBackups();
        if (backups.Count == 0) { Say("  Setup made no backup of your saves here, so they stay as they are."); return; }
        // Suggested: the copy made when co-op was first installed (the newest such, after an uninstall and reinstall),
        // else the oldest backup there is.
        var suggested = backups.LastOrDefault(b => b.Kind == "before-coop") ?? backups.FirstOrDefault(b => b.Kind == "backup") ?? backups[0];
        // Every setup run adds one, so only the suggested one and the 9 newest are listed.
        backups = backups.Where(b => b == suggested || backups.IndexOf(b) >= backups.Count - 9).ToList();
        Say("  Your saves now: " + DescribeSaves(ProfilesDir));
        Say("  Backups setup made:");
        for (int i = 0; i < backups.Count; i++)
        {
            var b = backups[i];
            string kind = b.Kind == "before-coop" ? "before co-op was installed" : b.Kind == "before-restore" ? "before an earlier put-back" : "when setup ran";
            Say("    " + (i + 1) + ". " + (b.When == default ? Path.GetFileName(b.Path) : b.When.ToString("d MMM yyyy HH:mm")) + ", " + kind + ": " + DescribeSaves(b.Path)
                + (b == suggested ? "   <- suggested" : ""));
        }
        Say("  Press Enter to keep your saves as they are now (your progress from co-op stays),");
        Say("  R to put back backup " + (backups.IndexOf(suggested) + 1) + (suggested.Kind == "before-coop" ? " (your saves from before co-op)" : " (the oldest)") + ", or a backup's number.");
        SaveBackup pick = null;
        while (true)
        {
            string a = Ask("  Your saves", "").Trim();
            if (a.Length == 0) { Say("  Kept as they are."); return; }
            if (a.Equals("R", StringComparison.OrdinalIgnoreCase)) { pick = suggested; break; }
            if (int.TryParse(a, out int n) && n >= 1 && n <= backups.Count) { pick = backups[n - 1]; break; }
            Yellow("  Enter, R or a number from the list, please.");
        }
        RestoreSaves(pick.Path);
    }

    // Replaces the save files (SRDR3...) in each profile folder with the backup's. Only save files: the game's other
    // files in there are left alone, and so is a profile the backup doesn't have. The saves it replaces are backed up first.
    static void RestoreSaves(string backup)
    {
        string profiles = ProfilesDir.TrimEnd('\\');
        if (Directory.Exists(profiles))
        {
            string safe = NewBackupPath("before-restore");
            CopyDir(profiles, safe);
            Say("  Your saves as they were a moment ago are in " + safe);
        }
        int put = 0;
        foreach (var from in Directory.GetDirectories(backup))
        {
            string to = Path.Combine(profiles, Path.GetFileName(from));
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(to, "SRDR3*")) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
            foreach (var f in Directory.GetFiles(from, "SRDR3*")) { File.Copy(f, Path.Combine(to, Path.GetFileName(f))); put++; }
        }
        Ok("  Put back " + put + (put == 1 ? " save" : " saves") + " from " + backup + ". Now: " + DescribeSaves(profiles));
        Say("  If the Rockstar Games Launcher or Steam asks about a save conflict next time you play, pick the saves");
        Say("  on this PC (local), or it may bring the replaced ones back from the cloud.");
    }

    // A guest's co-op session that never ended (the game crashed or was closed while joined) leaves the host's world in
    // the guest's save slots until the mod's next start puts their own saves back. With the mod going, that's done now,
    // by the mod's own code (src/Net/SaveGuard.cs): nothing is deleted, the host's saves are moved aside in RDR2Coop\backup.
    static void FinishGuestSession(string game)
    {
        string was = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = game;   // the mod keeps the backup path relative to the game folder
            string root = Path.Combine("RDR2Coop", "backup");
            var guard = RDR2Coop.Net.SaveGuard.Pending(root);
            if (guard == null) return;
            Say("  Your last co-op session as a guest didn't end properly, so your own saves are put back first:");
            var done = guard.End(root);
            foreach (var line in done) Say("    " + line);
            if (done.Count == 0) Say("    (nothing needed changing)");
        }
        catch (Exception e) { Yellow("  Couldn't check the last co-op session (" + e.Message + "). Your own saves are in RDR2Coop\\backup\\saves-*."); }
        finally { Environment.CurrentDirectory = was; }
    }

    // ------------------------------------------------------------ Windows' app list
    // A copy of setup goes to %LOCALAPPDATA%\rdr2-coop-community\RDR2-Coop-Uninstall.exe and is listed in Settings > Apps,
    // so uninstalling doesn't need the download kept.
    static void RegisterUninstaller(string game)
    {
        try
        {
            Directory.CreateDirectory(Cache);
            string exe = Path.Combine(Cache, "RDR2-Coop-Uninstall.exe");
            if (!string.Equals(Path.GetFullPath(Self), exe, StringComparison.OrdinalIgnoreCase)) File.Copy(Self, exe, true);
            string v = Path.Combine(Here, "VERSION.txt");
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", File.Exists(v) ? File.ReadAllText(v).Trim() : "");
                k.SetValue("Publisher", "RDR2 Co-op community build");
                k.SetValue("DisplayIcon", Path.Combine(game, "RDR2.exe"));
                k.SetValue("InstallLocation", game);
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall --game \"" + game + "\"");
                k.SetValue("URLInfoAbout", "https://github.com/IceMunkz/rdr2-coop");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            Ok("  Listed in Windows Settings > Apps as \"" + AppName + "\": uninstall it there when you're done.");
        }
        catch (Exception e) { Yellow("  Couldn't add it to Windows' app list (" + e.Message + "). To uninstall, run this setup and type U."); }
    }

    static void UnregisterUninstaller()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch (Exception) { }
        if (!Directory.Exists(Cache)) return;
        if (Path.GetFullPath(Self).StartsWith(Cache + "\\", StringComparison.OrdinalIgnoreCase))
        {
            // This program is the copy in there: a hidden command removes the folder once it has closed (tries for 4 minutes).
            string c = "/c for /l %i in (1,1,120) do @(ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + Cache + "\" 2>nul & if not exist \"" + Cache + "\" exit)";
            try { Process.Start(new ProcessStartInfo("cmd.exe", c) { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); } catch (Exception) { }
        }
        else try { Directory.Delete(Cache, true); } catch (Exception) { }
        Say("  removed it from Windows' app list");
    }

    // ------------------------------------------------------------ files
    static Dictionary<string, string> ReadIni(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return d;
        bool coop = false;
        foreach (var line in File.ReadAllLines(path))
        {
            var s = Regex.Match(line, @"^\s*\[(.+)\]");
            if (s.Success) { coop = s.Groups[1].Value.Trim().Equals("Coop", StringComparison.OrdinalIgnoreCase); continue; }
            var kv = Regex.Match(line, @"^\s*(\w+)\s*=(.*)$");
            if (coop && kv.Success) d[kv.Groups[1].Value] = kv.Groups[2].Value.Trim();
        }
        return d;
    }

    static string Get(Dictionary<string, string> d, string key) => d.TryGetValue(key, out var v) ? v : "";

    // key=value lines set in place in [Coop], comments and other settings kept; values literal.
    static void SetIni(string path, Dictionary<string, string> values)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string> { "[Coop]" };
        int start = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*\[Coop\]\s*$", RegexOptions.IgnoreCase));
        if (start < 0) { lines.Insert(0, "[Coop]"); start = 0; }
        int end = lines.FindIndex(start + 1, l => Regex.IsMatch(l, @"^\s*\["));
        if (end < 0) end = lines.Count;
        var missing = new List<string>();
        foreach (var kv in values)
        {
            int at = lines.FindIndex(start + 1, end - start - 1, l => Regex.IsMatch(l, "^\\s*" + Regex.Escape(kv.Key) + "\\s*=", RegexOptions.IgnoreCase));
            if (at >= 0) lines[at] = kv.Key + "=" + kv.Value;
            else missing.Add(kv.Key + "=" + kv.Value);
        }
        lines.InsertRange(start + 1, missing);   // settings an older file doesn't have
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    static void MoveOver(string from, string to)
    {
        if (File.Exists(to)) File.Delete(to);
        File.Move(from, to);
    }

    static void CopyDir(string from, string to)   // .NET Framework has no recursive copy
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    // Removes Windows' "downloaded from the internet" mark (the Zone.Identifier stream) from one file.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool DeleteFileW(string path);
    static void Unblock(string file) => DeleteFileW(file + ":Zone.Identifier");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);

    static string Downloads()
    {
        if (OptDownloads != null) return OptDownloads;
        try { if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out string p) == 0) return p; } catch (Exception) { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    static string Sha256(string path)
    {
        using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var h = SHA256.Create())
            return string.Concat(h.ComputeHash(s).Select(x => x.ToString("x2")));
    }

    // ------------------------------------------------------------ processes
    static bool IsAdmin()
    {
        using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static bool Elevate(string[] args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, string.Join(" ", args.Select(Quote)))
                { UseShellExecute = true, Verb = "runas", WorkingDirectory = Here });
            return true;
        }
        catch (Win32Exception) { return false; }   // the user said no
    }

    // Opens a web page, a steam:// link or a program as the signed-in user, not as administrator: Explorer starts it.
    static void OpenAsUser(string target)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", Quote(target)) { UseShellExecute = false })?.Dispose(); }
        catch (Exception) { Say("  (Couldn't open it: go to " + target + ")"); }
    }

    static int Run(string exe, string args, int timeoutMs, out string output)
    {
        output = "";
        try
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
            {
                var err = p.StandardError.ReadToEndAsync();
                var o = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (Exception) { } return -1; }
                output = o.Result + err.Result;
                return p.ExitCode;
            }
        }
        catch (Exception) { return -1; }
    }

    static int RunVisible(string exe, string args)
    {
        try
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Exception) { return -1; }
    }

    // Windows command-line quoting, so paths with spaces survive the trip to the elevated copy.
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

    // ------------------------------------------------------------ console
    // Polls done() until it's true. Esc gives up; typing a line and pressing Enter hands it to onLine (true = done).
    // Scripted runs (input redirected) don't wait.
    static bool WaitFor(Func<bool> done, int everyMs, Func<string, bool> onLine = null)
    {
        while (true)
        {
            if (done()) return true;
            if (Console.IsInputRedirected) return false;
            for (int t = 0; t < everyMs; t += 100)
            {
                Thread.Sleep(100);
                while (Console.KeyAvailable)
                {
                    var k = Console.ReadKey(true);
                    if (k.Key == ConsoleKey.Escape) return false;
                    if (onLine != null && !char.IsControl(k.KeyChar))
                    {
                        Console.Write(k.KeyChar);
                        if (onLine(k.KeyChar + Console.ReadLine())) return true;
                    }
                }
            }
        }
    }

    static string Ask(string q, string def)
    {
        Console.Write(q + (def.Length > 0 ? " [" + def + "]" : "") + ": ");
        string a = (Console.ReadLine() ?? "").Trim();
        return a.Length > 0 ? a : def;
    }

    static bool YesNo(string q, bool def)
    {
        while (true)
        {
            Console.Write(q + (def ? " (Y/n): " : " (y/N): "));
            string a = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
            if (a.Length == 0) return def;
            if (a == "y" || a == "yes") return true;
            if (a == "n" || a == "no") return false;
        }
    }

    // One letter from `letters`; Enter gives '\0' unless an answer is required.
    static char Choice(string q, string letters, bool require = false)
    {
        while (true)
        {
            Console.Write(q + ": ");
            string line = Console.ReadLine();
            if (line == null) { if (require) throw new Exception("no answer given."); return '\0'; }
            line = line.Trim().ToUpperInvariant();
            if (line.Length == 0 && !require) return '\0';
            if (line.Length > 0 && letters.IndexOf(line[0]) >= 0) return line[0];
        }
    }

    static void ToClipboard(string s)
    {
        try { System.Windows.Forms.Clipboard.SetText(s); } catch (Exception) { }
    }

    static void Say(string t) => Console.WriteLine(t);
    static void Step(string t) { Console.WriteLine(); Color(ConsoleColor.Cyan, "== " + t); }
    static void Ok(string t) => Color(ConsoleColor.Green, t);
    static void Yellow(string t) => Color(ConsoleColor.Yellow, t);
    static void Red(string t) => Color(ConsoleColor.Red, t);
    static void White(string t) => Color(ConsoleColor.White, t);
    static void Color(ConsoleColor c, string t)
    {
        var was = Console.ForegroundColor;
        Console.ForegroundColor = c;
        Console.WriteLine(t);
        Console.ForegroundColor = was;
    }
}
