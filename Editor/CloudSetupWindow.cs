using System.IO;
using UnityEditor;
using UnityEngine;

namespace SyncVerse.Editor {
    /// <summary>
    /// SyncVerse > Cloud Setup: create the settings asset, paste the App ID, pick cloud / self-hosted, test the connection
    /// from the editor (no play mode needed).
    /// </summary>
    public sealed class CloudSetupWindow : EditorWindow {
        const string AssetPath = "Assets/Resources/" + SyncVerseSettings.ResourcePath + ".asset";
        const double TestTimeoutSeconds = 10;

        SyncVerseSettings settings;
        SyncVerseMaster testMaster;
        double testStartedAt;
        string status;
        MessageType statusType = MessageType.None;

        [MenuItem ("SyncVerse/Cloud Setup")]
        internal static void Open () {
            var window = GetWindow<CloudSetupWindow> ();
            window.titleContent = SyncVerseBrand.Title ("SyncVerse Cloud");
            window.minSize = new Vector2 (380, 364);
        }

        void OnEnable () {
            titleContent = SyncVerseBrand.Title ("SyncVerse Cloud");
            settings = FindSettings ();
        }

        void OnDisable () {
            StopTest ();
        }

        static SyncVerseSettings FindSettings () {
            var atPath = AssetDatabase.LoadAssetAtPath<SyncVerseSettings> (AssetPath);
            if (atPath != null) return atPath;
            foreach (var guid in AssetDatabase.FindAssets ("t:SyncVerseSettings")) {
                var found = AssetDatabase.LoadAssetAtPath<SyncVerseSettings> (AssetDatabase.GUIDToAssetPath (guid));
                if (found != null) return found;
            }
            return null;
        }

        void OnGUI () {
            SyncVerseBrand.Header ("Cloud Setup");
            EditorGUILayout.Space ();
            settings = (SyncVerseSettings) EditorGUILayout.ObjectField ("Settings asset", settings, typeof (SyncVerseSettings), false);
            if (settings == null) {
                EditorGUILayout.HelpBox ($"No settings asset yet. SyncVerseMaster.Connect() loads it from {AssetPath}.", MessageType.Info);
                if (GUILayout.Button ("Create settings asset")) CreateSettings ();
                return;
            }
            string path = AssetDatabase.GetAssetPath (settings);
            if (!path.Contains ("/Resources/") || Path.GetFileNameWithoutExtension (path) != SyncVerseSettings.ResourcePath) {
                EditorGUILayout.HelpBox ($"Connect() only finds the asset at Resources/{SyncVerseSettings.ResourcePath}. Move or rename it.", MessageType.Warning);
            }

            var so = new SerializedObject (settings);
            so.Update ();
            EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.Mode)));
            var mode = (SyncVerseConnectMode) so.FindProperty (nameof (SyncVerseSettings.Mode)).enumValueIndex;

            if (mode == SyncVerseConnectMode.Cloud) {
                var appId = so.FindProperty (nameof (SyncVerseSettings.AppId));
                EditorGUILayout.BeginHorizontal ();
                EditorGUILayout.PropertyField (appId, new GUIContent ("App ID"));
                if (GUILayout.Button ("Paste", GUILayout.Width (50))) appId.stringValue = (EditorGUIUtility.systemCopyBuffer ?? string.Empty).Trim ();
                EditorGUILayout.EndHorizontal ();
                if (string.IsNullOrEmpty (appId.stringValue)) {
                    EditorGUILayout.HelpBox ("Create a project in the SyncVerse dashboard and paste its App ID (sv_app_...).", MessageType.Info);
                } else if (!SyncVerseSettings.IsValidAppId (appId.stringValue)) {
                    EditorGUILayout.HelpBox ("That does not look like an App ID; it starts with sv_app_.", MessageType.Error);
                }
                EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.Region)));
                EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.CloudUrl)), new GUIContent ("Cloud URL"));
            } else {
                EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.ServerUrl)), new GUIContent ("Server URL"));
            }
            EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.LogLevel)));
            EditorGUILayout.PropertyField (so.FindProperty (nameof (SyncVerseSettings.UseDatagrams)), new GUIContent ("Use datagrams (WebGL)"));
            so.ApplyModifiedProperties ();

            EditorGUILayout.Space ();
            using (new EditorGUI.DisabledScope (testMaster != null)) {
                if (GUILayout.Button (testMaster != null ? "Testing..." : "Test connection")) StartTest ();
            }
            if (!string.IsNullOrEmpty (status)) EditorGUILayout.HelpBox (status, statusType);
        }

        void CreateSettings () {
            if (!AssetDatabase.IsValidFolder ("Assets/Resources")) AssetDatabase.CreateFolder ("Assets", "Resources");
            settings = CreateInstance<SyncVerseSettings> ();
            AssetDatabase.CreateAsset (settings, AssetPath);
            AssetDatabase.SaveAssets ();
            EditorGUIUtility.PingObject (settings);
        }

        // ---- connection test (pumped by EditorApplication.update, no play mode) ----------------------------

        void StartTest () {
            StopTest ();
            var master = new SyncVerseMaster ();
            testMaster = master;
            testStartedAt = EditorApplication.timeSinceStartup;
            SetStatus ("Connecting...", MessageType.None);
            master.OnConnected += () => {
                string region = string.IsNullOrEmpty (master.Region) ? "" : $", region {master.Region}";
                SetStatus ($"Connected: server {master.ServerVersion}, protocol {master.ServerProtocol}{region}.", MessageType.Info);
                StopTest ();
            };
            master.OnConnectRejected += (code, message) => SetStatus ($"Refused ({code}): {message}\n{ConnectError.Describe (code)}", MessageType.Error);
            master.OnConnectFailed += (reason) => {
                if (master.LastError == null) SetStatus ($"Connection failed: {reason}. Check the URL and that the server is running.", MessageType.Error);
                StopTest ();
            };
            EditorApplication.update += PumpTest;
            try {
                master.Connect (settings);
            } catch (System.Exception ex) {
                SetStatus ("Connection failed: " + ex.Message, MessageType.Error);
                StopTest ();
            }
        }

        void PumpTest () {
            SyncVerseRunner.PumpAll ();
            if (testMaster != null && EditorApplication.timeSinceStartup - testStartedAt > TestTimeoutSeconds) {
                SetStatus ("Timed out after 10 s.", MessageType.Error);
                StopTest ();
            }
        }

        void StopTest () {
            EditorApplication.update -= PumpTest;
            if (testMaster == null) return;
            var m = testMaster;
            testMaster = null;
            m.Disconnect ();
            Repaint ();
        }

        void SetStatus (string message, MessageType type) {
            status = message;
            statusType = type;
            Repaint ();
        }
    }
}
