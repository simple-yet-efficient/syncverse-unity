using UnityEditor;
using UnityEngine;

namespace SyncVerse.Editor {
    /// <summary>
    /// The syncverse.online brand in the editor: the lens mark, the wordmark lockup and the dark surface with the
    /// Phase violet accent. Colours match the web theme tokens (void, line-strong, ink, muted, accent).
    /// Images live in Editor/Brand; the wordmark is a PNG so the editor does not need the Geist font.
    /// </summary>
    public static class SyncVerseBrand {
        const string Root = "Packages/com.syncverse.unity/Editor/Brand/";

        public static readonly Color Void = new Color32 (0x08, 0x09, 0x0b, 0xff);
        public static readonly Color LineStrong = new Color32 (0x32, 0x37, 0x41, 0xff);
        public static readonly Color Ink = new Color32 (0xe7, 0xe9, 0xee, 0xff);
        public static readonly Color Muted = new Color32 (0x8a, 0x90, 0x9b, 0xff);
        public static readonly Color Accent = new Color32 (0x9f, 0x87, 0xff, 0xff);

        static Texture2D icon, lockup;
        static GUIStyle wordStyle, subtitleStyle;

        /// <summary>The app icon tile (void square, lens mark). Used for window tabs and script icons.</summary>
        public static Texture2D Icon => icon != null ? icon : (icon = Load ("SyncVerseIcon.png"));

        /// <summary>Mark and "SyncVerse" wordmark in ink, for dark backgrounds only.</summary>
        public static Texture2D Lockup => lockup != null ? lockup : (lockup = Load ("SyncVerseLockup.png"));

        static Texture2D Load (string file) => AssetDatabase.LoadAssetAtPath<Texture2D> (Root + file);

        public static GUIContent Title (string text) => new GUIContent (text, Icon);

        /// <summary>Full-width dark header band with the lockup and an optional subtitle. Call first in OnGUI.</summary>
        public static void Header (string subtitle = null) {
            const float height = 44f, lockupHeight = 20f, pad = 12f;
            Rect band = GUILayoutUtility.GetRect (0f, height, GUILayout.ExpandWidth (true));
            band.x = 0f;
            band.width = EditorGUIUtility.currentViewWidth;
            if (Event.current.type != EventType.Repaint) return;

            EditorGUI.DrawRect (band, Void);
            EditorGUI.DrawRect (new Rect (band.x, band.yMax - 1f, band.width, 1f), LineStrong);

            float x = band.x + pad;
            Texture2D mark = Lockup;
            if (mark != null) {
                float w = lockupHeight * mark.width / mark.height;
                GUI.DrawTexture (new Rect (x, band.y + (height - lockupHeight) / 2f, w, lockupHeight), mark, ScaleMode.ScaleToFit, true);
                x += w + 10f;
            } else {
                if (wordStyle == null) {
                    wordStyle = new GUIStyle (EditorStyles.boldLabel) { fontSize = 15, alignment = TextAnchor.MiddleLeft };
                    wordStyle.normal.textColor = Ink;
                }
                var word = new GUIContent ("SyncVerse");
                float w = wordStyle.CalcSize (word).x;
                GUI.Label (new Rect (x, band.y, w, height), word, wordStyle);
                x += w + 10f;
            }

            if (!string.IsNullOrEmpty (subtitle)) {
                if (subtitleStyle == null) {
                    subtitleStyle = new GUIStyle (EditorStyles.label) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
                    subtitleStyle.normal.textColor = Muted;
                }
                GUI.Label (new Rect (x, band.y, Mathf.Max (0f, band.xMax - x - pad), height), subtitle, subtitleStyle);
            }
        }
    }
}
