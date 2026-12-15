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

        [Tooltip ("WebGL: send Unreliable view state over WebRTC / WebTransport datagrams when the server offers them, falling back to the WebSocket. Other platforms always use the WebSocket.")]
        public bool UseDatagrams = true;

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
