using UnityEngine;

namespace SyncVerse {
    /// <summary>Syncs a Rigidbody's velocity and angular velocity. Pair with <see cref="SyncTransform"/> for the pose.</summary>
    [AddComponentMenu ("SyncVerse/Sync Rigidbody")]
    [RequireComponent (typeof (SyncVerseView))]
    [RequireComponent (typeof (Rigidbody))]
    public sealed class SyncRigidbody : MonoBehaviour, ISyncVerseObservable {
        public bool SyncVelocity = true;
        public bool SyncAngularVelocity = true;
        [Tooltip ("Make the body kinematic on non-owners so local physics does not fight the network.")]
        public bool KinematicWhenRemote = true;

        Rigidbody body;
        SyncVerseView view;
        bool wasMine;

        void Awake () {
            body = GetComponent<Rigidbody> ();
            view = GetComponent<SyncVerseView> ();
        }

        void Start () {
            ApplyKinematic ();
        }

        void ApplyKinematic () {
            if (!KinematicWhenRemote || !view.IsAttached) return;
            wasMine = view.IsMine;
            body.isKinematic = !wasMine;
        }

        void Update () {
            if (KinematicWhenRemote && view.IsAttached && view.IsMine != wasMine) ApplyKinematic ();
        }

        public void OnSerializeView (SyncVerseStream stream, SyncVerseMessageInfo info) {
            if (stream.IsWriting) {
                if (SyncVelocity) stream.Write (body.velocity);
                if (SyncAngularVelocity) stream.Write (body.angularVelocity);
                return;
            }
            var velocity = SyncVelocity ? stream.ReadVector3 () : body.velocity;
            var angular = SyncAngularVelocity ? stream.ReadVector3 () : body.angularVelocity;
            if (body.isKinematic) return;
            body.velocity = velocity;
            body.angularVelocity = angular;
        }
    }
}
