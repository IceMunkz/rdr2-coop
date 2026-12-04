// The status line (the in-game UI overhaul, Dec 2026): one short line top right, above the party list, that says
// where you stand in co-op at a glance: "Hosting - 2 of 4", "With Arthur - 3 of 4", "Connecting...", and what needs
// you now, first and in colour: a partner down, no word from the host, nearing the edge of the 300 m leash.
// In an open world (the server mode with no host) it says "Open world - 3 of 4" and has no host or leash alerts.
// [Visuals] StatusLine: Yes (both), Alerts (only what needs you), No (never). Pure: the tests run it; the drawing and
// when it's hidden (pause menu, cutscenes, fades, menus, the game's HUD hidden) are src/Mod/CoopHud.cs's.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RDR2Coop.Net
{
    public enum StatusMode { Yes, Alerts, No }

    /// <summary>What the status line is told each tick.</summary>
    public sealed class SessionFacts
    {
        public bool Connected, Connecting, Reconnecting, Host;
        public bool OpenWorld;               // the server runs an open world: no host, no leash, everyone in their own save
        public int Players, Max = 4;
        public string HostName;              // a guest's host, null when unknown
        public float HostDistance = -1f;     // a guest: metres to the host; -1 unknown
        public float Leash = 300f;           // GuestTogether.FarM
        public long HostSilentMs = -1;       // a guest: since the host's game was last heard; -1 unknown
        public string Silent;                // a host: a partner whose game hasn't been heard for LostMs, or null
        public string DownPartner;           // a partner who's down, or null
    }

    public static class SessionHud
    {
        /// <summary>[Visuals] StatusLine as written: Yes (the default), Alerts, No/Off/False/0.</summary>
        public static StatusMode Mode(string value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            if (v.StartsWith("a")) return StatusMode.Alerts;
            if (v.StartsWith("n") || v.StartsWith("f") || v == "off" || v == "0") return StatusMode.No;
            return StatusMode.Yes;
        }

        /// <summary>A guest this far along the leash sees how far they are (two thirds of it), in orange from 90%.</summary>
        public static bool NearEdge(SessionFacts f) => f.Connected && !f.Host && f.HostDistance >= 0f && f.HostDistance >= f.Leash * 2f / 3f;

        /// <summary>The line's parts, most important first (at most two). Empty: nothing to show.</summary>
        public static List<(string text, CardTone tone)> Line(SessionFacts f, StatusMode mode)
        {
            var parts = new List<(string, CardTone)>();
            if (f == null || mode == StatusMode.No) return parts;
            string host = Clean(f.HostName) ?? "the host";

            // What needs you now: one at a time, the most pressing.
            (string, CardTone)? alert = null;
            if (f.Reconnecting) alert = ("Co-op: reconnecting...", CardTone.Alert);
            else if (f.Connected && f.DownPartner != null) alert = (Clean(f.DownPartner) + " is down", CardTone.Alert);
            else if (f.Connected && !f.Host && !f.OpenWorld && f.HostSilentMs > PlayerCard.LostMs) alert = ($"No word from {host} ({Seconds(f.HostSilentMs)} s)", CardTone.Alert);
            else if (f.Connected && (f.Host || f.OpenWorld) && f.Silent != null) alert = ($"No word from {Clean(f.Silent)}", CardTone.Notice);
            else if (!f.OpenWorld && NearEdge(f))
                alert = ($"{host} {(int)f.HostDistance} m away, limit {(int)f.Leash} m", f.HostDistance >= f.Leash * 0.9f ? CardTone.Alert : CardTone.Notice);
            if (alert.HasValue) parts.Add(alert.Value);
            if (mode == StatusMode.Alerts) return parts;

            // Where you stand.
            if (f.Connecting && !f.Reconnecting) parts.Add(("Co-op: connecting...", CardTone.Notice));
            else if (f.Connected)
            {
                string count = $"{Math.Max(1, f.Players)} of {f.Max}";
                if (f.OpenWorld) parts.Add(f.Players <= 1 ? ("Open world - no one else yet", CardTone.Quiet) : ($"Open world - {count}", CardTone.Normal));
                else parts.Add(f.Host ? (f.Players <= 1 ? ("Hosting - no one else yet", CardTone.Quiet) : ($"Hosting - {count}", CardTone.Normal))
                                 : ($"With {host} - {count}", CardTone.Normal));
            }
            return parts;
        }

        static string Seconds(long ms) => (ms / 1000).ToString(CultureInfo.InvariantCulture);

        static string Clean(string name) => string.IsNullOrWhiteSpace(name) ? null : PlayerCard.CleanName(name);
    }
}
