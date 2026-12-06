// On-screen text and boxes that don't flicker. The game draws script text when
// it renders the frame, reading the string then; ScriptHookRDR2DotNet's
// TextElement hands it a temporary copy that is already freed by then, so the
// text breaks up or vanishes on some frames. Here every string stays in
// unmanaged memory until it hasn't been drawn for a few seconds.
using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        static IntPtr Alloc(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s + "\0");
            var p = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            return p;
        }

        static IntPtr Pin(string s)
        {
            int now = Environment.TickCount;
            if (Pinned.TryGetValue(s, out var e)) { Pinned[s] = (e.ptr, now); return e.ptr; }
            var p = Alloc(s);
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

        // Strings the game's own UI keeps: never freed. A notification can be queued behind others or held while
        // a cutscene or a menu is up, so no time limit is safe, and text drawn on screen is freed here too.
        // GameString is the only caller, so every kept string is a note: each at most FeedLines.MaxChars (90),
        // one per distinct note in a session. Evicting any would bring back the freed-pointer bug, so they stay.
        static readonly Dictionary<string, IntPtr> Kept = new Dictionary<string, IntPtr>();

        static IntPtr Keep(string s)
        {
            if (Kept.TryGetValue(s, out var p)) return p;
            p = Alloc(s);
            Kept[s] = p;
            return p;
        }

        // The game's own menu fonts (its pause menu's titles and body text), for Text's font.
        public const string TitleFont = "$title", BodyFont = "$body";

        // ---- motion: panels sliding in from their edge and fading, one scope a panel ----
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static long Now => Clock.ElapsedMilliseconds;

        struct Call
        {
            public byte Kind;   // 0 box, 1 sprite, 2 text
            public float X, Y, W, H, Scale, Rot;
            public Color C;
            public string Dict, Name, Text, Font;
            public TextSide Side;
        }

        sealed class Entry
        {
            public readonly Reveal Reveal = new Reveal();
            public SlideFrom From;
            public readonly List<Call> Last = new List<Call>(), Building = new List<Call>();
            public bool Touched;
        }

        static readonly Dictionary<string, Entry> _motion = new Dictionary<string, Entry>();
        static Entry _scope;
        static float _dx, _dy, _alpha = 1f;

        // 200 ms in, 150 ms out; 480 px off the side (400 px panels clear the edge), 200 px from the top.
        const float SlideX = 480f / 1280f, SlideY = 200f / 720f;

        /// <summary>A panel's animation for this frame: slides in from its edge and fades in. The panel keeps drawing
        /// the same way inside the scope. When the panel stops being drawn, EndFrame replays its last frame sliding
        /// out, so closing needs no extra state. One scope per key; a nested one draws under the outer.</summary>
        public static UiMotion Motion(string key, SlideFrom from)
        {
            if (_scope != null) return new UiMotion(false);
            if (!_motion.TryGetValue(key, out var e)) { e = new Entry(); _motion[key] = e; }
            if (!e.Touched) { e.Touched = true; e.Building.Clear(); }
            e.From = from;
            _scope = e;
            Offset(e, e.Reveal.Update(true, Now, Visuals.Animations));
            return new UiMotion(true);
        }

        static void Offset(Entry e, float eased)
        {
            float d = 1f - eased;
            _dx = e.From == SlideFrom.Left ? -SlideX * d : e.From == SlideFrom.Right ? SlideX * d : 0f;
            _dy = e.From == SlideFrom.Top ? -SlideY * d : 0f;
            _alpha = eased;
        }

        static void EndScope()
        {
            if (_scope == null) return;
            _scope.Last.Clear();
            _scope.Last.AddRange(_scope.Building);
            _scope = null;
            _dx = _dy = 0f;
            _alpha = 1f;
        }

        /// <summary>Once a tick, after every panel: a panel not drawn this frame plays its last frame sliding out.
        /// hudHidden (a cutscene, the pause menu, our own menu): it goes at once, without sliding over the screen.</summary>
        public static void EndFrame(bool hudHidden)
        {
            long now = Now;
            foreach (var e in _motion.Values)
            {
                if (e.Touched) { e.Touched = false; continue; }
                if (hudHidden || !Visuals.Animations) { e.Reveal.Update(false, now, false); e.Last.Clear(); continue; }
                float eased = e.Reveal.Update(false, now, true);
                if (!e.Reveal.Visible) { e.Last.Clear(); continue; }
                Offset(e, eased);
                foreach (var c in e.Last) Replay(c, _dx, _dy, _alpha);
            }
            _dx = _dy = 0f;
            _alpha = 1f;
        }

        static void Replay(Call c, float dx, float dy, float alpha)
        {
            var col = Tint(c.C, alpha);
            if (c.Kind == 0) RectRaw(c.X + dx, c.Y + dy, c.W, c.H, col);
            else if (c.Kind == 1) { if (TXD.HAS_STREAMED_TEXTURE_DICT_LOADED(c.Dict)) SpriteRaw(c.Dict, c.Name, c.X + dx, c.Y + dy, c.W, c.H, c.Rot, col); }
            else TextRaw(c.Text, c.X + dx, c.Y + dy, c.Scale, col, c.Font, c.Side);
        }

        static Color Tint(Color c, float a) =>
            a >= 1f ? c : Color.FromArgb(Math.Max(0, Math.Min(255, (int)(c.A * a + 0.5f))), c.R, c.G, c.B);

        /// <summary>The same colour at part of its alpha, for a line fading out.</summary>
        public static Color Fade(Color c, float a) => Tint(c, a);

        // A filled box on screen fractions; inside a scope it moves and fades with the panel.
        static void RectF(float cx, float cy, float w, float h, Color c)
        {
            if (_scope == null) { RectRaw(cx, cy, w, h, c); return; }
            _scope.Building.Add(new Call { Kind = 0, X = cx, Y = cy, W = w, H = h, C = c });
            RectRaw(cx + _dx, cy + _dy, w, h, Tint(c, _alpha));
        }

        static void SpriteF(string dict, string name, float cx, float cy, float w, float h, float rot, Color c)
        {
            if (_scope == null) { SpriteRaw(dict, name, cx, cy, w, h, rot, c); return; }
            _scope.Building.Add(new Call { Kind = 1, X = cx, Y = cy, W = w, H = h, Rot = rot, C = c, Dict = dict, Name = name });
            SpriteRaw(dict, name, cx + _dx, cy + _dy, w, h, rot, Tint(c, _alpha));
        }

        static void TextF(string text, float x, float y, float scale, Color c, string font, TextSide side)
        {
            if (_scope == null) { TextRaw(text, x, y, scale, c, font, side); return; }
            _scope.Building.Add(new Call { Kind = 2, X = x, Y = y, Scale = scale, C = c, Text = text, Font = font, Side = side });
            TextRaw(text, x + _dx, y + _dy, scale, Tint(c, _alpha), font, side);
        }

        static void RectRaw(float cx, float cy, float w, float h, Color c) =>
            GRAPHICS.DRAW_RECT(cx, cy, w, h, c.R, c.G, c.B, c.A, true, false);

        static void SpriteRaw(string dict, string name, float cx, float cy, float w, float h, float rot, Color c) =>
            GRAPHICS.DRAW_SPRITE(dict, name, cx, cy, w, h, rot, c.R, c.G, c.B, c.A, false);

        public struct UiMotion : IDisposable
        {
            readonly bool _open;
            internal UiMotion(bool open) { _open = open; }
            public void Dispose() { if (_open) EndScope(); }
        }

        // x, y: 0-1 screen fractions (top left of the text). font: one of the game's fonts, or null for the default.
        // side: where x sits in the line (its left edge, its centre, or its right edge). The game lines the text up.
        public static void Text(string text, float x, float y, float scale, Color c, string font = null, TextSide side = TextSide.Left) =>
            TextF(text, x, y, scale, c, font, side);

        static void TextRaw(string text, float x, float y, float scale, Color c, string font, TextSide side)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!Visuals.GameFont) font = null;   // a translation mod replacing the game's fonts left every menu text blank (30 Oct)
            // ~ < > are the game's text markup: room and player names come from strangers.
            text = new string(text.Where(ch => ch != '~' && ch != '<' && ch != '>').ToArray());
            var (start, margin) = MenuLayout.Anchor(x, side);
            string shown = MenuLayout.Markup(text, font, side, margin);
            bool markup = shown != text;   // markup we add after the strip
            UIDEBUG._BG_SET_TEXT_SCALE(scale, scale);
            UIDEBUG._BG_SET_TEXT_COLOR(c.R, c.G, c.B, c.A);
            ulong s = Function.Call<ulong>(VarString, 10, new InputArgument((ulong)Pin("LITERAL_STRING").ToInt64()),
                                           new InputArgument((ulong)Pin(shown).ToInt64()));
            // A literal string is drawn as it is; the game reads markup only in a colour string made from it.
            if (markup) s = Function.Call<ulong>(VarString, 42, new InputArgument((ulong)Pin("COLOR_STRING").ToInt64()), 0, new InputArgument(s));
            Function.Call(BgDisplayText, new InputArgument(s), start, y);
        }

        /// <summary>The game's own string for its UI (a notification, a button prompt): markup stripped, and kept
        /// for the rest of the session (it can be queued past this frame). The loader hands the game a pointer
        /// that lives past this frame.</summary>
        internal static ulong GameString(string text)
        {
            text = new string((text ?? "").Where(ch => ch != '~' && ch != '<' && ch != '>').ToArray());
            return Function.Call<ulong>(VarString, 10, new InputArgument((ulong)Keep("LITERAL_STRING").ToInt64()),
                                        new InputArgument((ulong)Keep(text).ToInt64()));
        }

        // The 1280x720 grid on a wider screen: 1 on 16:9 and narrower, smaller on an ultrawide so nothing stretches.
        // The other panels (party list, contests) use it for their right-hand placement; the co-op menu's side
        // panel uses LeftSide instead (the 16:9 grid starts at the left edge there).
        static float _k = 1f;
        static bool _left;

        // The co-op menu's side panel: left edge of the screen, the world visible to its right. On a wider screen
        // the 16:9 grid starts at the left edge instead of the middle, so the panel stays against it.
        public static void LeftSide(bool on)
        {
            _left = on;
            _k = on ? Math.Min(1f, (16f / 9f) / Aspect()) : 1f;
        }

        // The 16:9 area in the middle of a wider screen (the posse HUD and the game-like panels).
        public static void Centered(bool on) => _k = on ? HudRect.CenteredScale(Aspect()) : 1f;
        public static HudRect Bounds(float x, float y, float w, float h) => HudRect.FromGrid(x, y, w, h, _k);
        static float X(float x) => _left ? x / 1280f * _k : HudRect.GridX(x, _k);
        static float Wd(float w) => w / 1280f * _k;

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out WinRect r);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        struct WinRect { public int Left, Top, Right, Bottom; }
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
            RectF(X(x + w / 2f), (y + h / 2f) / 720f, Wd(w), h / 720f, c);

        // A filled box on screen fractions (its centre and size), for panels drawn outside the grid.
        public static void Rect(float cx, float cy, float w, float h, Color c) => RectF(cx, cy, w, h, c);

        // Text at a pixel position on the same grid. side: what x is (the left edge, the centre, or the right edge).
        public static void TextAt(string text, float x, float y, float scale, Color c, string font = null, TextSide side = TextSide.Left) =>
            TextF(text, X(x), y / 720f, scale, c, font, side);

        // One of the game's textures over a box on the grid (false while its dictionary is still loading).
        // rotation: degrees, for an arrow that points the way a partner is.
        public static bool Sprite(string dict, string name, float x, float y, float w, float h, Color c, float rotation = 0f)
        {
            TXD.REQUEST_STREAMED_TEXTURE_DICT(dict, false);
            if (!TXD.HAS_STREAMED_TEXTURE_DICT_LOADED(dict)) return false;
            SpriteF(dict, name, X(x + w / 2f), (y + h / 2f) / 720f, Wd(w), h / 720f, rotation, c);
            return true;
        }

        // Text cut into lines of at most `width` characters, at spaces.
        public static List<string> Wrap(string text, int width)
        {
            var lines = new List<string>();
            foreach (var para in (text ?? "").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (var word in para.Split(' '))
                {
                    if (line.Length > 0 && line.Length + 1 + word.Length > width) { lines.Add(line.ToString()); line.Clear(); }
                    if (line.Length > 0) line.Append(' ');
                    line.Append(word);
                }
                lines.Add(line.ToString());
            }
            return lines;
        }

        // A panel of lines, laid out on a 1280x720 screen like the old ScaledDraw; x: where its text starts (the
        // box begins 12 px left of it), y: its first line. The top left (40, 60) unless given: the co-op menu and
        // enRage's lists; the party list sits top right.
        public static void Panel(IList<(string text, Color color)> lines, float width = 640f, float x = 40f, float y = 60f)
        {
            const float line = 22f;
            float h = line * lines.Count + 20f;
            RectF((x - 12f + width / 2f) / 1280f, (y - 10f + h / 2f) / 720f, width / 1280f, h / 720f, Color.FromArgb(190, 0, 0, 0));
            for (int i = 0; i < lines.Count; i++)
                Text(lines[i].text, x / 1280f, (y + i * line) / 720f, i == 0 ? 0.40f : 0.36f, lines[i].color);
        }
    }
}
