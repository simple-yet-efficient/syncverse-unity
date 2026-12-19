using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SyncVerse.Avatars {
    /// <summary>
    /// Opens the Avaturn avatar creator over the game. In WebGL builds it is an iframe on top of the canvas
    /// (Runtime/Avatars/WebGL/SyncVerseAvaturn.jslib speaks Avaturn's SDK handshake, no extra package); the export
    /// comes back as <see cref="AvaturnExport"/>. Other platforms have no in-package web view: use Avaturn's own
    /// Unity WebView SDK there (free, Android/iOS) and hand its URL to <see cref="AvatarProfile.Apply"/>.
    /// <para>
    /// Ready Player Me was the first choice for this; its public platform shut down on 31 January 2026. Avaturn's
    /// "demo" subdomain is their public test one; a project gets its own at developer.avaturn.me.
    /// </para>
    /// </summary>
    public static class AvaturnCreator {
        public const string DefaultSubdomain = "demo";
        static readonly Regex Subdomain = new Regex ("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$");

        /// <summary>True where <see cref="Open"/> can show the creator (WebGL players).</summary>
        public static bool IsSupported {
            get {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>https://&lt;subdomain&gt;.avaturn.dev; an invalid subdomain falls back to the demo one.</summary>
        public static string CreatorUrl (string subdomain) {
            if (subdomain == null || !Subdomain.IsMatch (subdomain)) subdomain = DefaultSubdomain;
            return "https://" + subdomain + ".avaturn.dev";
        }

        /// <summary>
        /// Shows the creator. <paramref name="onExport"/> runs once when the player presses "Next" (the creator closes
        /// by itself); <paramref name="onClosed"/> when they dismiss it without exporting. On platforms without the
        /// in-game creator it logs a warning and calls <paramref name="onClosed"/>.
        /// </summary>
        public static void Open (string subdomain, Action<AvaturnExport> onExport, Action onClosed = null) {
            var bridge = AvaturnCreatorBridge.Get ();
            bridge.Arm (onExport, onClosed);
#if UNITY_WEBGL && !UNITY_EDITOR
            SyncVerseAvaturnOpen (CreatorUrl (subdomain), bridge.gameObject.name);
#else
            SyncVerseLog.Warning ("AvaturnCreator: the in-game creator is WebGL only. On Android/iOS use Avaturn's Unity WebView SDK and pass its URL to AvatarProfile.Apply.");
            bridge.OnAvaturnClosed (string.Empty);
#endif
        }

        /// <summary>Dismisses the creator if it is open.</summary>
        public static void Close () {
#if UNITY_WEBGL && !UNITY_EDITOR
            SyncVerseAvaturnClose ();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport ("__Internal")] static extern void SyncVerseAvaturnOpen (string url, string gameObjectName);
        [DllImport ("__Internal")] static extern void SyncVerseAvaturnClose ();
#endif
    }

    /// <summary>Hidden receiver for the jslib's SendMessage calls (one per scene lifetime).</summary>
    [AddComponentMenu ("")]
    internal sealed class AvaturnCreatorBridge : MonoBehaviour {
        const string Name = "SyncVerse.AvaturnCreator";
        static AvaturnCreatorBridge instance;
        Action<AvaturnExport> onExport;
        Action onClosed;

        internal static AvaturnCreatorBridge Get () {
            if (instance != null) return instance;
            var go = new GameObject (Name) { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad (go);
            instance = go.AddComponent<AvaturnCreatorBridge> ();
            return instance;
        }

        internal void Arm (Action<AvaturnExport> export, Action closed) {
            onExport = export;
            onClosed = closed;
        }

        // Called by SyncVerseAvaturn.jslib.
        public void OnAvaturnExport (string json) {
            var export = AvaturnExport.Parse (json);
            var cb = onExport;
            onExport = null;
            onClosed = null;
            if (export == null) {
                SyncVerseLog.Warning ("AvaturnCreator: the creator sent an export this build cannot read");
                return;
            }
            if (!export.IsHttpUrl) SyncVerseLog.Warning ("AvaturnCreator: export is not an https URL (urlType " + export.urlType + "); it cannot be shared with the room");
            cb?.Invoke (export);
        }

        public void OnAvaturnClosed (string _) {
            var cb = onClosed;
            onExport = null;
            onClosed = null;
            cb?.Invoke ();
        }

        public void OnAvaturnError (string message) {
            SyncVerseLog.Warning ("AvaturnCreator: " + message);
        }
    }
}
