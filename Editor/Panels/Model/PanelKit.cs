using System;
using System.Collections.Generic;

// Shared panel vocabulary (pure C#). SyncVerse Voice and SyncVerse Chat use it too (InternalsVisibleTo in AssemblyInfo.cs).
namespace SyncVerse.Editor {
    internal enum PanelKind {
        /// <summary>Nothing to show: not playing, or disconnected. The message says how to start.</summary>
        Empty,
        /// <summary>Connecting or joining.</summary>
        Waiting,
        /// <summary>Connected (lobby or room); live rows are shown.</summary>
        Live,
        /// <summary>Something failed. The message is the fix, never a stack trace.</summary>
        Error,
    }

    /// <summary>The one button an empty or error state may offer.</summary>
    internal enum PanelAction {
        None,
        OpenWizard,
        EnterPlayMode,
        OpenSampleScene,
        /// <summary>Add the package's main component to the open scene (Voice: SyncVerseVoice, Chat: SyncVerseChat).</summary>
        AddComponent,
    }

    internal struct PanelState {
        public PanelKind Kind;
        public string Title;
        public string Message;
        public PanelAction Action;
        public string ActionLabel;
    }

    internal enum Severity { Neutral, Good, Warning, Bad }

    /// <summary>What a wizard step shows: Locked (an earlier step is open), Next (do this now), Running, Done, Error (with a fix).</summary>
    internal enum StepStatus { Locked, Next, Running, Done, Error }

    internal struct WizardStep {
        /// <summary>Stable id ("hosting", "server", "test", "sample"); the window keys on it, never on the title.</summary>
        public string Id;
        public string Title;
        public StepStatus Status;
        /// <summary>One line under the title: what is set, or what to do.</summary>
        public string Summary;
        /// <summary>For Error: the fix, in plain words. Empty otherwise.</summary>
        public string Fix;
    }

    /// <summary>Wizard steps after ordering: the first step that is not Done is current, later ones wait (Locked).</summary>
    internal sealed class WizardView {
        public WizardStep[] Steps;
        /// <summary>Index of the first step that is not Done, or Steps.Length when all are.</summary>
        public int Current;
        public bool AllDone => Current >= Steps.Length;
        public WizardStep this[int index] => Steps[index];
        public int DoneCount {
            get {
                int n = 0;
                foreach (var s in Steps) if (s.Status == StepStatus.Done) n++;
                return n;
            }
        }

        /// <summary>
        /// Orders <paramref name="steps"/> (each evaluated on its own): steps after the current one become Locked unless they
        /// are Done or <paramref name="mayStartEarly"/>(index, current) lets them be Next already.
        /// </summary>
        public static WizardView Resolve (WizardStep[] steps, Func<int, int, bool> mayStartEarly = null) {
            int current = steps.Length;
            for (int i = 0; i < steps.Length; i++) {
                if (steps[i].Status != StepStatus.Done) { current = i; break; }
            }
            for (int i = current + 1; i < steps.Length; i++) {
                if (steps[i].Status == StepStatus.Done) continue;
                if (mayStartEarly != null && mayStartEarly (i, current)) {
                    steps[i].Status = StepStatus.Next;
                    steps[i].Fix = string.Empty;
                    continue;
                }
                steps[i].Status = StepStatus.Locked;
                steps[i].Fix = string.Empty;
            }
            return new WizardView { Steps = steps, Current = current };
        }
    }

    internal struct DiagnosticsRow {
        public string Label;
        public string Value;
        public string Tooltip;
        public Severity Severity;
    }

    /// <summary>
    /// Events per second from a cumulative counter, over a sliding window of samples. A counter that goes down means a
    /// new connection: the meter starts over.
    /// </summary>
    internal sealed class RateMeter {
        readonly double window;
        readonly Queue<KeyValuePair<double, long>> samples = new Queue<KeyValuePair<double, long>> ();
        KeyValuePair<double, long> last;
        bool hasLast;

        public RateMeter (double windowSeconds = 2.0) {
            window = windowSeconds;
        }

        /// <summary>Per second over the window; 0 until two samples at least 0.25 s apart exist.</summary>
        public double Rate { get; private set; }

        public void Add (double time, long value) {
            if (hasLast && (value < last.Value || time < last.Key)) Reset ();
            samples.Enqueue (new KeyValuePair<double, long> (time, value));
            last = new KeyValuePair<double, long> (time, value);
            hasLast = true;
            while (samples.Count > 2 && time - samples.Peek ().Key > window) samples.Dequeue ();
            var first = samples.Peek ();
            double dt = time - first.Key;
            Rate = dt >= 0.25 ? (value - first.Value) / dt : (samples.Count > 1 ? Rate : 0);
        }

        public void Reset () {
            samples.Clear ();
            hasLast = false;
            Rate = 0;
        }
    }

    /// <summary>A fixed-size ring of the most recent values, oldest first, for the small history bars.</summary>
    internal sealed class History {
        readonly float[] values;
        int start, count;

        public History (int capacity) {
            values = new float[Math.Max (1, capacity)];
        }

        public int Count => count;
        public int Capacity => values.Length;
        public float this[int i] => values[(start + i) % values.Length];

        public void Push (float value) {
            if (count < values.Length) {
                values[(start + count) % values.Length] = value;
                count++;
            } else {
                values[start] = value;
                start = (start + 1) % values.Length;
            }
        }

        public float Max () {
            float max = 0;
            for (int i = 0; i < count; i++) max = Math.Max (max, this[i]);
            return max;
        }

        public void Clear () {
            start = 0;
            count = 0;
        }
    }
}
