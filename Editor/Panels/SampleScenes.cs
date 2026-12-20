using System;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SyncVerse.Editor {
    /// <summary>
    /// "Add the sample scene" for the wizards: imports a package sample (Package Manager's Import, or nothing when the
    /// store package already placed it under Assets/Samples), then builds a scene with the sample's bootstrap component and
    /// adds it to the build settings. A sample import recompiles scripts, so the scene is made after the domain reload.
    /// Voice and Chat use it too (through <see cref="WizardProfile"/>).
    /// </summary>
    internal static class SampleScenes {
        const string PendingKey = "SyncVerse.Editor.SampleScenes.Pending";
        const string PendingAtKey = "SyncVerse.Editor.SampleScenes.PendingAt";
        /// <summary>An import that has not produced its bootstrap after this long is given up, so the button offers a retry.</summary>
        const double PendingTimeoutSeconds = 120;

        internal sealed class Spec {
            public string PackageName;
            public string SampleName;
            public string BootstrapType;   // full type name of the bootstrap MonoBehaviour
            public string SceneName;
            public Action<GameObject> Configure;
        }

        // Every package registers its spec here (through WizardProfile.Register) so a pending import resumes.
        static readonly System.Collections.Generic.List<Spec> specs = new System.Collections.Generic.List<Spec> ();

        public static void Register (Spec spec) {
            if (!specs.Any (s => s.SceneName == spec.SceneName)) specs.Add (spec);
            EditorApplication.delayCall += ResumePending;
        }

        public static Type FindBootstrap (Spec spec) {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies ()) {
                var t = asm.GetType (spec.BootstrapType, false);
                if (t != null) return t;
            }
            return null;
        }

        public static string FindScene (Spec spec) {
            foreach (var guid in AssetDatabase.FindAssets (spec.SceneName + " t:Scene")) {
                string path = AssetDatabase.GUIDToAssetPath (guid);
                if (System.IO.Path.GetFileNameWithoutExtension (path) == spec.SceneName) return path;
            }
            return null;
        }

        /// <summary>Null on success (scene made, or import started), else what went wrong and how to fix it.</summary>
        public static string Add (Spec spec) {
            var type = FindBootstrap (spec);
            if (type != null) return CreateScene (spec, type);
            Sample sample = default;
            bool found = false;
            try {
                foreach (var s in Sample.FindByPackage (spec.PackageName, null)) {
                    if (s.displayName == spec.SampleName) { sample = s; found = true; break; }
                }
            } catch (Exception) {
                found = false;
            }
            if (!found) {
                return "The \"" + spec.SampleName + "\" sample was not found. Open Window > Package Manager, select the package and import it from the Samples tab, then press this button again.";
            }
            SessionState.SetString (PendingKey, spec.SceneName);
            SessionState.SetFloat (PendingAtKey, (float) EditorApplication.timeSinceStartup);
            if (!sample.Import (Sample.ImportOptions.OverridePreviousImports)) {
                SessionState.EraseString (PendingKey);
                return "Package Manager could not import the sample. Import it from Window > Package Manager > Samples.";
            }
            AssetDatabase.Refresh ();
            return null;
        }

        static void ResumePending () {
            string pending = SessionState.GetString (PendingKey, string.Empty);
            if (string.IsNullOrEmpty (pending) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            var spec = specs.FirstOrDefault (s => s.SceneName == pending);
            if (spec == null) return;
            var type = FindBootstrap (spec);
            if (type == null) return; // still compiling; the next reload calls us again
            SessionState.EraseString (PendingKey);
            string error = CreateScene (spec, type);
            if (error != null) Debug.LogWarning ("SyncVerse: " + error);
        }

        public static bool IsPending (Spec spec) {
            if (SessionState.GetString (PendingKey, string.Empty) != spec.SceneName) return false;
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat (PendingAtKey, 0f) <= PendingTimeoutSeconds) return true;
            SessionState.EraseString (PendingKey); // stuck (import failed or was cancelled): let the user retry
            return false;
        }

        static string CreateScene (Spec spec, Type type) {
            string existing = FindScene (spec);
            if (existing != null) {
                Open (existing);
                return null;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo ()) return "Scene creation cancelled. Save or discard the open scene first.";
            string folder = ScriptFolder (type) ?? "Assets";
            var scene = EditorSceneManager.NewScene (NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var go = new GameObject (spec.SceneName);
            spec.Configure?.Invoke (go);
            if (go.GetComponent (type) == null) go.AddComponent (type);
            string path = AssetDatabase.GenerateUniqueAssetPath (folder + "/" + spec.SceneName + ".unity");
            if (!EditorSceneManager.SaveScene (scene, path)) return "Could not save the scene to " + path + ".";
            AddToBuild (path);
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject (AssetDatabase.LoadAssetAtPath<SceneAsset> (path));
            Debug.Log ("SyncVerse: created " + path + ". Press Play to try it.");
            return null;
        }

        public static void Open (string path) {
            if (string.IsNullOrEmpty (path)) return;
            if (EditorApplication.isPlaying) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo ()) return;
            EditorSceneManager.OpenScene (path, OpenSceneMode.Single);
        }

        static string ScriptFolder (Type type) {
            foreach (var guid in AssetDatabase.FindAssets (type.Name + " t:MonoScript")) {
                string path = AssetDatabase.GUIDToAssetPath (guid);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript> (path);
                if (script != null && script.GetClass () == type) {
                    string dir = System.IO.Path.GetDirectoryName (path)?.Replace ('\\', '/');
                    // Scenes cannot be saved into an immutable package folder; use Assets then.
                    return dir != null && dir.StartsWith ("Assets") ? dir : null;
                }
            }
            return null;
        }

        static void AddToBuild (string path) {
            var scenes = EditorBuildSettings.scenes.ToList ();
            if (scenes.Any (s => s.path == path)) return;
            scenes.Add (new EditorBuildSettingsScene (path, true));
            EditorBuildSettings.scenes = scenes.ToArray ();
        }

        /// <summary>Sets a SyncVerseView's scene id so it is a scene object from the first frame (the inspector would do it a tick later).</summary>
        public static void SetSceneViewId (Component view, int id) {
            var so = new SerializedObject (view);
            var prop = so.FindProperty ("sceneViewId");
            if (prop == null) return;
            prop.intValue = id;
            so.ApplyModifiedPropertiesWithoutUndo ();
        }
    }
}
