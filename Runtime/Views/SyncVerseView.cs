using System;
using System.Collections.Generic;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// The networked identity of a GameObject. Put one on any prefab you <see cref="SyncVerseRoom.Instantiate"/>
    /// or on scene objects that should be shared (those belong to the master client). Collects the
    /// <see cref="ISyncVerseObservable"/> components on the same GameObject and syncs them at <see cref="SendRate"/>
    /// while <see cref="IsMine"/>. RPCs go through <see cref="RPC(string, RpcTarget, object[])"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu ("SyncVerse/SyncVerse View")]
    public sealed class SyncVerseView : MonoBehaviour {
        public enum Synchronization {
            Off,
            /// <summary>Send every tick; dropped by the server for receivers that are lagging.</summary>
            Unreliable,
            /// <summary>Unreliable, but only when the serialized bytes changed.</summary>
            UnreliableOnChange,
            /// <summary>Reliable, only when the serialized bytes changed.</summary>
            Reliable,
        }

        [Tooltip ("Assigned automatically for objects placed in a scene. 0 for prefabs that are instantiated at runtime.")]
        [SerializeField] int sceneViewId;
        [Tooltip ("Who may take ownership of this view. Scene views always belong to the master client.")]
        public OwnershipMode OwnershipTransfer = OwnershipMode.Fixed;
        public Synchronization Sync = Synchronization.UnreliableOnChange;
        [Tooltip ("Snapshots per second while this view is yours. 30 keeps remote motion ~50 ms behind on a LAN; 10 is fine for slow objects.")]
        [Range (1, 60)] public int SendRate = 30;

        /// <summary>Room-unique id: creator player id in the high 16 bits (0 for scene views), index in the low 16.</summary>
        public uint ViewId { get; private set; }
        public SyncVerseRoom Room { get; private set; }
        public bool IsSceneView => !instantiated && sceneViewId != 0;
        /// <summary>Current owner. Scene views resolve to the master client. Null when unknown.</summary>
        public Player Owner => IsSceneView ? Room?.MasterClient : owner;
        public ushort OwnerId => IsSceneView ? (Room?.MasterClient?.Id ?? 0) : ownerId;
        public bool IsMine => Room != null && Room.IsJoined && OwnerId != 0 && OwnerId == Room.LocalPlayer.Id;
        public bool IsAttached => Room != null;
        /// <summary>Resources path used to instantiate this view, if any.</summary>
        public string PrefabName { get; private set; }
        /// <summary>Bytes passed to Instantiate by the creator, if any.</summary>
        public byte[] InstantiationData { get; private set; }

        /// <summary>(previousOwner, newOwner)</summary>
        public event Action<Player, Player> OnOwnerChanged;

        /// <summary>Scene views that are currently enabled, across all loaded scenes.</summary>
        public static readonly HashSet<SyncVerseView> SceneViews = new HashSet<SyncVerseView> ();

        Player owner;
        ushort ownerId;
        bool instantiated;
        bool destroyedByNetwork;
        internal bool WasMine { get; private set; }

        ISyncVerseObservable[] observables = Array.Empty<ISyncVerseObservable> ();
        MonoBehaviour[] rpcBehaviours = Array.Empty<MonoBehaviour> ();
        internal MonoBehaviour[] RpcBehaviours => rpcBehaviours;

        readonly SyncVerseStream writeStream = new SyncVerseStream (256);
        readonly SyncVerseStream readStream = new SyncVerseStream (new ArraySegment<byte> (Array.Empty<byte> ()));
        byte[] lastSent = Array.Empty<byte> ();
        int lastSentLength = -1;
        float sendTimer;

        // ---- lifecycle -------------------------------------------------------------

        void Awake () {
            RefreshComponents ();
        }

        void OnEnable () {
            if (!IsSceneView) return;
            ViewId = ViewIds.Make (ViewIds.SceneCreator, (ushort) sceneViewId);
            SceneViews.Add (this);
            SyncVerseRoom.Current?.RegisterSceneView (this);
        }

        void OnDisable () {
            if (IsSceneView) SceneViews.Remove (this);
        }

        void OnDestroy () {
            SceneViews.Remove (this);
            Room?.HandleViewDestroyed (this, destroyedByNetwork);
        }

        // LateUpdate: movement scripts have run this frame, so the snapshot is one frame fresher than from Update.
        void LateUpdate () {
            if (Sync == Synchronization.Off || observables.Length == 0 || !IsMine) return;
            sendTimer += Time.deltaTime;
            float interval = 1f / Mathf.Max (1, SendRate);
            if (sendTimer < interval) return;
            sendTimer -= interval;
            if (sendTimer > interval) sendTimer = 0f;
            SendState ();
        }

        /// <summary>Disabled observable components are skipped on both ends, so toggling one must happen on every client alike.</summary>
        static bool IsEnabled (ISyncVerseObservable observable) {
            return !(observable is Behaviour behaviour) || behaviour.enabled;
        }

        /// <summary>Re-scans the GameObject for observables and RPC targets (call after adding components at runtime).</summary>
        public void RefreshComponents () {
            observables = GetComponents<ISyncVerseObservable> ();
            rpcBehaviours = GetComponents<MonoBehaviour> ();
        }

        // ---- state sync ------------------------------------------------------------

        /// <summary>Serializes the observables and sends now, ignoring the send rate.</summary>
        public void SendState () {
            if (Room == null || !IsMine) return;
            writeStream.Reset ();
            var info = new SyncVerseMessageInfo (Room.LocalPlayer, this, Time.time);
            for (int i = 0; i < observables.Length; i++) {
                if (IsEnabled (observables[i])) observables[i].OnSerializeView (writeStream, info);
            }
            var payload = writeStream.ToArraySegment ();
            if (payload.Count == 0) return;

            bool onChange = Sync != Synchronization.Unreliable;
            if (onChange && Unchanged (payload)) return;
            if (onChange) Remember (payload);
            Room.SendViewState (this, Sync == Synchronization.Reliable, payload);
        }

        bool Unchanged (ArraySegment<byte> payload) {
            if (payload.Count != lastSentLength) return false;
            var a = payload.Array;
            int o = payload.Offset;
            for (int i = 0; i < payload.Count; i++) if (a[o + i] != lastSent[i]) return false;
            return true;
        }

        void Remember (ArraySegment<byte> payload) {
            if (lastSent.Length < payload.Count) lastSent = new byte[Math.Max (payload.Count, lastSent.Length * 2)];
            Buffer.BlockCopy (payload.Array, payload.Offset, lastSent, 0, payload.Count);
            lastSentLength = payload.Count;
        }

        internal void ReceiveState (ArraySegment<byte> payload, SyncVerseMessageInfo info) {
            if (IsMine || observables.Length == 0) return;
            readStream.SetReadBuffer (payload);
            for (int i = 0; i < observables.Length; i++) {
                if (!IsEnabled (observables[i])) continue;
                try {
                    observables[i].OnSerializeView (readStream, info);
                } catch (Exception ex) {
                    SyncVerseLog.Error ($"View {ViewId} ({name}): {observables[i].GetType ().Name}.OnSerializeView failed while reading: {ex.Message}");
                    return;
                }
            }
        }

        // ---- RPC -------------------------------------------------------------------

        /// <summary>Calls every [SyncRPC] method named <paramref name="method"/> on this GameObject's components, on the targets.</summary>
        public void RPC (string method, RpcTarget target, params object[] args) {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.SendRpc (this, target, method, args);
        }

        /// <summary>Calls the RPC on one player only.</summary>
        public void RPC (string method, Player target, params object[] args) {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.SendRpc (this, target, method, args);
        }

        /// <summary>
        /// Same as <see cref="RPC(string, RpcTarget, object[])"/> with a per-call <see cref="Delivery"/>.
        /// <see cref="Delivery.Fast"/> cannot be buffered: buffered targets are sent reliable.
        /// Delivery comes first so an existing <c>RPC ("M", target, 0)</c> (literal 0 converts to any enum) keeps its meaning.
        /// </summary>
        public void RPC (Delivery delivery, string method, RpcTarget target, params object[] args) {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.SendRpc (this, target, method, args, delivery);
        }

        /// <summary>Calls the RPC on one player only, with a per-call <see cref="Delivery"/>.</summary>
        public void RPC (Delivery delivery, string method, Player target, params object[] args) {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.SendRpc (this, target, method, args, delivery);
        }

        // ---- ownership -------------------------------------------------------------

        /// <summary>Gives the view to another player. Allowed for the owner, the master client, or anyone when OwnershipTransfer is Takeover (to themselves).</summary>
        public void TransferOwnership (Player newOwner) {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.TransferOwnership (this, newOwner);
        }

        /// <summary>Takeover: becomes yours right away. Request: the owner gets <see cref="SyncVerseRoom.OnOwnershipRequested"/>. Fixed: refused.</summary>
        public void RequestOwnership () {
            if (Room == null) { SyncVerseLog.Error ($"View '{name}' is not in a room"); return; }
            Room.RequestOwnership (this);
        }

        // ---- internal wiring -------------------------------------------------------

        internal void Setup (SyncVerseRoom room, uint viewId, Player viewOwner, OwnershipMode mode, byte[] data, string prefabName) {
            instantiated = true;
            Room = room;
            ViewId = viewId;
            owner = viewOwner;
            ownerId = viewOwner?.Id ?? 0;
            OwnershipTransfer = mode;
            InstantiationData = data;
            PrefabName = prefabName;
            lastSentLength = -1;
            sendTimer = 0f;
            RefreshComponents ();
        }

        internal void AttachScene (SyncVerseRoom room) {
            Room = room;
        }

        internal void SetOwner (Player newOwner, ushort newOwnerId) {
            var previous = owner;
            owner = newOwner;
            ownerId = newOwnerId;
            lastSentLength = -1;
            OnOwnerChanged?.Invoke (previous, newOwner);
        }

        internal void Detach () {
            WasMine = IsMine;
            Room = null;
        }

        internal void MarkDestroyedByNetwork () {
            destroyedByNetwork = true;
        }

        public override string ToString () {
            return $"{name} [view {ViewId}{(IsSceneView ? " scene" : "")}, owner {OwnerId}{(IsMine ? " (mine)" : "")}]";
        }

        // ---- editor: scene view ids ------------------------------------------------

#if UNITY_EDITOR
        void OnValidate () {
            if (Application.isPlaying) return;
            if (!gameObject.scene.IsValid ()) return; // prefab asset
            if (UnityEditor.PrefabUtility.IsPartOfPrefabAsset (this)) return;
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene (gameObject.scene)) return; // prefab stage
            if (sceneViewId == 0 || HasDuplicateSceneId ()) UnityEditor.EditorApplication.delayCall += AssignSceneViewId;
        }

        bool HasDuplicateSceneId () {
            foreach (var other in FindObjectsOfType<SyncVerseView> (true)) {
                if (other != this && other.sceneViewId == sceneViewId && other.gameObject.scene == gameObject.scene) return true;
            }
            return false;
        }

        void AssignSceneViewId () {
            if (this == null) return;
            int max = 0;
            foreach (var other in FindObjectsOfType<SyncVerseView> (true)) {
                if (other != this && other.gameObject.scene == gameObject.scene) max = Math.Max (max, other.sceneViewId);
            }
            if (max >= ushort.MaxValue) { SyncVerseLog.Error ("Too many scene views"); return; }
            sceneViewId = max + 1;
            UnityEditor.EditorUtility.SetDirty (this);
        }
#endif
    }
}
