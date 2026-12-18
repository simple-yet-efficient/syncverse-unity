using UnityEngine;

namespace SyncVerse {
    public enum SyncVerseConnectMode {
        /// <summary>SyncVerse Cloud: App ID (+ optional token), no server to run.</summary>
        Cloud = 0,
        /// <summary>Your own SyncVerse server at <see cref="SyncVerseSettings.ServerUrl"/>.</summary>
        SelfHosted = 1,
    }

    /// <summary>
    /// Project-wide connection settings. Create one via Assets > Create > SyncVerse > Settings (or the
    /// SyncVerse > Cloud Setup window) and keep it at <c>Resources/SyncVerseSettings.asset</c>.
    /// <see cref="SyncVerseMaster.Connect()"/> with no argument uses it.
    /// </summary>
    [CreateAssetMenu (menuName = "SyncVerse/Settings", fileName = "SyncVerseSettings")]
    public sealed class SyncVerseSettings : ScriptableObject {
        public const string ResourcePath = "SyncVerseSettings";
        public const string AppIdPrefix = "sv_app_";
        /// <summary>
        /// Gateway of the hosted SyncVerse test server (EU, Frankfurt). The old host wss://syncverse.aqaddoura.com still works; when the URL moves, change it
        /// here and in existing settings assets (their CloudUrl field keeps the value they were created with).
        /// </summary>
        public const string DefaultCloudUrl = "wss://realtime.syncverse.online";
        public const string DefaultServerUrl = "ws://localhost:9000";

        public SyncVerseConnectMode Mode = SyncVerseConnectMode.Cloud;

        [Tooltip ("Public App ID from the SyncVerse dashboard (sv_app_...). Safe to ship in builds.")]
        public string AppId = "";

        [Tooltip ("Region to connect to. \"auto\" lets the service pick.")]
        public string Region = "auto";

        [Tooltip ("SyncVerse Cloud gateway URL.")]
        public string CloudUrl = DefaultCloudUrl;

        [Tooltip ("Self-hosted server base URL, e.g. ws://localhost:9000 or wss://game.example.com.")]
        public string ServerUrl = DefaultServerUrl;

        public LogLevel LogLevel = LogLevel.Warning;

        [Tooltip ("Send Unreliable view state over a datagram side channel when the server offers one, falling back to the WebSocket. WebGL: WebRTC, then WebTransport. Other platforms: only with Native WebRtc below.")]
        public bool UseDatagrams = true;

        [Tooltip ("Android, iOS, desktop: use a WebRTC data channel for state (needs the com.unity.webrtc 3.0+ package, Unity 6). Without it, state stays on the WebSocket. No effect on WebGL.")]
        public bool NativeWebRtc = false;

        /// <summary>True when the App ID looks like one issued by the dashboard.</summary>
        public static bool IsValidAppId (string appId) {
            return !string.IsNullOrEmpty (appId) && appId.StartsWith (AppIdPrefix) && appId.Length > AppIdPrefix.Length;
        }

        /// <summary>The asset at Resources/SyncVerseSettings, or a default instance (self-host on localhost if no App ID).</summary>
        public static SyncVerseSettings Load () {
            var settings = Resources.Load<SyncVerseSettings> (ResourcePath);
            if (settings != null) return settings;
            settings = CreateInstance<SyncVerseSettings> ();
            settings.Mode = SyncVerseConnectMode.SelfHosted;
            return settings;
        }
    }
}
