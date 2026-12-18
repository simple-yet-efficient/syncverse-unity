using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Debug overlay: which transport carries <see cref="SyncVerseRoom.Current"/>'s <c>Unreliable</c> state, why, and the
    /// side-channel counters. Drop it on any GameObject; remove it from release builds.
    /// </summary>
    [AddComponentMenu ("SyncVerse/Transport Readout")]
    public sealed class SyncVerseTransportReadout : MonoBehaviour {
        public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

        public Corner Anchor = Corner.TopRight;
        [Tooltip ("Shows/hides the overlay (legacy Input Manager only).")]
        public KeyCode ToggleKey = KeyCode.F8;
        public bool Visible = true;

        GUIStyle style;

        /// <summary>One line, e.g. "WebRtc (bound) ping 38 ms | rx 120 rej 0 drop 0".</summary>
        public static string Describe (SyncVerseRoom room) {
            if (room == null) return "no room";
            if (!room.IsConnected) return "disconnected";
            string ping = room.Ping >= 0 ? $" ping {room.Ping} ms" : string.Empty;
            return $"{room.Transport} ({room.TransportReason}){ping} | {room.DatagramStats}";
        }

#if ENABLE_LEGACY_INPUT_MANAGER
        void Update () {
            if (ToggleKey != KeyCode.None && Input.GetKeyDown (ToggleKey)) Visible = !Visible;
        }
#endif

        void OnGUI () {
            if (!Visible) return;
            if (style == null) {
                style = new GUIStyle (GUI.skin.box) { alignment = TextAnchor.MiddleLeft, fontSize = 12, wordWrap = false };
                style.normal.textColor = Color.white;
            }
            var content = new GUIContent ("SyncVerse: " + Describe (SyncVerseRoom.Current));
            var size = style.CalcSize (content);
            const float pad = 8f;
            float x = Anchor == Corner.TopLeft || Anchor == Corner.BottomLeft ? pad : Screen.width - size.x - pad;
            float y = Anchor == Corner.TopLeft || Anchor == Corner.TopRight ? pad : Screen.height - size.y - pad;
            GUI.Box (new Rect (x, y, size.x, size.y), content, style);
        }
    }
}
