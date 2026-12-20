using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

// The SyncVerse look for editor panels (UI Toolkit, inline styles so it needs no USS assets and works in 2021.3 through
// Unity 6). The header band is always the dark brand surface, so the white lockup reads in both skins; everything below
// it takes its colours from the active skin. Voice and Chat use this kit through InternalsVisibleTo (Editor/AssemblyInfo.cs).
namespace SyncVerse.Editor {
    internal static class PanelStyle {
        // Brand tokens (syncverse.online): void, line-strong, ink, muted, accent.
        public static readonly Color Void = new Color32 (0x08, 0x09, 0x0b, 0xff);
        public static readonly Color LineStrong = new Color32 (0x32, 0x37, 0x41, 0xff);
        public static readonly Color Ink = new Color32 (0xe7, 0xe9, 0xee, 0xff);
        public static readonly Color BrandMuted = new Color32 (0x8a, 0x90, 0x9b, 0xff);
        public static readonly Color BrandAccent = new Color32 (0x9f, 0x87, 0xff, 0xff);

        // Spacing scale.
        public const int S1 = 4, S2 = 8, S3 = 12, S4 = 16;

        // Editor/Brand/*.png of this package, found by GUID so the panels work wherever the package lives.
        const string LockupGuid = "8817e09d2c684cd095b861ba39579d99";
        const string IconGuid = "faa1e06d220c46c09c2654d53ff49e67";

        public sealed class Palette {
            public Color Muted, Accent, Good, Warning, Bad, Card, CardBorder, Track;
            /// <summary>Text on a filled Accent/Good/Warning/Bad surface (buttons, badges): dark on the light dark-skin fills, white on the deep light-skin fills.</summary>
            public Color OnFill;
        }

        static readonly Palette DarkPalette = new Palette {
            Muted = new Color32 (0x9a, 0xa0, 0xab, 0xff),
            Accent = new Color32 (0xa8, 0x93, 0xff, 0xff),
            Good = new Color32 (0x4c, 0xc3, 0x8a, 0xff),
            Warning = new Color32 (0xf0, 0xb4, 0x29, 0xff),
            Bad = new Color32 (0xff, 0x6b, 0x6b, 0xff),
            OnFill = new Color32 (0x08, 0x09, 0x0b, 0xff),
            Card = new Color (0f, 0f, 0f, 0.18f),
            CardBorder = new Color (1f, 1f, 1f, 0.07f),
            Track = new Color (1f, 1f, 1f, 0.06f),
        };

        static readonly Palette LightPalette = new Palette {
            Muted = new Color32 (0x4f, 0x55, 0x60, 0xff),
            Accent = new Color32 (0x5b, 0x3f, 0xd6, 0xff),
            Good = new Color32 (0x1f, 0x7a, 0x4c, 0xff),
            Warning = new Color32 (0x8a, 0x5a, 0x00, 0xff),
            Bad = new Color32 (0xb4, 0x23, 0x18, 0xff),
            OnFill = Color.white,
            Card = new Color (1f, 1f, 1f, 0.45f),
            CardBorder = new Color (0f, 0f, 0f, 0.12f),
            Track = new Color (0f, 0f, 0f, 0.06f),
        };

        public static bool IsDark => EditorGUIUtility.isProSkin;
        public static Palette Colors => IsDark ? DarkPalette : LightPalette;

        static Texture2D lockup, icon;
        public static Texture2D Lockup => lockup != null ? lockup : (lockup = LoadByGuid (LockupGuid));
        public static Texture2D Icon => icon != null ? icon : (icon = LoadByGuid (IconGuid));

        static Texture2D LoadByGuid (string guid) {
            string path = AssetDatabase.GUIDToAssetPath (guid);
            return string.IsNullOrEmpty (path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D> (path);
        }

        public static GUIContent TitleContent (string title) => new GUIContent (title, Icon);

        public static Color SeverityColor (Severity severity) {
            var p = Colors;
            switch (severity) {
                case Severity.Good: return p.Good;
                case Severity.Warning: return p.Warning;
                case Severity.Bad: return p.Bad;
                default: return p.Muted;
            }
        }

        public static Color KindColor (PanelKind kind) {
            var p = Colors;
            switch (kind) {
                case PanelKind.Live: return p.Good;
                case PanelKind.Waiting: return p.Warning;
                case PanelKind.Error: return p.Bad;
                default: return p.Accent;
            }
        }

        public static Color StepColor (StepStatus status) {
            var p = Colors;
            switch (status) {
                case StepStatus.Done: return p.Good;
                case StepStatus.Error: return p.Bad;
                case StepStatus.Running: return p.Warning;
                case StepStatus.Next: return p.Accent;
                default: return p.Muted;
            }
        }

        public static string StepLabel (StepStatus status) {
            switch (status) {
                case StepStatus.Done: return "DONE";
                case StepStatus.Error: return "FIX NEEDED";
                case StepStatus.Running: return "TESTING";
                case StepStatus.Next: return "NEXT";
                default: return "LATER";
            }
        }

        // ---- building blocks ------------------------------------------------------------------------------------

        /// <summary>The window root: editor background, scroll view below a fixed header.</summary>
        public static ScrollView Root (VisualElement root, string title, string subtitle, string version) {
            root.Clear ();
            root.style.flexDirection = FlexDirection.Column;
            root.Add (Header (title, subtitle, version));
            var scroll = new ScrollView (ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            scroll.contentContainer.style.paddingTop = S2;
            scroll.contentContainer.style.paddingBottom = S3;
            root.Add (scroll);
            return scroll;
        }

        /// <summary>Dark brand band: lockup, a divider, the panel title and subtitle, and the package version on the right.</summary>
        public static VisualElement Header (string title, string subtitle, string version) {
            var band = new VisualElement ();
            band.style.flexDirection = FlexDirection.Row;
            band.style.alignItems = Align.Center;
            band.style.flexShrink = 0;
            band.style.height = 52;
            band.style.paddingLeft = S3;
            band.style.paddingRight = S3;
            band.style.backgroundColor = Void;
            band.style.borderBottomWidth = 1;
            band.style.borderBottomColor = LineStrong;

            var mark = Lockup;
            if (mark != null) {
                var img = new Image { image = mark, scaleMode = ScaleMode.ScaleToFit };
                img.style.height = 22;
                img.style.width = 22f * mark.width / mark.height;
                img.style.flexShrink = 0;
                band.Add (img);
            } else {
                var word = Text ("SyncVerse", 15, true);
                word.style.color = Ink;
                band.Add (word);
            }

            var divider = new VisualElement ();
            divider.style.width = 1;
            divider.style.height = 24;
            divider.style.marginLeft = S3;
            divider.style.marginRight = S3;
            divider.style.backgroundColor = LineStrong;
            band.Add (divider);

            var titles = new VisualElement ();
            titles.style.flexGrow = 1;
            titles.style.flexShrink = 1;
            var t = Text (title, 13, true);
            t.style.color = Ink;
            titles.Add (t);
            if (!string.IsNullOrEmpty (subtitle)) {
                var st = Text (subtitle, 11, false);
                st.style.color = BrandMuted;
                titles.Add (st);
            }
            band.Add (titles);

            if (!string.IsNullOrEmpty (version)) {
                var v = Text ("v" + version, 10, false);
                v.style.color = BrandMuted;
                v.style.flexShrink = 0;
                v.style.marginLeft = S2;
                band.Add (v);
            }
            return band;
        }

        public static Label Text (string text, int size = 12, bool bold = false) {
            var l = new Label (text);
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = 0;
            l.style.marginRight = 0;
            l.style.paddingLeft = 0;
            l.style.paddingRight = 0;
            return l;
        }

        public static Label MutedText (string text, int size = 11) {
            var l = Text (text, size, false);
            l.style.color = Colors.Muted;
            return l;
        }

        /// <summary>A section title above cards ("CONNECTION", "TRAFFIC"): small caps, muted.</summary>
        public static Label SectionTitle (string text) {
            var l = Text (text.ToUpperInvariant (), 10, true);
            l.style.color = Colors.Muted;
            l.style.marginLeft = S3 + 2;
            l.style.marginTop = S3;
            l.style.marginBottom = S1;
            l.style.letterSpacing = 0.5f;
            return l;
        }

        public static VisualElement Card () {
            var p = Colors;
            var card = new VisualElement ();
            card.style.marginLeft = S2 + 2;
            card.style.marginRight = S2 + 2;
            card.style.marginTop = S1;
            card.style.marginBottom = S1;
            card.style.paddingLeft = S3;
            card.style.paddingRight = S3;
            card.style.paddingTop = S2 + 2;
            card.style.paddingBottom = S2 + 2;
            card.style.backgroundColor = p.Card;
            SetBorder (card, 1, p.CardBorder);
            SetRadius (card, 6);
            return card;
        }

        /// <summary>A small rounded tag: coloured text on a tint of the same colour.</summary>
        public static Label Pill (string text, Color color) {
            var l = new Label (text);
            l.style.fontSize = 9;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = color;
            l.style.backgroundColor = new Color (color.r, color.g, color.b, 0.16f);
            l.style.paddingLeft = 7;
            l.style.paddingRight = 7;
            l.style.paddingTop = 2;
            l.style.paddingBottom = 2;
            l.style.marginLeft = S2;
            l.style.flexShrink = 0;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.letterSpacing = 0.4f;
            SetRadius (l, 9);
            return l;
        }

        public static void SetPill (Label pill, string text, Color color) {
            pill.text = text;
            pill.style.color = color;
            pill.style.backgroundColor = new Color (color.r, color.g, color.b, 0.16f);
        }

        /// <summary>A filled circle (status light).</summary>
        public static VisualElement Dot (Color color, int size = 8) {
            var d = new VisualElement ();
            d.style.width = size;
            d.style.height = size;
            d.style.flexShrink = 0;
            d.style.backgroundColor = color;
            SetRadius (d, size / 2f);
            return d;
        }

        /// <summary>Numbered circle for wizard steps.</summary>
        public static Label Badge (string text, Color color, bool filled) {
            var l = new Label (text);
            l.style.width = 22;
            l.style.height = 22;
            l.style.flexShrink = 0;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.fontSize = 11;
            l.style.marginRight = S3 - 2;
            l.style.paddingLeft = 0;
            l.style.paddingRight = 0;
            l.style.color = filled ? Colors.OnFill : color;
            l.style.backgroundColor = filled ? color : Color.clear;
            SetBorder (l, 1.5f, color);
            SetRadius (l, 11);
            return l;
        }

        public static Button PrimaryButton (string text, Action onClick, string tooltip = null) {
            var b = new Button (onClick) { text = text, tooltip = tooltip ?? string.Empty };
            var accent = Colors.Accent;
            b.style.backgroundColor = accent;
            b.style.color = Colors.OnFill;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.height = 26;
            b.style.paddingLeft = S3;
            b.style.paddingRight = S3;
            b.style.marginLeft = 0;
            b.style.marginRight = S2;
            SetBorder (b, 0, Color.clear);
            SetRadius (b, 4);
            return b;
        }

        public static Button SecondaryButton (string text, Action onClick, string tooltip = null) {
            var b = new Button (onClick) { text = text, tooltip = tooltip ?? string.Empty };
            b.style.height = 26;
            b.style.paddingLeft = S3;
            b.style.paddingRight = S3;
            b.style.marginLeft = 0;
            b.style.marginRight = S2;
            SetRadius (b, 4);
            return b;
        }

        public static VisualElement HRow () {
            var r = new VisualElement ();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }

        public static VisualElement Spacer (int height = S2) {
            var s = new VisualElement ();
            s.style.height = height;
            s.style.flexShrink = 0;
            return s;
        }

        /// <summary>
        /// The empty / waiting / error banner: a card with a coloured edge, a title, the message (the fix, in words) and at
        /// most one button. <paramref name="onAction"/> may be null.
        /// </summary>
        public static VisualElement StateBanner (PanelState state, Action onAction) {
            var color = KindColor (state.Kind);
            var card = Card ();
            card.style.borderLeftWidth = 3;
            card.style.borderLeftColor = color;
            card.style.paddingLeft = S3;

            var top = HRow ();
            top.Add (Dot (color, 9));
            var title = Text (state.Title, 13, true);
            title.style.marginLeft = S2;
            title.style.flexGrow = 1;
            title.style.flexShrink = 1;
            top.Add (title);
            top.Add (Pill (KindLabel (state.Kind), color));
            card.Add (top);

            if (!string.IsNullOrEmpty (state.Message)) {
                var msg = Text (state.Message, 12, false);
                msg.style.marginTop = S1 + 2;
                msg.style.marginLeft = S2 + 9;
                card.Add (msg);
            }
            if (state.Action != PanelAction.None && onAction != null) {
                var row = HRow ();
                row.style.marginTop = S2 + 2;
                row.style.marginLeft = S2 + 9;
                row.Add (PrimaryButton (string.IsNullOrEmpty (state.ActionLabel) ? "Fix" : state.ActionLabel, onAction));
                card.Add (row);
            }
            return card;
        }

        public static string KindLabel (PanelKind kind) {
            switch (kind) {
                case PanelKind.Live: return "LIVE";
                case PanelKind.Waiting: return "CONNECTING";
                case PanelKind.Error: return "ERROR";
                default: return "IDLE";
            }
        }

        /// <summary>A label / value line with an optional status light and a tooltip on the whole line.</summary>
        public sealed class StatRow : VisualElement {
            readonly Label label, value;
            readonly VisualElement dot;

            public StatRow () {
                style.flexDirection = FlexDirection.Row;
                style.alignItems = Align.Center;
                style.minHeight = 20;
                style.paddingTop = 1;
                style.paddingBottom = 1;
                label = MutedText (string.Empty, 12);
                label.style.width = 132;
                label.style.flexShrink = 0;
                Add (label);
                dot = Dot (Colors.Muted, 7);
                dot.style.marginRight = 6;
                Add (dot);
                value = Text (string.Empty, 12, false);
                value.style.flexGrow = 1;
                value.style.flexShrink = 1;
                Add (value);
            }

            public void Set (DiagnosticsRow row) {
                label.text = row.Label;
                value.text = row.Value;
                tooltip = row.Tooltip ?? string.Empty;
                bool show = row.Severity != Severity.Neutral;
                dot.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (show) dot.style.backgroundColor = SeverityColor (row.Severity);
                value.style.color = row.Severity == Severity.Bad ? SeverityColor (Severity.Bad) : StyleKeyword.Null;
            }
        }

        /// <summary>A tiny bar chart of a <see cref="History"/> (60 bars, newest on the right), with a caption and the latest value.</summary>
        public sealed class Bars : VisualElement {
            readonly VisualElement track;
            readonly VisualElement[] bars;
            readonly Label caption, latest;
            readonly Color color;
            readonly float minScale;

            public Bars (string title, Color color, int capacity, float minScale, string tooltipText) {
                this.color = color;
                this.minScale = minScale;
                tooltip = tooltipText ?? string.Empty;
                style.flexGrow = 1;
                style.flexBasis = 0;
                style.marginRight = S2;

                var head = HRow ();
                caption = MutedText (title, 10);
                caption.style.flexGrow = 1;
                head.Add (caption);
                latest = Text (string.Empty, 10, true);
                latest.style.color = color;
                head.Add (latest);
                Add (head);

                track = new VisualElement ();
                track.style.flexDirection = FlexDirection.Row;
                track.style.alignItems = Align.FlexEnd;
                track.style.height = 34;
                track.style.marginTop = 3;
                track.style.backgroundColor = Colors.Track;
                SetRadius (track, 3);
                track.style.paddingLeft = 2;
                track.style.paddingRight = 2;
                track.style.paddingTop = 2;
                track.style.overflow = Overflow.Hidden;
                bars = new VisualElement[capacity];
                for (int i = 0; i < capacity; i++) {
                    var b = new VisualElement ();
                    b.style.flexGrow = 1;
                    b.style.flexBasis = 0;
                    b.style.marginRight = i == capacity - 1 ? 0 : 1;
                    b.style.height = 0;
                    b.style.backgroundColor = color;
                    SetRadius (b, 1);
                    track.Add (b);
                    bars[i] = b;
                }
                Add (track);
            }

            public void Set (History history, string latestText) {
                float max = Mathf.Max (minScale, history.Max ());
                int offset = bars.Length - history.Count;
                for (int i = 0; i < bars.Length; i++) {
                    int h = i - offset;
                    float v = h >= 0 ? history[h] : 0f;
                    bars[i].style.height = Length.Percent (Mathf.Clamp01 (v / max) * 100f);
                    bars[i].style.backgroundColor = new Color (color.r, color.g, color.b, h == history.Count - 1 ? 1f : 0.55f);
                }
                latest.text = latestText ?? string.Empty;
            }
        }

        /// <summary>A horizontal level meter (0..1) with an optional marker tick (a threshold).</summary>
        public sealed class Meter : VisualElement {
            readonly VisualElement fill;
            VisualElement marker;

            public Meter (int height = 10) {
                style.height = height;
                style.flexGrow = 1;
                style.backgroundColor = Colors.Track;
                SetRadius (this, height / 2f);
                style.overflow = Overflow.Hidden;
                fill = new VisualElement ();
                fill.style.height = Length.Percent (100);
                fill.style.width = 0;
                SetRadius (fill, height / 2f);
                Add (fill);
            }

            public void Set (float value01, Color color) {
                fill.style.width = Length.Percent (Mathf.Clamp01 (value01) * 100f);
                fill.style.backgroundColor = color;
            }

            /// <summary>Shows a 2 px tick at <paramref name="at01"/> (for example the voice activity threshold); negative hides it.</summary>
            public void SetMarker (float at01, Color color) {
                if (marker == null) {
                    marker = new VisualElement ();
                    marker.style.position = Position.Absolute;
                    marker.style.top = 0;
                    marker.style.bottom = 0;
                    marker.style.width = 2;
                    Add (marker);
                }
                marker.style.display = at01 < 0 ? DisplayStyle.None : DisplayStyle.Flex;
                marker.style.left = Length.Percent (Mathf.Clamp01 (at01) * 100f);
                marker.style.backgroundColor = color;
            }
        }

        public static void SetBorder (VisualElement e, float width, Color color) {
            e.style.borderLeftWidth = width;
            e.style.borderRightWidth = width;
            e.style.borderTopWidth = width;
            e.style.borderBottomWidth = width;
            e.style.borderLeftColor = color;
            e.style.borderRightColor = color;
            e.style.borderTopColor = color;
            e.style.borderBottomColor = color;
        }

        public static void SetRadius (VisualElement e, float radius) {
            e.style.borderTopLeftRadius = radius;
            e.style.borderTopRightRadius = radius;
            e.style.borderBottomLeftRadius = radius;
            e.style.borderBottomRightRadius = radius;
        }
    }
}
