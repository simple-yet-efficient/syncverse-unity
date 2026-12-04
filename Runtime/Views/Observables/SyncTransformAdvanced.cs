using System.Collections.Generic;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Transform sync with snapshot interpolation: the owner stamps every snapshot with a clock, receivers buffer
    /// them and render a fixed delay behind the newest one, so uneven arrival (jitter) turns into smooth motion.
    /// Compared to <see cref="SyncTransform"/> (exponential lerp toward the latest value) this keeps speed constant,
    /// does not overshoot or lag further as speed grows, and survives lost or bunched-up packets.
    ///
    /// Sender side only sends when the pose moved past the thresholds, plus one final snapshot when it stops, so
    /// idle objects cost nothing with the default <c>UnreliableOnChange</c> view mode.
    ///
    /// Stamps use the room's shared server-clock estimate when available (<see cref="SyncVerseRoom.ServerTimeMs"/>),
    /// which lets receivers measure how far behind they render (<see cref="VisualLatencyMs"/>).
    ///
    /// Wire payload: u32 senderTimeMs, then position (3×f32), rotation (4×f32), scale (3×f32) per the Sync flags.
    /// </summary>
    [AddComponentMenu ("SyncVerse/Sync Transform (Advanced)")]
    [RequireComponent (typeof (SyncVerseView))]
    public sealed class SyncTransformAdvanced : MonoBehaviour, ISyncVerseObservable {
        [Header ("What to sync")]
        public bool SyncPosition = true;
        public bool SyncRotation = true;
        public bool SyncScale = false;
        [Tooltip ("Use localPosition / localRotation instead of world space.")]
        public bool UseLocalSpace = false;

        [Header ("Sender: change detection")]
        [Tooltip ("Do not send when the position moved less than this (meters) since the last sent snapshot.")]
        public float PositionThreshold = 0.005f;
        [Tooltip ("Do not send when the rotation changed less than this (degrees).")]
        public float RotationThreshold = 0.25f;
        public float ScaleThreshold = 0.005f;

        [Header ("Receiver: interpolation")]
        [Tooltip ("Grow the delay with measured arrival jitter: delay = max(BufferMultiplier × interval, interval + JitterMultiplier × jitter). Off = fixed BufferMultiplier × interval.")]
        public bool AdaptiveDelay = true;
        [Tooltip ("Render at least this many send intervals behind the newest snapshot. 1 = minimal latency, 2+ = smoother under jitter.")]
        [Range (1f, 4f)] public float BufferMultiplier = 1f;
        [Tooltip ("Adaptive only: headroom on top of one interval, in multiples of the measured jitter (mean absolute deviation). 3 covers the peaks of uniform jitter.")]
        [Range (0f, 6f)] public float JitterMultiplier = 3f;
        [Tooltip ("Adaptive only: never delay more than this (seconds).")]
        [Min (0.02f)] public float MaxDelay = 0.5f;
        [Tooltip ("Fixed interpolation delay in seconds. 0 = automatic (see AdaptiveDelay).")]
        [Min (0f)] public float InterpolationDelay = 0f;
        [Tooltip ("When snapshots stop arriving, keep moving along the last velocity for at most this long (seconds). 0 = hold position.")]
        [Min (0f)] public float MaxExtrapolation = 0.2f;
        [Tooltip ("Snap instead of interpolating when a snapshot is farther than this from the previous one (meters). 0 = never snap.")]
        [Min (0f)] public float TeleportDistance = 5f;
        [Tooltip ("If the local clock drifts more than this many delays from target, jump instead of speeding up / slowing down.")]
        [Range (1f, 6f)] public float CatchupJumpMultiplier = 3f;
        [Tooltip ("Max clock speed factor used to catch up or slow down while drifting (1.1 = up to ±10 %, proportional to the drift).")]
        [Range (1.01f, 1.5f)] public float CatchupSpeed = 1.1f;

        struct Snapshot {
            /// <summary>Seconds, sender clock (server-clock estimate when the sender had one).</summary>
            public double Time;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        const int MaxBuffered = 64;

        SyncVerseView view;
        readonly List<Snapshot> buffer = new List<Snapshot> (16);
        double renderTime;
        bool hasRenderTime;
        Vector3 velocity;
        bool extrapolating;

        // sender
        bool hasSent;
        bool wasMoving;
        uint sentTimeMs;
        Vector3 sentPosition;
        Quaternion sentRotation;
        Vector3 sentScale;

        // receiver timing model
        double lastArrivalLocal = -1;   // Time.realtimeSinceStartupAsDouble of the previous snapshot
        double lastArrivalStamp = -1;   // its sender stamp (seconds)
        float intervalEstimate = -1f;   // EMA of sender stamp deltas (seconds)
        float jitterEstimate;           // EMA of |local delta − stamp delta| (seconds)

        // stats (receiver)
        float snapshotLatencyMs = float.NaN;
        float visualLatencyMs = float.NaN;
        float maxVisualLatencyMs = float.NaN;
        int receivedSnapshots;
        int interpolatedFrames;
        int extrapolatedFrames;
        int starvedFrames;

        /// <summary>Expected send interval (seconds): measured from stamps once two snapshots arrived, else 1 / view.SendRate.</summary>
        public float IntervalEstimate => intervalEstimate > 0f ? intervalEstimate : 1f / Mathf.Max (1, view != null ? view.SendRate : 10);
        /// <summary>Smoothed arrival jitter (seconds): how much inter-arrival spacing deviates from the sender's spacing.</summary>
        public float JitterEstimate => jitterEstimate;

        /// <summary>Delay actually in use (seconds).</summary>
        public float CurrentDelay {
            get {
                if (InterpolationDelay > 0f) return InterpolationDelay;
                float interval = IntervalEstimate;
                if (!AdaptiveDelay) return BufferMultiplier * interval;
                float wanted = Mathf.Max (BufferMultiplier * interval, interval + JitterMultiplier * jitterEstimate);
                return Mathf.Clamp (wanted, interval, Mathf.Max (interval, MaxDelay));
            }
        }
        public int BufferedSnapshots => buffer.Count;
        public bool IsExtrapolating => extrapolating;

        /// <summary>Smoothed age of snapshots on arrival in ms (network + sampling). NaN until measurable (needs both sides' server clock). Can be slightly negative: clock estimates differ by up to half a round trip.</summary>
        public float SnapshotLatencyMs => snapshotLatencyMs;
        /// <summary>Smoothed age of the pose currently rendered in ms (SnapshotLatency + interpolation delay). NaN until measurable.</summary>
        public float VisualLatencyMs => visualLatencyMs;
        public float MaxVisualLatencyMs => maxVisualLatencyMs;
        public int ReceivedSnapshots => receivedSnapshots;
        public int InterpolatedFrames => interpolatedFrames;
        public int ExtrapolatedFrames => extrapolatedFrames;
        /// <summary>Frames rendered past the newest snapshot without extrapolating (buffer ran dry).</summary>
        public int StarvedFrames => starvedFrames;

        public void ResetStats () {
            snapshotLatencyMs = visualLatencyMs = maxVisualLatencyMs = float.NaN;
            receivedSnapshots = interpolatedFrames = extrapolatedFrames = starvedFrames = 0;
        }

        Vector3 Position {
            get => UseLocalSpace ? transform.localPosition : transform.position;
            set { if (UseLocalSpace) transform.localPosition = value; else transform.position = value; }
        }

        Quaternion Rotation {
            get => UseLocalSpace ? transform.localRotation : transform.rotation;
            set { if (UseLocalSpace) transform.localRotation = value; else transform.rotation = value; }
        }

        /// <summary>Shared clock if the room has one, else the local clock (interpolation only needs differences).</summary>
        uint ClockMs => view != null && view.Room != null && view.Room.HasServerTime ? view.Room.ServerTimeMs : SyncVerseRoom.NowMs;
        bool CanMeasure => view != null && view.Room != null && view.Room.HasServerTime;

        void Awake () {
            view = GetComponent<SyncVerseView> ();
        }

        void OnEnable () {
            view.OnOwnerChanged += HandleOwnerChanged;
        }

        void OnDisable () {
            view.OnOwnerChanged -= HandleOwnerChanged;
        }

        void HandleOwnerChanged (Player previous, Player next) {
            // Whoever we are now, start clean: the new owner sends fresh snapshots, receivers snap to the first one.
            ResetReceiver ();
            hasSent = false;
            wasMoving = false;
        }

        /// <summary>Drops buffered snapshots; the next one is applied immediately. Keeps the interval / jitter estimates.</summary>
        public void ResetReceiver () {
            buffer.Clear ();
            hasRenderTime = false;
            extrapolating = false;
            velocity = Vector3.zero;
            lastArrivalLocal = -1;
        }

        void ObserveArrival (double stampSeconds) {
            double nowLocal = Time.realtimeSinceStartupAsDouble;
            if (lastArrivalLocal >= 0) {
                float stampDelta = (float) (stampSeconds - lastArrivalStamp);
                float localDelta = (float) (nowLocal - lastArrivalLocal);
                // Gaps over a second are idle periods (sender stopped), not a send interval.
                if (stampDelta > 0f && stampDelta < 1f) {
                    intervalEstimate = intervalEstimate < 0f ? stampDelta : intervalEstimate * 0.9f + stampDelta * 0.1f;
                    float jitter = Mathf.Abs (localDelta - stampDelta);
                    jitterEstimate = jitterEstimate * 0.9f + jitter * 0.1f;
                }
            }
            lastArrivalLocal = nowLocal;
            lastArrivalStamp = stampSeconds;
        }

        // ---- ISyncVerseObservable -------------------------------------------------

        public void OnSerializeView (SyncVerseStream stream, SyncVerseMessageInfo info) {
            if (stream.IsWriting) Write (stream);
            else Read (stream);
        }

        void Write (SyncVerseStream s) {
            var position = Position;
            var rotation = Rotation;
            var scale = transform.localScale;

            bool moved = !hasSent
                || (SyncPosition && (position - sentPosition).sqrMagnitude > PositionThreshold * PositionThreshold)
                || (SyncRotation && Quaternion.Angle (rotation, sentRotation) > RotationThreshold)
                || (SyncScale && (scale - sentScale).sqrMagnitude > ScaleThreshold * ScaleThreshold);

            // One extra snapshot right after motion stops, so receivers end exactly where we did.
            bool stopped = !moved && wasMoving;
            if (moved || stopped) {
                sentTimeMs = ClockMs;
                sentPosition = position;
                sentRotation = rotation;
                sentScale = scale;
                hasSent = true;
            }
            wasMoving = moved;

            // When nothing changed we rewrite the previous snapshot byte-for-byte; the view's dirty check then skips the send.
            s.Write (sentTimeMs);
            if (SyncPosition) s.Write (sentPosition);
            if (SyncRotation) s.Write (sentRotation);
            if (SyncScale) s.Write (sentScale);
        }

        void Read (SyncVerseStream s) {
            uint stampMs = s.ReadUInt32 ();
            var snap = new Snapshot {
                Time = stampMs / 1000.0,
                Position = SyncPosition ? s.ReadVector3 () : Position,
                Rotation = SyncRotation ? s.ReadQuaternion () : Rotation,
                Scale = SyncScale ? s.ReadVector3 () : transform.localScale,
            };

            int count = buffer.Count;
            if (count > 0) {
                var newest = buffer[count - 1];
                // u32 wrap: treat a huge backwards jump as a wrap and re-base rather than dropping forever.
                if (snap.Time <= newest.Time) {
                    if (newest.Time - snap.Time < 1_000_000.0) return; // duplicate (Unreliable mode resends) or out of order
                    ResetReceiver ();
                    count = 0;
                } else if (SyncPosition && TeleportDistance > 0f && (snap.Position - newest.Position).sqrMagnitude > TeleportDistance * TeleportDistance) {
                    ResetReceiver ();
                    count = 0;
                } else {
                    double dt = snap.Time - newest.Time;
                    velocity = dt > 0.0001 ? (snap.Position - newest.Position) / (float) dt : Vector3.zero;
                }
            }

            buffer.Add (snap);
            if (buffer.Count > MaxBuffered) buffer.RemoveRange (0, buffer.Count - MaxBuffered);
            receivedSnapshots++;
            ObserveArrival (snap.Time);

            if (CanMeasure) {
                float age = unchecked ((int) (view.Room.ServerTimeMs - stampMs));
                if (age > -5000f && age < 60_000f) snapshotLatencyMs = float.IsNaN (snapshotLatencyMs) ? age : snapshotLatencyMs * 0.9f + age * 0.1f;
            }

            if (!hasRenderTime) {
                Apply (snap);
                renderTime = snap.Time - CurrentDelay;
                hasRenderTime = true;
            }
        }

        // ---- receiver update ------------------------------------------------------

        void Update () {
            if (!hasRenderTime || buffer.Count == 0 || view.IsMine) return;

            double delay = CurrentDelay;
            double dt = Time.unscaledDeltaTime;
            double target = buffer[buffer.Count - 1].Time - delay;
            double drift = target - renderTime; // > 0: we are behind the sweet spot

            if (System.Math.Abs (drift) > delay * CatchupJumpMultiplier) {
                renderTime = target; // resumed after idle, or a big spike
            } else {
                // Proportional clock control: run up to (CatchupSpeed - 1) faster or slower, scaled by how far off we
                // are relative to one delay. Converges without a dead band and low-passes the jitter in `target`.
                double gain = System.Math.Max (-1.0, System.Math.Min (1.0, drift / delay));
                renderTime += dt * (1.0 + gain * (CatchupSpeed - 1.0));
            }

            // Find the pair bracketing renderTime: buffer[i].Time <= renderTime < buffer[i + 1].Time.
            int i = buffer.Count - 1;
            while (i > 0 && buffer[i].Time > renderTime) i--;

            if (i < buffer.Count - 1) {
                var a = buffer[i];
                var b = buffer[i + 1];
                float t = renderTime <= a.Time ? 0f : (float) ((renderTime - a.Time) / (b.Time - a.Time));
                ApplyLerp (a, b, t);
                extrapolating = false;
                interpolatedFrames++;
            } else {
                // Past the newest snapshot: starved. Extrapolate briefly, then hold.
                var n = buffer[i];
                double ahead = renderTime - n.Time;
                if (MaxExtrapolation > 0f && ahead > 0 && ahead <= MaxExtrapolation && SyncPosition) {
                    Position = n.Position + velocity * (float) ahead;
                    if (SyncRotation) Rotation = n.Rotation;
                    if (SyncScale) transform.localScale = n.Scale;
                    extrapolating = true;
                    extrapolatedFrames++;
                } else {
                    Apply (n);
                    extrapolating = false;
                    if (ahead > 0) starvedFrames++;
                }
            }

            if (CanMeasure) {
                float age = (float) ((view.Room.ServerTimeMs / 1000.0 - renderTime) * 1000.0);
                if (age > -5000f && age < 60_000f) {
                    visualLatencyMs = float.IsNaN (visualLatencyMs) ? age : visualLatencyMs * 0.95f + age * 0.05f;
                    if (float.IsNaN (maxVisualLatencyMs) || age > maxVisualLatencyMs) maxVisualLatencyMs = age;
                }
            }

            // Drop snapshots we are past; keep one before renderTime as the lerp start.
            if (i > 0) buffer.RemoveRange (0, i);
        }

        void Apply (Snapshot s) {
            if (SyncPosition) Position = s.Position;
            if (SyncRotation) Rotation = s.Rotation;
            if (SyncScale) transform.localScale = s.Scale;
        }

        void ApplyLerp (Snapshot a, Snapshot b, float t) {
            if (SyncPosition) Position = Vector3.LerpUnclamped (a.Position, b.Position, t);
            if (SyncRotation) Rotation = Quaternion.SlerpUnclamped (a.Rotation, b.Rotation, t);
            if (SyncScale) transform.localScale = Vector3.LerpUnclamped (a.Scale, b.Scale, t);
        }
    }
}
