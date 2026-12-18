using System.IO;
using SyncVerse;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class E2EBuild {
    public static void Build () {
        Directory.CreateDirectory ("Assets/Resources");
        var p = new GameObject ("Player");
        var view = p.AddComponent<SyncVerseView> ();
        view.Sync = SyncVerseView.Synchronization.Unreliable;
        view.SendRate = 30;
        p.AddComponent<SyncTransform> ();
        PrefabUtility.SaveAsPrefabAsset (p, "Assets/Resources/Player.prefab");
        Object.DestroyImmediate (p);

        var scene = EditorSceneManager.NewScene (NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var probe = new GameObject ("E2E");
        probe.AddComponent<E2E> ();
        probe.AddComponent<SyncVerseTransportReadout> ();
        EditorSceneManager.SaveScene (scene, "Assets/E2E/E2E.unity");

        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.FullWithoutStacktrace;
        PlayerSettings.runInBackground = true;
        PlayerSettings.SetManagedStrippingLevel (UnityEditor.Build.NamedBuildTarget.WebGL, ManagedStrippingLevel.Minimal);
        var report = BuildPipeline.BuildPlayer (new BuildPlayerOptions {
            scenes = new[] { "Assets/E2E/E2E.unity" },
            locationPathName = "/out/webgl",
            target = BuildTarget.WebGL,
            options = BuildOptions.None,
        });
        Debug.Log ("E2E BUILD RESULT " + report.summary.result + " size " + report.summary.totalSize);
        EditorApplication.Exit (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }
}
