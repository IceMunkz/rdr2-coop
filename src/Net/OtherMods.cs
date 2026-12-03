// Other mods next to ours, listed in the log at every start (the author, 1 Nov: "we need a way of knowing if players
// have other mods installed": a tester's frozen, T-posing partners came from their other mods, found only by asking).
// Names only: what the game folder holds that the game doesn't ship, scripts\ (ScriptHook mods) and lml\ (Lenny's
// Mod Loader). Our own files and all logs are left out.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RDR2Coop.Net
{
    public static class OtherMods
    {
        // What Steam, Rockstar and Epic copies install, and what's ours: not listed.
        static readonly string[] Stock = { "RDR2.exe", "PlayRDR2.exe", "amd_ags_x64.dll", "bink2w64.dll", "dxilconv7.dll",
            "ffx_fsr2_api_dx12_x64.dll", "ffx_fsr2_api_vk_x64.dll", "ffx_fsr2_api_x64.dll", "NvLowLatencyVk.dll", "nvngx_dlss.dll",
            "oo2core_5_win64.dll", "steam_api64.dll", "EOSSDK-Win64-Shipping.dll", "installscript.vdf", "installscript_sdk.vdf",
            "title.rgl", "index.bin", "x64", "Redistributables", "scripts", "lml",
            "RDR2Coop", "RDR2Coop.asi", "README-PLAYERS.txt", "README-WINDOWS.txt", "CHANGELOG.txt", "VERSION.txt" };
        const int MaxNames = 40;

        public static string Describe(string gameDir)
        {
            try
            {
                string lmlDir = Path.Combine(gameDir, "lml");
                string lml = Directory.Exists(lmlDir)
                    ? $"{Directory.GetDirectories(lmlDir).Length} mod folder(s): {List(Directory.GetDirectories(lmlDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))}"
                    : "none";
                return $"other mods: game folder: {List(Names(gameDir, n => !IsStock(n)))}; " +
                       $"scripts\\: {List(Names(Path.Combine(gameDir, "scripts"), n => !n.StartsWith("RDR2Coop", StringComparison.OrdinalIgnoreCase)))}; lml\\: {lml}";
            }
            catch (Exception e) { return "other mods: couldn't look (" + e.GetType().Name + ")"; }
        }

        static bool IsStock(string n) =>
            n.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase) || n.StartsWith("RDR2Coop.asi.old-", StringComparison.OrdinalIgnoreCase)
            || Stock.Any(s => s.Equals(n, StringComparison.OrdinalIgnoreCase));

        // Folders end in a backslash; logs never count.
        static IEnumerable<string> Names(string dir, Func<string, bool> keep) =>
            !Directory.Exists(dir) ? Enumerable.Empty<string>()
            : Directory.GetDirectories(dir).Select(d => Path.GetFileName(d)).Where(keep).Select(n => n + "\\")
                .Concat(Directory.GetFiles(dir).Select(f => Path.GetFileName(f)).Where(n => keep(n) && !n.EndsWith(".log", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        static string List(IEnumerable<string> names)
        {
            var all = names.ToList();
            if (all.Count == 0) return "none";
            return string.Join(", ", all.Take(MaxNames)) + (all.Count > MaxNames ? $" (+{all.Count - MaxNames} more)" : "");
        }

        /// <summary>The mods co-op has notes for, from the game folder: its own names (files and folders), lml\'s
        /// folders (null: no lml\), and HeadBleedFiles\Config\'s files.</summary>
        public static KnownMods Known(IEnumerable<string> game, IEnumerable<string> lml, IEnumerable<string> headBleedConfig)
        {
            bool Has(IEnumerable<string> names, Func<string, bool> match) => names != null && names.Any(n => n != null && match(n));
            bool Is(string n, string what) => n.Equals(what, StringComparison.OrdinalIgnoreCase);
            bool Starts(string n, string what) => n.StartsWith(what, StringComparison.OrdinalIgnoreCase);
            var k = new KnownMods
            {
                LmlFolder = lml != null,
                LmlLoader = Has(game, n => Is(n, "vfs.asi")),
                LmlMods = lml == null ? 0 : lml.Count(n => n != null && !Is(n, "stream")),
                HeadBleed = Has(game, n => Starts(n, "HeadBleedV2") && n.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) || Is(n, "HeadBleedFiles")),
                GoreFramework = Has(lml, n => Starts(n, "HeadBleedV2_Gore")) || Has(headBleedConfig, n => Starts(n, "HeadBleedV2_gore")),
                HeadBleedOld = Has(lml, n => (Starts(n, "Head_Bleed") || Starts(n, "HeadBleed")) && !Starts(n, "HeadBleedV2")),
                PedDamageOverhaul = Has(game, n => Starts(n, "PedDamageOverhaul")),
            };
            return k;
        }

        public static KnownMods Known(string gameDir)
        {
            try
            {
                string lmlDir = Path.Combine(gameDir, "lml"), config = Path.Combine(gameDir, "HeadBleedFiles", "Config");
                var game = Directory.GetFiles(gameDir).Concat(Directory.GetDirectories(gameDir)).Select(Path.GetFileName).ToList();
                var lml = Directory.Exists(lmlDir) ? Directory.GetDirectories(lmlDir).Select(Path.GetFileName).ToList() : null;
                var hb = Directory.Exists(config) ? Directory.GetFiles(config).Select(Path.GetFileName).ToList() : null;
                return Known(game, lml, hb);
            }
            catch (Exception) { return new KnownMods(); }
        }
    }

    // What co-op knows of the mods next to it (the log names them, for bug reports; src/Mod/Gore.cs uses HeadBleed).
    // Found by their files' names only: what each does is from their pages (Nexus, install guides), not from their code.
    public sealed class KnownMods
    {
        public bool LmlFolder, LmlLoader, HeadBleed, GoreFramework, HeadBleedOld, PedDamageOverhaul;
        public int LmlMods;

        public bool Any => LmlFolder || LmlLoader || HeadBleed || GoreFramework || HeadBleedOld || PedDamageOverhaul;

        public string Describe()
        {
            var parts = new List<string>();
            if (LmlLoader || LmlFolder)
                parts.Add("Lenny's Mod Loader (" + (LmlLoader ? "vfs.asi" : "no vfs.asi: its lml\\ mods aren't loaded")
                          + (LmlFolder ? $", lml\\ with {LmlMods} mod folder(s)" : "") + ")");
            if (HeadBleed) parts.Add("Head Bleed V2" + (GoreFramework ? " with its Gore Framework" : ""));
            else if (GoreFramework) parts.Add("Head Bleed V2's Gore Framework (without Head Bleed V2 itself)");
            if (HeadBleedOld) parts.Add("Head Bleed 1.x (lml\\)");
            if (PedDamageOverhaul) parts.Add("Ped Damage Overhaul");
            return "known mods: " + (parts.Count == 0 ? "none of the ones co-op has notes for" : string.Join(", ", parts));
        }
    }
}
