using UnityEngine;

namespace SyncVerse.Samples {
    /// <summary>
    /// Quickstart in one component: connects with Resources/SyncVerseSettings (or <see cref="ServerUrl"/>), joins or
    /// creates the room "quickstart", says hello with a buffered RPC and updates a player property five times a second, so
    /// Window > SyncVerse > Diagnostics has something to show. Press Play in two editors or builds to see each other.
    /// </summary>
    [RequireComponent (typeof (SyncVerseView))]
    public sealed class QuickstartBootstrap : MonoBehaviour {
        [Tooltip ("Empty: use the setup wizard's settings (Resources/SyncVerseSettings). Otherwise a self-hosted server, e.g. ws://localhost:9000.")]
        public string ServerUrl = "";
        [Tooltip ("Players who use the same room name meet in the same room.")]
        public string RoomName = "quickstart";
        [Tooltip ("Empty: a random Guest name.")]
        public string NickName = "";
        [Tooltip ("Seconds between player property updates (shows up as messages out in Diagnostics).")]
        public float BeatInterval = 0.2f;

        SyncVerseMaster master;
        SyncVerseRoom room;
        SyncVerseView view;
        string status = "Connecting...";
        string lastGreeting = "";
        float nextBeat;
        int beat;

        void Start () {
            view = GetComponent<SyncVerseView> ();
            if (string.IsNullOrEmpty (NickName)) NickName = "Guest" + Random.Range (100, 999);
            master = new SyncVerseMaster ();
            master.OnConnected += FindOrCreate;
            master.OnConnectFailed += reason => status = "Could not connect: " + reason + "\nSee Window > SyncVerse > Diagnostics.";
            if (!string.IsNullOrEmpty (ServerUrl)) master.Connect (ServerUrl);
            else master.Connect ();
        }

        // Another player can create the room between our lookup and our create; look again, but not forever.
        int createAttempts;

        void FindOrCreate () {
            status = "Finding room \"" + RoomName + "\"...";
            master.GetRoomByName (RoomName, found => {
                if (found.Success && found.Room != null) { Enter (found.Room); return; }
                master.CreateRoom (RoomName, new RoomOptions { MaxPlayers = 16 }, created => {
                    if (created.Success) Enter (created.Room);
                    else if (created.Status == CreateRoomResponseStatus.DuplicatedNameError && ++createAttempts < 3) FindOrCreate ();
                    else status = "Could not create the room: " + created.Status;
                });
            });
        }

        void Enter (RoomInfo info) {
            room = master.ConnectToRoom (info);
            status = "Joining \"" + RoomName + "\"...";
            room.OnConnected += () => room.Join (NickName);
            room.OnJoined += () => {
                status = "Joined \"" + RoomName + "\" as " + NickName + ".";
                // Buffered: every player who joins later receives all earlier hellos (Diagnostics > Buffered log).
                view.RPC (nameof (Hello), RpcTarget.AllBuffered, NickName);
            };
            room.OnDisconnected += () => status = "Disconnected. Stop and press Play to reconnect.";
        }

        [SyncRPC]
        void Hello (string nick, SyncVerseMessageInfo info) {
            lastGreeting = nick + " said hello";
            Debug.Log ("Quickstart: " + lastGreeting);
        }

        void Update () {
            if (room == null || !room.IsJoined || Time.time < nextBeat) return;
            nextBeat = Time.time + Mathf.Max (0.05f, BeatInterval);
            room.LocalPlayer.SetCustomProperty ("beat", (++beat).ToString ());
        }

        void OnGUI () {
            var r = new Rect (12, 12, 420, 96);
            GUI.Box (r, GUIContent.none);
            GUILayout.BeginArea (new Rect (r.x + 10, r.y + 8, r.width - 20, r.height - 16));
            GUILayout.Label ("<b>SyncVerse Quickstart</b>", new GUIStyle (GUI.skin.label) { richText = true });
            GUILayout.Label (status);
            if (room != null && room.IsJoined) GUILayout.Label ("Players: " + room.PlayerCount + "   Ping: " + (room.Ping < 0 ? "-" : room.Ping + " ms") + (lastGreeting.Length > 0 ? "   " + lastGreeting : ""));
            GUILayout.Label ("Live stats: Window > SyncVerse > Diagnostics");
            GUILayout.EndArea ();
        }

        void OnDestroy () {
            room?.Leave ();
            if (master != null && master.IsConnected) master.Disconnect ();
        }
    }
}
