using System.Collections.Generic;
using JamesFrowen.SimpleWeb;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Hidden singleton that pumps every live <see cref="SimpleWebClient"/> once per frame so all SDK
    /// callbacks run on the main thread. Created on demand in play mode, survives scene loads. Outside play mode
    /// (editor tools) nothing pumps automatically: call <see cref="PumpAll"/> from EditorApplication.update.
    /// </summary>
    [DefaultExecutionOrder (-1000)]
    public sealed class SyncVerseRunner : MonoBehaviour {
        static SyncVerseRunner instance;
        static readonly List<SimpleWebClient> clients = new List<SimpleWebClient> ();
        static readonly List<SimpleWebClient> scratch = new List<SimpleWebClient> ();

        /// <summary>Fires once per frame on the main thread after inbound messages were processed. Used for periodic SDK work (pings).</summary>
        public static event System.Action OnTick;

        public static SyncVerseRunner Instance {
            get {
                if (instance == null) {
                    var go = new GameObject ("[SyncVerse]");
                    go.hideFlags = HideFlags.HideAndDontSave;
                    instance = go.AddComponent<SyncVerseRunner> ();
                }
                return instance;
            }
        }

        public static void Register (SimpleWebClient client) {
            if (client == null) return;
            if (Application.isPlaying) _ = Instance;
            if (!clients.Contains (client)) clients.Add (client);
        }

        public static void Unregister (SimpleWebClient client) {
            if (client == null) return;
            clients.Remove (client);
        }

        /// <summary>Drains every registered client's queue once. Play mode does this every frame; editor tools call it themselves.</summary>
        public static void PumpAll () {
            // Copy: a callback may register or unregister clients.
            scratch.Clear ();
            scratch.AddRange (clients);
            for (int i = 0; i < scratch.Count; i++) scratch[i].ProcessMessageQueue ();
        }

        void Awake () {
            if (instance != null && instance != this) {
                Destroy (gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad (gameObject);
        }

        /// <summary>Also drain the queues in LateUpdate, so frames that arrive mid-frame are not held until the next one.</summary>
        public static bool PumpInLateUpdate = true;

        void Update () {
            Pump ();
            OnTick?.Invoke ();
        }

        void LateUpdate () {
            if (PumpInLateUpdate) Pump ();
        }

        void Pump () {
            PumpAll ();
        }

        void OnApplicationQuit () {
            for (int i = 0; i < clients.Count; i++) clients[i].Disconnect ();
            clients.Clear ();
        }

        void OnDestroy () {
            if (instance == this) instance = null;
        }
    }
}
