// The keys players need, as set under [Keys] in RDR2Coop.ini (never hard-coded in what the UI says), and how a key is
// named on screen ("Return" is Enter, "D1" is 1, "Oemtilde" is the tilde key...). The co-op menu's Help tab, the
// welcome card and the footer read them from here. Pure: the tests run it.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class KeyBook
    {
        public string Status = "F10";      // [Keys] ShowStatus: who's here; twice: the co-op menu
        public string Menu;                // [Keys] ServerBrowser: the co-op menu's own key (empty: the status key twice)
        public string Chat = "T", Revive = "F7", Teleport = "F9", Reload = "Insert", Nemeses = "F11";
        public string Ping, Emote, Scoreboard, PartyList, RideDouble;   // empty: from the co-op menu only

        /// <summary>A key that's set (not empty, not None).</summary>
        public static bool Has(string key) => !string.IsNullOrEmpty(key) && key != "None";

        /// <summary>How the co-op menu opens: "F10 twice", or its own key.</summary>
        public string MenuKeys => Has(Menu) ? Show(Menu) : Show(Status) + " twice";

        /// <summary>A key's name as players know it (System.Windows.Forms.Keys names in, words out). No ~ &lt; &gt;: the
        /// game reads those as markup.</summary>
        public static string Show(string key)
        {
            if (!Has(key)) return "";
            switch (key)
            {
                case "Return": case "Enter": return "Enter";
                case "Escape": return "Esc";
                case "Back": return "Backspace";
                case "Next": case "PageDown": return "Page Down";
                case "Prior": case "PageUp": return "Page Up";
                case "Capital": case "CapsLock": return "Caps Lock";
                case "Menu": case "LMenu": case "RMenu": return "Alt";
                case "ControlKey": case "LControlKey": case "RControlKey": return "Ctrl";
                case "ShiftKey": case "LShiftKey": case "RShiftKey": return "Shift";
                case "Oemtilde": case "Oem3": return "Tilde";
                case "OemMinus": return "-";
                case "Oemplus": return "=";
                case "Oemcomma": return ",";
                case "OemPeriod": return ".";
                case "OemQuestion": case "Oem2": return "/";
                case "OemSemicolon": case "Oem1": return ";";
                case "OemQuotes": case "Oem7": return "'";
                case "OemOpenBrackets": case "Oem4": return "[";
                case "OemCloseBrackets": case "Oem6": return "]";
                case "OemPipe": case "Oem5": case "OemBackslash": case "Oem102": return "\\";
                case "Divide": return "Num /";
                case "Multiply": return "Num *";
                case "Subtract": return "Num -";
                case "Add": return "Num +";
                case "Decimal": return "Num .";
            }
            if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) return key.Substring(1);
            if (key.StartsWith("NumPad") && key.Length == 7) return "Num " + key.Substring(6);
            return key;
        }

        /// <summary>The keys a player needs, in the order they need them; ones switched off are left out.</summary>
        public List<(string key, string what)> List()
        {
            var l = new List<(string, string)>();
            void Add(string key, string what) { if (Has(key)) l.Add((Show(key), what)); }
            Add(Status, "who's here (the party list) for a few seconds");
            l.Add((MenuKeys, "the co-op menu: players, joining, settings, help"));
            Add(Chat, "chat to everyone (Enter sends, Esc cancels)");
            Add(Revive, "hold next to a partner who's down to revive them");
            Add(Teleport, "go to the nearest partner you can see (while down: watch a partner)");
            l.Add(("Y / N", "answer a question on screen (1-4 in a mission vote)"));
            Add(Ping, "mark the spot you look at for your partners");
            Add(Emote, "the emote menu (wave, tip your hat...)");
            Add(RideDouble, "sit behind a partner on their horse (the mount key does too)");
            Add(PartyList, "keep the party list on screen, or hide it");
            Add(Scoreboard, "the session's scoreboard");
            Add(Nemeses, "guests: the host's enRage nemeses after you");
            Add(Reload, "reload the mod (it rejoins by itself)");
            return l;
        }
    }
}
