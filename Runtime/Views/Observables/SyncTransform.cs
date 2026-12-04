using UnityEngine;

namespace SyncVerse {
    /// <summary>Syncs position / rotation / scale with optional interpolation on receivers.</summary>
    [AddComponentMenu ("SyncVerse/Sync Transform")]
    [RequireComponent (typeof (SyncVerseView))]
    public sealed class SyncTransform : MonoBehaviour, ISyncVerseObservable {
        public bool SyncPosition = true;
        public bool SyncRotation = true;
        public bool SyncScale = false;
        [Tooltip ("Use localPosition / localRotation instead of world space.")]
        public bool UseLocalSpace = false;
        public bool Interpolate = true;
        [Tooltip ("Higher = snappier. Used by Interpolate.")]
        public float LerpSpeed = 10f;
        [Tooltip ("Jump instead of interpolating when the target is farther than this.")]
        public float TeleportDistance = 5f;

        SyncVerseView view;
        Vector3 targetPosition;
        Quaternion targetRotation;
        bool hasTarget;

        Vector3 Position {
            get => UseLocalSpace ? transform.localPosition : transform.position;
            set { if (UseLocalSpace) transform.localPosition = value; else transform.position = value; }
        }

        Quaternion Rotation {
            get => UseLocalSpace ? transform.localRotation : transform.rotation;
            set { if (UseLocalSpace) transform.localRotation = value; else transform.rotation = value; }
        }

        void Awake () {
            view = GetComponent<SyncVerseView> ();
        }

        public void OnSerializeView (SyncVerseStream stream, SyncVerseMessageInfo info) {
            if (stream.IsWriting) {
                if (SyncPosition) stream.Write (Position);
                if (SyncRotation) stream.Write (Rotation);
                if (SyncScale) stream.Write (transform.localScale);
                return;
            }
            if (SyncPosition) targetPosition = stream.ReadVector3 ();
            if (SyncRotation) targetRotation = stream.ReadQuaternion ();
            if (SyncScale) transform.localScale = stream.ReadVector3 ();

            bool snap = !hasTarget || !Interpolate || (SyncPosition && (targetPosition - Position).sqrMagnitude > TeleportDistance * TeleportDistance);
            if (snap) {
                if (SyncPosition) Position = targetPosition;
                if (SyncRotation) Rotation = targetRotation;
            }
            hasTarget = true;
        }

        void Update () {
            if (!hasTarget || !Interpolate || view.IsMine) return;
            float t = 1f - Mathf.Exp (-LerpSpeed * Time.deltaTime);
            if (SyncPosition) Position = Vector3.Lerp (Position, targetPosition, t);
            if (SyncRotation) Rotation = Quaternion.Slerp (Rotation, targetRotation, t);
        }
    }
}
