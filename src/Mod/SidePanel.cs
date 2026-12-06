// The co-op menu's side panel ([Gameplay] not a setting; part of the menu): a narrow panel against the left edge
// of the screen, the world visible beside it, in the game's own materials: its ink brush behind, its header plaque,
// its red selection frame, its tick boxes and scroll arrows, its title and body fonts. Laid out on the 1280x720 grid:
// header, status line, tabs with dots, the list, what the chosen row does, and the keys. The game lines the text up
// (centred and right-aligned), so nothing here guesses a line's width. Layout rules (which rows show, where a value
// starts, cutting a long name) are in src/Net/MenuLayout.cs; this file only draws.
// The menu's clicks and keys: SidePanel.Play, one sound per press (HUD_PLAYER_MENU; HUD_SHOP_SOUNDSET is the fallback
// the mod already used if a player reports the set is silent).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class SidePanel
    {
        public enum RowState { Normal, Chosen, Off, Alert }
        public enum Sound { None, Open, Select, Back, Up, Down, TabLeft, TabRight }

        // Layout on the 1280x720 grid: a 400 px panel at the left, 648 high.
        const float X0 = 36f, Y0 = 36f, W = 400f, H = 648f, Pad = 24f;
        const float HeaderH = 64f, RowH = 28f, ListBottom = Y0 + H - 176f;
        const int MaxRows = 11, MaxNoteLines = 3;

        internal static readonly Color Cream = Color.FromArgb(255, 237, 233, 223), Text = Color.FromArgb(255, 220, 216, 206),
                              Dim = Color.FromArgb(255, 148, 143, 134), Faint = Color.FromArgb(255, 104, 100, 94),
                              Red = Color.FromArgb(255, 176, 26, 24), Back = Color.FromArgb(238, 10, 9, 8),
                              Glass = Color.FromArgb(140, 10, 9, 8), Chosen = Color.FromArgb(200, 58, 55, 50),
                              KeyCap = Color.FromArgb(255, 214, 211, 204), KeyText = Color.FromArgb(255, 22, 21, 19),
                              RuleC = Color.FromArgb(255, 79, 75, 69), Plaque = Color.FromArgb(255, 26, 24, 21),
                              Frame = Color.FromArgb(255, 204, 0, 0);
        const string SoundSet = "HUD_PLAYER_MENU";

        // Rough text widths on the grid, per character at scale 1 (the game has no text measuring native we use).
        // Only button sizes, footer spacing and how many characters fit still use them; the game lines text up.
        const float BodyEm = 22f;
        public static float Width(string text, float scale, float em) => (text ?? "").Length * em * scale;

        // One line of text's width per character at scale 1: the game's body font, or the wider plain one.
        static float Em() => Visuals.GameFont ? BodyEm : BodyEm * 1.25f;

        static int WrapChars => Visuals.GameFont ? 56 : 44;

        static float _y;   // the next row's top
        static int _noteLines;
        static readonly Glide FrameY = new Glide(40f);   // the red selection frame eases to its row in about 120 ms
        static int _lastTab = -1;
        static readonly Pulse Page = new Pulse();        // a tab or page change: rows slide in from the side moved to
        static int _pageFrom;
        static readonly Pulse TickPop = new Pulse();     // a switch flipping: its tick grows into place
        static readonly Pulse RowMove = new Pulse();     // the cursor moving: the details fade in
        static readonly Glide DotX = new Glide(40f);     // the current-tab dot easing to its place

        /// <summary>The chosen row changed: the details fade in.</summary>
        public static void RowMoved() => RowMove.Start(Environment.TickCount);

        /// <summary>The tab or Settings page changed by dir (-1 left, +1 right): the rows slide in from that side.</summary>
        public static void PageChanged(int dir)
        {
            _pageFrom = dir < 0 ? 1 : -1;   // the new rows come from the side we moved toward
            Page.Start(Environment.TickCount);
        }

        /// <summary>A switch just flipped: its tick grows into place.</summary>
        public static void Flipped() => TickPop.Start(Environment.TickCount);

        /// <summary>How far the rows sit from their place now (px): the slide's last few frames.</summary>
        static float SlideX(int spread) => (1f - Page.At(Environment.TickCount, 150, Visuals.Animations)) * spread * _pageFrom;

        public static void Play(Sound s)
        {
            string name = s == Sound.Open ? "MENU_ENTER" : s == Sound.Select ? "SELECT" : s == Sound.Back ? "BACK"
                        : s == Sound.Up ? "NAV_UP" : s == Sound.Down ? "NAV_DOWN" : s == Sound.TabLeft ? "NAV_LEFT"
                        : s == Sound.TabRight ? "NAV_RIGHT" : null;
            if (name != null) AUDIO.PLAY_SOUND_FRONTEND(name, SoundSet, true, 0);
        }

        public static void Begin()
        {
            _motion = Ui.Motion("menu", SlideFrom.Left);
            Ui.LeftSide(true);
            Backdrop(X0, Y0, W, H);
            _y = Y0 + HeaderH;
            _noteLines = 0;
        }

        public static void End() { _motion.Dispose(); Ui.LeftSide(false); }

        static Ui.UiMotion _motion;

        /// <summary>The panel's own materials behind a box: the game's ink brush edge, its dark glass inside. Shared
        /// with the F10 party panel so both look the same; the brush stays a plain dark box until it loads.</summary>
        public static void Backdrop(float x, float y, float w, float h)
        {
            bool ink = Ui.Sprite("generic_textures", "inkroller_1a", x - 16f, y - 12f, w + 32f, h + 24f, Back);
            Ui.Box(x, y, w, h, ink ? Glass : Back);
        }

        public static void Header(string title)
        {
            // A short name (cut at 18 characters, the width of the plaque) reads as the game's own menu titles.
            HeaderBar(MenuLayout.Fit(title, 18), X0, Y0, W, HeaderH, 0.62f, 16f);
        }

        /// <summary>The game's header plaque with a centred title. textY: the title's top, from the plaque's top.</summary>
        public static void HeaderBar(string title, float x, float y, float w, float h, float scale, float textY)
        {
            Ui.Sprite("generic_textures", "menu_header_1a", x, y, w, h, Plaque);
            Ui.TextAt(title, x + w / 2f, y + textY, scale, Cream, Ui.TitleFont, TextSide.Centre);
        }

        /// <summary>The line under the title: who's here, or what the last action did. Two lines at most.</summary>
        public static void Status(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            float y = _y + 2f;
            foreach (var l in Ui.Wrap(line, WrapChars).Take(2)) { Ui.TextAt(l, X0 + Pad, y, 0.28f, Dim, Ui.BodyFont); y += 17f; }
            _y = Math.Max(_y + 36f, y + 4f);
        }

        /// <summary>The tabs: the open one's name between the Q and E caps, a dot for each tab under it. title: what to
        /// show instead of the tab's name (a Settings page).</summary>
        public static void Tabs(string[] names, int current, string title = null)
        {
            if (current != _lastTab) { _lastTab = current; FrameY.Snap(); }   // a new tab's rows are a new page, not a move
            float y = _y;
            Cap(PadInput.Label("Q", "LB"), X0 + Pad, y - 2f);
            Cap(PadInput.Label("E", "RB"), X0 + W - Pad - 24f, y - 2f);
            string open = title ?? names[Math.Max(0, Math.Min(current, names.Length - 1))];
            Ui.TextAt(open, X0 + W / 2f, y, 0.40f, Cream, Ui.TitleFont, TextSide.Centre);
            float total = names.Length * 13f, dx = X0 + (W - total) / 2f + 3f;
            for (int i = 0; i < names.Length; i++)
            {
                if (i != current) { Ui.Box(dx + i * 13f, y + 26f, 7f, 7f, Faint); continue; }
                // The open tab's dot eases to its place, so a change reads as a move rather than a jump.
                float gx = DotX.Update(dx + i * 13f, Environment.TickCount, Visuals.Animations);
                Ui.Box(gx, y + 26f, 7f, 7f, Cream);
            }
            _y = y + 44f;
        }

        /// <summary>The top line of the list, its bottom line, and the arrows that show rows continue past either
        /// edge. Draws both lines at once, so the list never covers the description below it. Returns the rows to
        /// draw, last not included.</summary>
        public static (int first, int last) BeginList(int selected, int count)
        {
            float top = _y;
            int rows = MenuLayout.RowsThatFit(top + 12f, ListBottom, RowH, MaxRows);
            var (first, last) = MenuLayout.Window(selected, count, rows);
            Rule(top, first > 0, "scroller_arrow_top");
            Rule(ListBottom, last < count, "scroller_arrow_bottom");
            if (first > 0 || last < count)
            {
                int at = Math.Max(0, Math.Min(selected, count - 1)) + 1;
                Ui.TextAt($"{at} of {count}", X0 + W - Pad, Y0 + H - 166f, 0.27f, Dim, Ui.BodyFont, TextSide.Right);
            }
            _y = top + 12f;
            return (first, last);
        }

        // A line across the panel; with an arrow, the line leaves a gap for it and the arrow fills the gap.
        static void Rule(float y, bool arrow, string name)
        {
            float x0 = X0 + Pad, x1 = X0 + W - Pad, mid = X0 + W / 2f;
            if (!arrow) { Ui.Box(x0, y, x1 - x0, 1f, RuleC); return; }
            Ui.Box(x0, y, mid - 13f - x0, 1f, RuleC);
            Ui.Box(mid + 13f, y, x1 - mid - 13f, 1f, RuleC);
            if (!Ui.Sprite("menu_textures", name, mid - 10f, y - 7.5f, 20f, 16f, Cream)) Ui.Box(mid - 13f, y, 26f, 1f, RuleC);
        }

        /// <summary>A note above the list (a search, an error): wrapped, at most MaxNoteLines in all.</summary>
        public static void Note(string text)
        {
            if (string.IsNullOrEmpty(text) || _noteLines >= MaxNoteLines) return;
            foreach (var l in Ui.Wrap(text, WrapChars))
            {
                if (_noteLines >= MaxNoteLines) break;
                _noteLines++;
                Ui.TextAt(l, X0 + Pad, _y, 0.26f, Dim, Ui.BodyFont);
                _y += 16f;
            }
            _y += 2f;
        }
        /// <summary>One row: its name, and its value on the right, or a tick box for a setting.</summary>
        public static void Row(string name, string value, RowState state, bool? tick = null)
        {
            float y = _y;
            _y += RowH;
            if (state == RowState.Chosen)
            {
                // The game's crafting-menu selection: a dark row with its red ink frame around it. The frame eases to
                // the row (the dark row stays put: passing it over the rows above would cover their text).
                float bx = X0 + 8f, bw = W - 16f, bh = RowH - 2f;
                float gy = FrameY.Update(y, Ui.Now, Visuals.Animations);
                Ui.Sprite("generic_textures", "selection_box_bg_1d", bx, y, bw, bh, Chosen);
                bool ink = Ui.Sprite("menu_textures", "crafting_highlight_l", bx - 8.5f, gy - 0.5f, 13f, bh + 1f, Frame);
                ink &= Ui.Sprite("menu_textures", "crafting_highlight_r", bx + bw - 4.5f, gy - 0.5f, 13f, bh + 1f, Frame);
                ink &= Ui.Sprite("menu_textures", "crafting_highlight_t", bx - 2.5f, gy - 2.5f, bw + 5f, 10f, Frame);
                ink &= Ui.Sprite("menu_textures", "crafting_highlight_b", bx - 2.5f, gy + bh - 10f, bw + 5f, 10f, Frame);
                if (!ink) { Ui.Box(bx, y, bw, bh, Chosen); Ui.Box(bx, y, 3f, bh, Red); }
            }
            var c = state == RowState.Off ? Faint : state == RowState.Alert ? Red : state == RowState.Chosen ? Cream : Text;
            float slide = SlideX(12);
            string v = value == null ? null : MenuLayout.Fit(value, 18);
            float vw = v == null ? 0f : Width(v, 0.30f, Em());
            if (tick != null) vw = Math.Max(18f, vw);   // the box takes the value's place, or the word until it loads
            int nameMax = Math.Max(10, (int)((W - 2f * Pad - 16f - vw) / (Em() * 0.32f)));
            Ui.TextAt(MenuLayout.Fit(name, nameMax), X0 + Pad + 8f + slide, y + 4f, 0.32f, c, Ui.BodyFont);
            if (tick == null)
            {
                if (v == null) return;
                // A "more" arrow sits centred on the tick box beside it, not on the line of text.
                float vy = v == ">" ? y + 8f : y + 4f;
                Ui.TextAt(v, X0 + W - Pad - 8f, vy, 0.30f, state == RowState.Chosen ? Cream : Dim, Ui.BodyFont, TextSide.Right);
                return;
            }
            // The tick box; until its dictionary loads, the value's word says the same thing. A flip grows the tick
            // from 1.3x into its place.
            var tc = state == RowState.Chosen ? Cream : Text;
            float size = 18f * (1.3f - 0.3f * TickPop.At(Environment.TickCount, 120, Visuals.Animations));
            float tx = X0 + W - Pad - 8f - 18f, ty = y + 4f - (size - 18f) / 2f;
            bool box = Ui.Sprite("generic_textures", "tick_box", tx, y + 4f, 18f, 18f, tc);
            if (box && tick.Value) Ui.Sprite("generic_textures", "tick", tx - (size - 18f) / 2f, ty, size, size, tc);
            if (!box) Ui.TextAt(v ?? (tick.Value ? "On" : "Off"), X0 + W - Pad - 8f, y + 4f, 0.30f, state == RowState.Chosen ? Cream : Dim, Ui.BodyFont, TextSide.Right);
        }

        // Details' heading: as much of the row's name as fits beside the position counter.
        static int HeadChars => Visuals.GameFont ? 34 : 28;

        /// <summary>What the chosen row does. Sits above the footer, wherever the list ended.</summary>
        public static void Details(string title, string body)
        {
            float top = Y0 + H - 166f;
            Ui.TextAt(MenuLayout.Fit(title, HeadChars), X0 + Pad, top, 0.38f, Cream, Ui.TitleFont);
            // A row moved: its words fade in instead of switching, the game's own settings doing the same.
            float a = RowMove.At(Environment.TickCount, 100, Visuals.Animations);
            var col = a >= 1f ? Text : Color.FromArgb(Text.A, (int)(Text.R * a), (int)(Text.G * a), (int)(Text.B * a));
            float by = top + 26f;
            foreach (var line in Ui.Wrap(body, WrapChars).Take(4)) { Ui.TextAt(line, X0 + Pad, by, 0.27f, col, Ui.BodyFont); by += 18f; }
        }

        /// <summary>The keys along the bottom, the version at the left when it fits.</summary>
        public static void Footer(IList<(string what, string key)> keys, string version)
        {
            float fy = Y0 + H - 34f;
            Ui.Box(X0 + Pad, fy - 12f, W - 2f * Pad, 1f, RuleC);
            if (keys.Count <= 2) Ui.TextAt(version, X0 + Pad, fy, 0.24f, Faint, Ui.BodyFont);
            float fx = X0 + W - Pad;
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                float cw = Cap(keys[i].key, 0f, 0f, draw: false);
                fx -= cw;
                Cap(keys[i].key, fx, fy - 3f);
                float descRight = fx - 6f;
                Ui.TextAt(keys[i].what, descRight, fy - 1f, 0.26f, Dim, Ui.BodyFont, TextSide.Right);
                fx = descRight - Width(keys[i].what, 0.26f, FooterEm) - 14f;
            }
        }

        // The footer's text is a little narrower than the body's; 20 measures closest, 25 in the plain font.
        static float FooterEm => Visuals.GameFont ? 20f : 25f;

        const float CapW = 22f, CapH = 20f;

        // The pad's own shapes: a face button is round, a D-pad direction a cross. A keyboard key stays a box.
        static readonly string[] Face = { "A", "B", "X", "Y" };
        static bool IsFace(string key) => Array.IndexOf(Face, key) >= 0;
        static bool IsDpad(string key) => key.StartsWith("DPAD", StringComparison.Ordinal);

        // A key cap (parchment, dark letters), the letter centred both ways; returns its width.
        // draw false: its width only, for laying out the row.
        static float Cap(string key, float x, float y, bool draw = true)
        {
            if (IsDpad(key)) { if (draw) Cross(key, x, y); return CapW; }
            float s = key.Length == 1 ? 0.30f : 0.24f;
            float w = IsFace(key) ? CapW : Math.Max(CapW, 14f + Width(key, s, Em()));
            if (!draw) return w;
            if (IsFace(key)) Circle(x, y - 1f, CapW, KeyCap);
            else Ui.Box(x, y, w, CapH, KeyCap);
            Ui.TextAt(key, x + w / 2f, y + (key.Length == 1 ? 2f : 4f), s, KeyText, Ui.TitleFont, TextSide.Centre);
            return w;
        }

        // A filled circle from thin bars: the game has no round cap texture the mod loads. Each bar's sides and the
        // top and bottom bars get a soft edge, so the width changes read as a curve instead of a staircase.
        static void Circle(float x, float y, float d, Color c)
        {
            const int Bars = 26;
            float bh = d / Bars;
            var feather = Color.FromArgb(c.A * 2 / 5, c);
            var cap = Color.FromArgb(c.A * 3 / 4, c);
            for (int i = 0; i < Bars; i++)
            {
                float t = (i + 0.5f) / Bars * 2f - 1f;
                float w = d * (float)Math.Sqrt(1f - t * t), left = x + (d - w) / 2f;
                Ui.Box(left, y + i * bh, w, bh + 0.4f, i == 0 || i == Bars - 1 ? cap : c);
                Ui.Box(left - 0.6f, y + i * bh, 0.6f, bh + 0.4f, feather);
                Ui.Box(left + w, y + i * bh, 0.6f, bh + 0.4f, feather);
            }
        }

        // A D-pad cross: the arms the key names in cream, the rest grey, as the game's HUD draws them.
        static void Cross(string key, float x, float y)
        {
            const float Arm = 6f;
            float cx = x + CapW / 2f, cy = y + CapH / 2f;
            bool up = key == "DPAD_UD" || key.EndsWith("UP", StringComparison.Ordinal);
            bool down = key == "DPAD_UD" || key.EndsWith("DOWN", StringComparison.Ordinal);
            bool left = key == "DPAD_LR" || key.EndsWith("LEFT", StringComparison.Ordinal);
            bool right = key == "DPAD_LR" || key.EndsWith("RIGHT", StringComparison.Ordinal);
            Ui.Box(cx - Arm / 2f, cy - CapH / 2f, Arm, CapH, Faint);
            Ui.Box(cx - CapW / 2f, cy - Arm / 2f, CapW, Arm, Faint);
            if (up) Ui.Box(cx - Arm / 2f, cy - CapH / 2f, Arm, CapH / 2f, Cream);
            if (down) Ui.Box(cx - Arm / 2f, cy, Arm, CapH / 2f, Cream);
            if (left) Ui.Box(cx - CapW / 2f, cy - Arm / 2f, CapW / 2f, Arm, Cream);
            if (right) Ui.Box(cx, cy - Arm / 2f, CapW / 2f, Arm, Cream);
        }
    }
}
