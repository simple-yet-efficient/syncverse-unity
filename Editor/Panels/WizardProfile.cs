using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SyncVerse.Editor {
    /// <summary>
    /// What one package's setup wizard shows on top of the shared hosting / URL / test steps: its sample, its "you are
    /// set" text and its diagnostics window. The SDK registers "sdk"; SyncVerse Voice and SyncVerse Chat register their own
    /// from their editor assemblies (this assembly grants them its internals), so every package uses one wizard and one look.
    /// </summary>
    internal sealed class WizardProfile {
        public string Id;
        public string WindowTitle;
        public string Heading;
        public string Subtitle;
        public SampleScenes.Spec Sample;
        public string SampleName;
        public string SampleBlurb;
        public string DoneText;
        public string DiagnosticsLabel = "Open Diagnostics";
        public string DiagnosticsTooltip;
        public Action OpenDiagnostics;
        public string DocsUrl;
        /// <summary>A type from the package's editor assembly; its package version goes in the header.</summary>
        public Type VersionOf;
        /// <summary>On first import the highest-priority profile that has not been shown yet opens (add-ons beat the SDK).</summary>
        public int Priority;
        /// <summary>
        /// Whether to open by itself the first time this profile is seen in a project. The SDK opens only when the project
        /// has no settings yet; add-ons open while their sample scene is missing.
        /// </summary>
        public Func<bool> WantsFirstRun;

        static readonly List<WizardProfile> all = new List<WizardProfile> ();

        public static IReadOnlyList<WizardProfile> All => all;

        public static void Register (WizardProfile profile) {
            all.RemoveAll (p => p.Id == profile.Id);
            all.Add (profile);
            if (profile.Sample != null) SampleScenes.Register (profile.Sample);
            SetupWizardFirstRun.Schedule ();
        }

        public static WizardProfile Find (string id) {
            return all.FirstOrDefault (p => p.Id == id) ?? all.FirstOrDefault (p => p.Id == SdkId);
        }

        public const string SdkId = "sdk";

        /// <summary>The profile to auto-open among those not shown yet: highest priority that wants it, or null.</summary>
        internal static string PickFirstRun (IEnumerable<KeyValuePair<string, int>> candidates) {
            string best = null;
            int bestPriority = int.MinValue;
            foreach (var c in candidates) {
                if (c.Value > bestPriority) {
                    best = c.Key;
                    bestPriority = c.Value;
                }
            }
            return best;
        }

        internal static string ProjectKey (string prefix) => prefix + StableHash (Application.dataPath);

        /// <summary>
        /// FNV-1a over the UTF-16 code units, as 8 hex digits. string.GetHashCode is randomized per process on CoreCLR,
        /// so it cannot key EditorPrefs that must survive a restart.
        /// </summary>
        internal static string StableHash (string text) {
            unchecked {
                uint h = 2166136261;
                foreach (char c in text ?? string.Empty) {
                    h ^= c;
                    h *= 16777619;
                }
                return h.ToString ("x8");
            }
        }
    }
}
