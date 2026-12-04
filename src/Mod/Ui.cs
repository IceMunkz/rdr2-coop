// On-screen text and boxes that don't flicker. The game draws script text when
// it renders the frame, reading the string then; ScriptHookRDR2DotNet's
// TextElement hands it a temporary copy that is already freed by then, so the
// text breaks up or vanishes on some frames. Here every string stays in
// unmanaged memory until it hasn't been drawn for a few seconds.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class Ui
    {
        const ulong VarString = 0xFA925AC00EB830B9, BgDisplayText = 0x16794E044C9EFB58;
        const int KeepMs = 5000;

        static readonly Dictionary<string, (IntPtr ptr, int used)> Pinned = new Dictionary<string, (IntPtr, int)>();
        static int _lastSweep;

        static IntPtr Pin(string s)
        {
            int now = Environment.TickCount;
            if (Pinned.TryGetValue(s, out var e)) { Pinned[s] = (e.ptr, now); return e.ptr; }
            var bytes = Encoding.UTF8.GetBytes(s + "\0");
            var p = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            Pinned[s] = (p, now);
            if (now - _lastSweep > KeepMs)
            {
                _lastSweep = now;
                foreach (var old in Pinned.Where(kv => now - kv.Value.used > KeepMs).Select(kv => kv.Key).ToList())
                {
                    Marshal.FreeHGlobal(Pinned[old].ptr);
                    Pinned.Remove(old);
                }
            }
            return p;
        }

        // The game's own menu fonts (its pause menu's titles and body text), for Text's font.
        public const string TitleFont = "$title", BodyFont = "$body";

        // x, y: 0-1 screen fractions (top left of the text). font: one of the game's fonts, or null for the default.
        public static void Text(string text, float x, float y, float scale, Color c, string font = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!Visuals.GameFont) font = null;   // a translation mod replacing the game's fonts left every menu text blank (30 Oct)
            // ~ < > are the game's text markup: room and player names come from strangers.
            text = new string(text.Where(ch => ch != '~' && ch != '<' && ch != '>').ToArray());
            if (font != null) text = "<FONT FACE='" + font + "'>" + text + "</FONT>";   // markup we add after the strip
            UIDEBUG._BG_SET_TEXT_SCALE(scale, scale);
            UIDEBUG._BG_SET_TEXT_COLOR(c.R, c.G, c.B, c.A);
            ulong s = Function.Call<ulong>(VarString, 10, new InputArgument((ulong)Pin("LITERAL_STRING").ToInt64()),
                                           new InputArgument((ulong)Pin(text).ToInt64()));
            // A literal string is drawn as it is; the game reads markup (<FONT>) only in a colour string made from it.
            if (font != null) s = Function.Call<ulong>(VarString, 42, new InputArgument((ulong)Pin("COLOR_STRING").ToInt64()), 0, new InputArgument(s));
            Function.Call(BgDisplayText, new InputArgument(s), x, y);
        }

        // A tag over someone's head ([Visuals] NativeNameTags): the game's body font with a soft dark shadow, the way the
        // game letters its own overhead text, centred on x (a width guess: the game has no text-width native for this).
        // No: the plain font, as before.
        public static void Tag(string text, float x, float y, float scale, Color c)
        {
            if (string.IsNullOrEmpty(text)) return;
            float w = text.Length * (Visuals.NativeNameTags ? 0.0080f : 0.00875f) * scale;
            if (!Visuals.NativeNameTags) { Text(text, x - w, y, scale, c); return; }
            float o = 0.0012f * scale / 0.4f;
            Text(text, x - w + o, y + o * 1.6f, scale, Color.FromArgb(c.A * 3 / 5, 0, 0, 0), BodyFont);
            Text(text, x - w, y, scale, c, BodyFont);
        }

        // Strings a native keeps after the call (a ped's prompt name): never freed, one copy each; past 512 none.
        static readonly Dictionary<string, IntPtr> Kept = new Dictionary<string, IntPtr>();
        public static IntPtr Keep(string s)
        {
            if (Kept.TryGetValue(s, out var p)) return p;
            if (Kept.Count >= 512) return IntPtr.Zero;
            var bytes = Encoding.UTF8.GetBytes(s + "\0");
            p = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            Kept[s] = p;
            return p;
        }

        // Inside Centered(), the 1280x720 grid is a 16:9 area in the middle of a wider screen (an ultrawide one stretched
        // the co-op menu across all of it); outside it, the grid is the whole screen as before.
        static float _k = 1f;
        public static void Centered(bool on) => _k = on ? Math.Min(1f, (16f / 9f) / Aspect()) : 1f;
        static float X(float x) => 0.5f + (x / 1280f - 0.5f) * _k;
        static float Wd(float w) => w / 1280f * _k;

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out Rect r);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        struct Rect { public int Left, Top, Right, Bottom; }
        static float _aspect = 16f / 9f;
        static int _aspectAt = int.MinValue;
        static bool _aspectSaid;

        // The game window's width / height (read from Windows every 2 s; the game's own natives report 1280x720).
        public static float Aspect()
        {
            int now = Environment.TickCount;
            if (_aspectSaid && now - _aspectAt < 2000) return _aspect;   // (_aspectAt starts at int.MinValue: now - it overflows)
            _aspectAt = now;
            try
            {
                // The game's window: the active one of this (the game's) thread, else the foreground one if it's ours.
                // Process.MainWindowHandle comes back empty under Proton.
                var h = GetActiveWindow();
                if (h == IntPtr.Zero)
                {
                    h = GetForegroundWindow();
                    if (h != IntPtr.Zero && (GetWindowThreadProcessId(h, out uint pid) == 0 || pid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id)) h = IntPtr.Zero;
                }
                if (h == IntPtr.Zero) h = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                if (h != IntPtr.Zero && GetClientRect(h, out var r) && r.Bottom > r.Top && r.Right > r.Left)
                {
                    float a = (r.Right - r.Left) / (float)(r.Bottom - r.Top);
                    if (Math.Abs(a - _aspect) > 0.01f) CoopScript.Log($"screen: {r.Right - r.Left}x{r.Bottom - r.Top} (the co-op menu keeps to the middle 16:9)");
                    _aspect = a;
                }
            }
            catch (Exception e) { if (!_aspectSaid) CoopScript.Log("screen: window size unknown: " + e.Message); }
            if (!_aspectSaid)
            {
                _aspectSaid = true;
                int nx = 0, ny = 0;
                unsafe { GRAPHICS.GET_SCREEN_RESOLUTION(&nx, &ny); }
                CoopScript.Log($"screen: active {GetActiveWindow()}, foreground {GetForegroundWindow()}, main {System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle}, game says {nx}x{ny}, aspect used {_aspect:0.00}");
            }
            return _aspect;
        }

        // A filled box on the 1280x720 layout grid: x, y its top left, in pixels.
        public static void Box(float x, float y, float w, float h, Color c) =>
            GRAPHICS.DRAW_RECT(X(x + w / 2f), (y + h / 2f) / 720f, Wd(w), h / 720f, c.R, c.G, c.B, c.A, true, false);

        // Text at a pixel position on the same grid.
        public static void TextAt(string text, float x, float y, float scale, Color c, string font = null) => Text(text, X(x), y / 720f, scale, c, font);

        // One of the game's textures over a box on the grid (false while its dictionary is still loading).
        public static bool Sprite(string dict, string name, float x, float y, float w, float h, Color c)
        {
            TXD.REQUEST_STREAMED_TEXTURE_DICT(dict, false);
            if (!TXD.HAS_STREAMED_TEXTURE_DICT_LOADED(dict)) return false;
            GRAPHICS.DRAW_SPRITE(dict, name, X(x + w / 2f), (y + h / 2f) / 720f, Wd(w), h / 720f, 0f, c.R, c.G, c.B, c.A, false);
            return true;
        }

        // Text cut into lines of at most `width` characters, at spaces (a word longer than a line is split: src/Net/TextFit.cs).
        public static List<string> Wrap(string text, int width) => TextFit.WrapChars(text, width);

        // ---- measured text (estimates: src/Net/TextFit.cs) ----------------------------------------------------------

        // The font a text is drawn in, as TextFit knows it: the game's default font when GameFont=False.
        public static UiFont FontOf(string font) => !Visuals.GameFont || font == null ? UiFont.Plain : font == TitleFont ? UiFont.Title : UiFont.Body;

        /// <summary>Estimated width of text on the 1280x720 grid.</summary>
        public static float Width(string text, float scale, string font = BodyFont) => TextFit.Width(text, scale, FontOf(font));

        /// <summary>The text cut with "..." to fit maxW grid pixels.</summary>
        public static string Fit(string text, float maxW, float scale, string font = BodyFont) => TextFit.Fit(text, maxW, scale, FontOf(font));

        /// <summary>Lines no wider than maxW grid pixels.</summary>
        public static List<string> WrapW(string text, float maxW, float scale, string font = BodyFont) => TextFit.Wrap(text, maxW, scale, FontOf(font));

        /// <summary>Text on the grid that ends at right (an estimate: it can land a few pixels off).</summary>
        public static void TextRight(string text, float right, float y, float scale, Color c, string font = BodyFont) =>
            TextAt(text, right - Width(text, scale, font), y, scale, c, font);

        /// <summary>A key cap on the grid, as the game's menus show keys: parchment, dark letters. Returns its width.</summary>
        public static float Cap(string key, float x, float y, float h = 24f)
        {
            key = key ?? "";
            float s = CapScale(key), tw = Width(key, s, TitleFont), w = CapWidth(key, h);
            Box(x, y, w, h, Theme.KeyCap);
            TextAt(key, x + (w - tw) / 2f, y + (h - 24f) / 2f + (key.Length == 1 ? 0f : 2f), s, Theme.KeyText, TitleFont);
            return w;
        }

        static float CapScale(string key) => key.Length == 1 ? 0.34f : 0.26f;   // a single letter reads better a little bigger

        /// <summary>A key cap's width, without drawing it.</summary>
        public static float CapWidth(string key, float h = 24f) => Math.Max(h + 2f, 12f + Width(key ?? "", CapScale(key ?? ""), TitleFont));

        // ---- the game's own textures ([Visuals] GameTextures) --------------------------------------------------------
        // The pause menu's ink brush (proven: the co-op menu has drawn it since 0.9.0) behind the big panels, and the ink-roller
        // stroke the game puts behind menu titles. Each is drawn over a plain box, so a texture that's missing or still
        // loading only loses the decoration, never the text. GameTextures=No: plain boxes only.
        const string InkDict = "pausemenu_textures", InkTexture = "menu_ink_large1";
        const string StrokeDict = "generic_textures", StrokeTexture = "inkroller_1a";   // unverified in game: decoration only

        /// <summary>A large panel in the pause menu's look: the ink brush with rough edges past the box, the box over it
        /// (see-through where the ink shows, solid where it doesn't).</summary>
        public static void InkPanel(float x, float y, float w, float h)
        {
            float px = Math.Min(24f, w * 0.04f), py = Math.Min(16f, h * 0.05f);
            bool ink = Visuals.GameTextures && Sprite(InkDict, InkTexture, x - px, y - py, w + 2 * px, h + 2 * py, Theme.Ink);
            Box(x, y, w, h, ink ? Theme.Glass : Theme.Back);
        }

        /// <summary>The game's ink-roller stroke under a title (nothing when GameTextures=No or it isn't there).</summary>
        public static void Stroke(float x, float y, float w, float h)
        {
            if (Visuals.GameTextures) Sprite(StrokeDict, StrokeTexture, x, y, w, h, Color.FromArgb(150, 0, 0, 0));
        }

        /// <summary>A bar on the grid filled to fraction (0-1) from the left: health, a countdown.</summary>
        public static void Bar(float x, float y, float w, float h, float fraction, Color fill, Color back)
        {
            Box(x, y, w, h, back);
            float f = Math.Max(0f, Math.Min(1f, fraction));
            if (f > 0f) Box(x, y, w * f, h, fill);
        }

        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr mem);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);

        // The text on the Windows clipboard (a join code a friend sent, copied from the chat), or null when there's
        // none or Windows wouldn't give it (another program holds the clipboard; some Proton setups).
        public static string PasteText()
        {
            const uint UnicodeText = 13;
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                IntPtr mem = GetClipboardData(UnicodeText);
                if (mem == IntPtr.Zero) return null;
                IntPtr p = GlobalLock(mem);
                if (p == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUni(p); }
                finally { GlobalUnlock(mem); }
            }
            finally { CloseClipboard(); }
        }
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr mem);

        // Text onto the Windows clipboard, so a host can paste their join code into a chat (the net9 build has no
        // Windows Forms). False when Windows wouldn't take it (another program holds the clipboard; some Proton setups).
        public static bool CopyText(string text)
        {
            const uint UnicodeText = 13, Moveable = 2;
            if (string.IsNullOrEmpty(text) || !OpenClipboard(IntPtr.Zero)) return false;
            IntPtr mem = IntPtr.Zero;
            try
            {
                EmptyClipboard();
                var bytes = Encoding.Unicode.GetBytes(text + "\0");
                mem = GlobalAlloc(Moveable, (UIntPtr)bytes.Length);
                if (mem == IntPtr.Zero) return false;
                IntPtr p = GlobalLock(mem);
                if (p == IntPtr.Zero) return false;
                Marshal.Copy(bytes, 0, p, bytes.Length);
                GlobalUnlock(mem);
                if (SetClipboardData(UnicodeText, mem) == IntPtr.Zero) return false;
                mem = IntPtr.Zero;   // the clipboard owns it now
                return true;
            }
            finally
            {
                if (mem != IntPtr.Zero) GlobalFree(mem);
                CloseClipboard();
            }
        }

        // A panel of lines, laid out on a 1280x720 screen like the old ScaledDraw; x: where its text starts (the
        // box begins 12 px left of it), y: its first line. The top left (40, 60) unless given: the co-op menu and
        // enRage's lists; the party list sits top right, chat lower on the left (Chat.Top).
        public static void Panel(IList<(string text, Color color)> lines, float width = 640f, float x = 40f, float y = 60f)
        {
            const float line = 22f;
            float h = line * lines.Count + 20f;
            GRAPHICS.DRAW_RECT((x - 12f + width / 2f) / 1280f, (y - 10f + h / 2f) / 720f, width / 1280f, h / 720f, 0, 0, 0, 190, true, false);
            for (int i = 0; i < lines.Count; i++)
                Text(lines[i].text, x / 1280f, (y + i * line) / 720f, i == 0 ? 0.40f : 0.36f, lines[i].color);
        }
    }

    // The co-op UI's colours, the game's pause menu's: near-black ink, bone and cream text, ash for the quiet parts,
    // Rockstar red for what's chosen, parchment key caps. Alerts (down, lost) are a warm orange, notices a pale gold,
    // good news a muted green.
    static class Theme
    {
        public static readonly Color Cream = Color.FromArgb(255, 237, 233, 223), Text = Color.FromArgb(255, 220, 216, 206),   // bone
                                     Dim = Color.FromArgb(255, 148, 143, 134), Faint = Color.FromArgb(255, 104, 100, 94),     // ash
                                     Red = Color.FromArgb(255, 176, 26, 24), Back = Color.FromArgb(238, 10, 9, 8),             // Rockstar red, ink
                                     Ink = Color.FromArgb(248, 8, 7, 6), Glass = Color.FromArgb(140, 10, 9, 8), Card = Color.FromArgb(170, 26, 25, 23),
                                     Chosen = Color.FromArgb(200, 58, 55, 50), KeyCap = Color.FromArgb(255, 214, 211, 204),   // parchment
                                     KeyText = Color.FromArgb(255, 22, 21, 19), Rule = Color.FromArgb(255, 79, 75, 69),       // smoke
                                     Alert = Color.FromArgb(255, 222, 110, 70), Notice = Color.FromArgb(255, 226, 190, 120),
                                     Good = Color.FromArgb(255, 150, 176, 120), Parchment = Color.FromArgb(255, 232, 214, 170),
                                     Panel = Color.FromArgb(205, 10, 9, 8), BarBack = Color.FromArgb(170, 60, 57, 52),
                                     Health = Color.FromArgb(255, 196, 60, 48);

        /// <summary>A colour at a fraction of its opacity.</summary>
        public static Color Fade(Color c, float a) => Color.FromArgb((int)(c.A * Math.Max(0f, Math.Min(1f, a))), c.R, c.G, c.B);
    }
}
