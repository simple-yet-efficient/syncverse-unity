using UnityEditor;
using UnityEngine;

namespace SyncVerse.Editor {
    /// <summary>
    /// SyncVerse > Welcome: says that Simple Yet Efficient (SyE) sponsors SyncVerse and keeps it free, and lists the
    /// other SyE products. Opens once per machine after the package is first imported; reopen it from the menu.
    /// No network calls and no tracking: links open in the browser.
    /// To turn it off everywhere: add SYNCVERSE_NO_WELCOME to Scripting Define Symbols.
    /// It never opens in batch mode (CI, command-line builds).
    /// </summary>
    public sealed class SyEWelcomeWindow : EditorWindow {
        internal const string ShownKey = "SyncVerse.Welcome.v1.Shown";
        internal const string SyESite = "https://simpleyetefficient.online";

        internal struct Product {
            public string Name, Line, Url;
            public bool Paid;
            public Product (string name, bool paid, string line, string url) { Name = name; Paid = paid; Line = line; Url = url; }
        }

        internal static readonly Product[] Products = {
            new Product ("Biometrics Authentication", true, "Face ID, Touch ID and Android biometrics in Unity with one call.", SyESite + "/marketplace/biometrics-authentication"),
            new Product ("Google Sign-In for Unity", true, "Google sign-in on Android, iOS, WebGL and desktop through one API.", SyESite + "/marketplace/google-sign-in"),
            new Product ("REST Express", true, "Import a Postman collection and generate a C# API client.", SyESite + "/marketplace/rest-express"),
            new Product ("Scene Compass", false, "Measure, bookmark and jump around Unity scenes.", SyESite + "/marketplace/scene-compass"),
            new Product ("Mafia Night", false, "Free party game: talk, accuse and vote around the campfire.", "https://mafia.syncverse.online"),
            new Product ("Flaming Potato", false, "Free party game: pass the glowing bomb before it blows.", "https://hotpotato.syncverse.online"),
            new Product ("Shootout Night", false, "Free game: penalty shootouts against friends or the computer.", "https://penalty.syncverse.online"),
            new Product ("Duskbolt", false, "Free game: rooftop light-tag at dusk.", "https://duskbolt.syncverse.online"),
        };

        static Texture2D syeIcon;
        static Texture2D SyEIcon => syeIcon != null ? syeIcon : (syeIcon = AssetDatabase.LoadAssetAtPath<Texture2D> ("Packages/com.syncverse.unity/Editor/Brand/SyEIcon.png"));

        GUIStyle title, body, muted, vision, productName, tag, hint;
        Vector2 scroll;

        [MenuItem ("SyncVerse/Welcome", false, 0)]
        public static void Open () {
            var window = GetWindow<SyEWelcomeWindow> ();
            window.titleContent = SyncVerseBrand.Title ("Welcome");
            window.minSize = new Vector2 (440, 560);
        }

#if !SYNCVERSE_NO_WELCOME
        [InitializeOnLoadMethod]
        static void OpenOnFirstImport () {
            if (Application.isBatchMode || EditorPrefs.GetBool (ShownKey, false)) return;
            EditorApplication.delayCall += () => {
                if (EditorPrefs.GetBool (ShownKey, false)) return;
                EditorPrefs.SetBool (ShownKey, true);
                Open ();
            };
        }
#endif

        void OnEnable () {
            titleContent = SyncVerseBrand.Title ("Welcome");
        }

        void Styles () {
            if (title != null) return;
            title = new GUIStyle (EditorStyles.boldLabel) { fontSize = 18, wordWrap = true };
            body = new GUIStyle (EditorStyles.label) { wordWrap = true, richText = false };
            muted = new GUIStyle (body);
            muted.normal.textColor = EditorGUIUtility.isProSkin ? SyncVerseBrand.Muted : new Color (0.35f, 0.36f, 0.4f);
            vision = new GUIStyle (EditorStyles.boldLabel) { fontSize = 14 };
            vision.normal.textColor = SyncVerseBrand.Accent;
            productName = new GUIStyle (EditorStyles.boldLabel);
            tag = new GUIStyle (EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleRight };
            hint = new GUIStyle (EditorStyles.miniLabel) { wordWrap = true };
        }

        void OnGUI () {
            Styles ();
            SyncVerseBrand.Header ("Welcome");
            scroll = EditorGUILayout.BeginScrollView (scroll);
            GUILayout.Space (10);

            GUILayout.Label ("Welcome to SyncVerse for Unity", title);
            GUILayout.Space (6);
            using (new EditorGUILayout.HorizontalScope ()) {
                if (SyEIcon != null) GUILayout.Label (SyEIcon, GUILayout.Width (36), GUILayout.Height (36));
                GUILayout.Label ("This package is free. Simple Yet Efficient (SyE) sponsors it and keeps it free.", body);
            }
            GUILayout.Space (8);
            GUILayout.Label ("Do one thing. Do it well.", vision);
            GUILayout.Label ("SyE is a small studio. We make SyncVerse multiplayer, free party games, and small Unity plugins that each solve one problem and get out of the way.", muted);

            GUILayout.Space (14);
            GUILayout.Label ("More from SyE", EditorStyles.boldLabel);
            foreach (var p in Products) {
                using (new EditorGUILayout.VerticalScope (EditorStyles.helpBox)) {
                    using (new EditorGUILayout.HorizontalScope ()) {
                        GUILayout.Label (p.Name, productName);
                        GUILayout.FlexibleSpace ();
                        var old = GUI.contentColor;
                        if (p.Paid) GUI.contentColor = SyncVerseBrand.Accent;
                        GUILayout.Label (p.Paid ? "PAID" : "FREE", tag, GUILayout.Width (44));
                        GUI.contentColor = old;
                    }
                    GUILayout.Label (p.Line, muted);
                    if (EditorGUILayout.LinkButton (p.Url.Replace ("https://", ""))) Application.OpenURL (p.Url);
                }
            }
            EditorGUILayout.EndScrollView ();

            GUILayout.Space (6);
            using (new EditorGUILayout.HorizontalScope ()) {
                if (GUILayout.Button ("Get started: Cloud Setup", GUILayout.Height (28))) {
                    CloudSetupWindow.Open ();
                    Close ();
                    GUIUtility.ExitGUI ();
                }
                if (GUILayout.Button ("See all SyE products", GUILayout.Height (28), GUILayout.Width (160))) Application.OpenURL (SyESite);
            }
            GUILayout.Label ("Opens once per machine. Reopen from SyncVerse > Welcome. To turn it off for a whole team, add SYNCVERSE_NO_WELCOME to Scripting Define Symbols.", hint);
            GUILayout.Space (4);
        }
    }
}
