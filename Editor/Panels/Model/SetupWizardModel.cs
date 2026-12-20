using System;

namespace SyncVerse.Editor {
    internal enum SetupStepId { Hosting, Credentials, TestConnection, SampleScene }

    internal enum ConnectionTestStatus { NotRun, Running, Passed, Failed }

    /// <summary>The last "Test connection" result and the target (mode + URL + App ID) it was run against.</summary>
    internal struct ConnectionTestResult {
        public ConnectionTestStatus Status;
        public string Target;
        public string Detail;

        public static ConnectionTestResult None => new ConnectionTestResult { Status = ConnectionTestStatus.NotRun };
    }

    /// <summary>Everything the wizard needs to know about the project, gathered by the window (pure data, no editor calls).</summary>
    internal struct SetupFacts {
        public bool HasSettings;
        /// <summary>The settings asset sits at Resources/SyncVerseSettings, where SyncVerseMaster.Connect() loads it.</summary>
        public bool SettingsLoadable;
        public SyncVerseConnectMode Mode;
        public string AppId;
        public string CloudUrl;
        public string ServerUrl;
        public ConnectionTestResult Test;
        public bool SampleInProject;
        public bool SampleSceneExists;
        /// <summary>The sample's display name ("Quickstart", "Voice Demo"...); empty means "Quickstart".</summary>
        public string SampleName;
        /// <summary>One line on what the sample shows; empty uses the Quickstart line.</summary>
        public string SampleBlurb;
    }

    /// <summary>
    /// The setup wizard as a pure function of <see cref="SetupFacts"/>: hosting → credentials → test connection → sample
    /// scene. A step is Done when its own condition holds, the first step that is not Done is the current one (Next, Running
    /// or Error) and the ones after it are Locked unless already Done. Editing the URL or App ID invalidates an earlier test.
    /// </summary>
    internal static class SetupWizardModel {
        public const string StepHosting = "hosting", StepServer = "server", StepTest = "test", StepSample = "sample";
        public const string LocalServerHint = "Start the server with npm start in the SyncVerseServer folder (it listens on ws://localhost:9000).";

        public static WizardView Evaluate (SetupFacts f) {
            var steps = new[] { Hosting (f), Credentials (f), Test (f), Sample (f) };
            // The sample scene can be added while the connection test is still open; everything else waits its turn.
            return WizardView.Resolve (steps, (step, current) => step == (int) SetupStepId.SampleScene && current >= (int) SetupStepId.TestConnection);
        }

        /// <summary>What a connection test is valid for: changing any of these invalidates it.</summary>
        public static string TargetOf (SetupFacts f) {
            return f.Mode == SyncVerseConnectMode.Cloud
                ? "cloud|" + (f.CloudUrl ?? string.Empty).Trim () + "|" + (f.AppId ?? string.Empty).Trim ()
                : "self|" + (f.ServerUrl ?? string.Empty).Trim ();
        }

        static WizardStep Hosting (SetupFacts f) {
            var s = new WizardStep { Id = StepHosting, Title = "Choose hosting", Fix = string.Empty };
            if (!f.HasSettings) {
                s.Status = StepStatus.Next;
                s.Summary = "Pick SyncVerse Cloud (App ID) or your own server (self-hosted).";
                return s;
            }
            if (!f.SettingsLoadable) {
                s.Status = StepStatus.Error;
                s.Summary = "Settings asset found, but not where Connect() looks for it.";
                s.Fix = "Move it to a Resources folder and name it SyncVerseSettings (the button below does it).";
                return s;
            }
            s.Status = StepStatus.Done;
            s.Summary = f.Mode == SyncVerseConnectMode.Cloud ? "SyncVerse Cloud" : "Self-hosted server";
            return s;
        }

        static WizardStep Credentials (SetupFacts f) {
            var s = new WizardStep { Id = StepServer, Fix = string.Empty };
            if (f.Mode == SyncVerseConnectMode.Cloud) {
                s.Title = "Enter your App ID";
                string appId = (f.AppId ?? string.Empty).Trim ();
                if (appId.Length == 0) {
                    s.Status = StepStatus.Next;
                    s.Summary = "Paste the App ID of your project from the SyncVerse dashboard.";
                } else if (!SyncVerseSettings.IsValidAppId (appId)) {
                    s.Status = StepStatus.Error;
                    s.Summary = "\"" + Shorten (appId) + "\" is not an App ID.";
                    s.Fix = "App IDs start with " + SyncVerseSettings.AppIdPrefix + ". Copy it again from the dashboard.";
                } else if (UrlProblem (f.CloudUrl, true) is string cloudProblem) {
                    s.Status = StepStatus.Error;
                    s.Summary = "The Cloud URL is not valid.";
                    s.Fix = cloudProblem + " The default is " + SyncVerseSettings.DefaultCloudUrl + ".";
                } else {
                    s.Status = StepStatus.Done;
                    s.Summary = Shorten (appId);
                }
                return s;
            }
            s.Title = "Enter your server URL";
            string problem = UrlProblem (f.ServerUrl, false);
            if (string.IsNullOrWhiteSpace (f.ServerUrl)) {
                s.Status = StepStatus.Next;
                s.Summary = "Where your SyncVerse server listens, e.g. " + SyncVerseSettings.DefaultServerUrl + ".";
            } else if (problem != null) {
                s.Status = StepStatus.Error;
                s.Summary = "\"" + Shorten (f.ServerUrl.Trim ()) + "\" is not a server URL.";
                s.Fix = problem;
            } else {
                s.Status = StepStatus.Done;
                s.Summary = f.ServerUrl.Trim ();
            }
            return s;
        }

        static WizardStep Test (SetupFacts f) {
            var s = new WizardStep { Id = StepTest, Title = "Test the connection", Fix = string.Empty };
            bool current = f.Test.Status != ConnectionTestStatus.NotRun && f.Test.Target == TargetOf (f);
            if (!current || f.Test.Status == ConnectionTestStatus.NotRun) {
                s.Status = StepStatus.Next;
                s.Summary = f.Test.Status == ConnectionTestStatus.NotRun
                    ? "Connect from the editor once to check the address and credentials (no Play Mode needed)."
                    : "Settings changed since the last test. Run it again.";
                return s;
            }
            switch (f.Test.Status) {
                case ConnectionTestStatus.Running:
                    s.Status = StepStatus.Running;
                    s.Summary = "Connecting...";
                    return s;
                case ConnectionTestStatus.Passed:
                    s.Status = StepStatus.Done;
                    s.Summary = string.IsNullOrEmpty (f.Test.Detail) ? "Connected." : f.Test.Detail;
                    return s;
                default:
                    s.Status = StepStatus.Error;
                    s.Summary = "The test did not connect.";
                    s.Fix = string.IsNullOrEmpty (f.Test.Detail) ? "Check the address and try again." : f.Test.Detail;
                    return s;
            }
        }

        static WizardStep Sample (SetupFacts f) {
            var s = new WizardStep { Id = StepSample, Title = "Add the sample scene", Fix = string.Empty };
            string name = string.IsNullOrEmpty (f.SampleName) ? "Quickstart" : f.SampleName;
            string blurb = string.IsNullOrEmpty (f.SampleBlurb) ? "one scene that connects, joins a room and feeds the Diagnostics panel." : f.SampleBlurb;
            if (f.SampleSceneExists) {
                s.Status = StepStatus.Done;
                s.Summary = "The " + name + " scene is in the project. Open it and press Play.";
            } else {
                s.Status = StepStatus.Next;
                s.Summary = f.SampleInProject
                    ? "The " + name + " sample is imported; create its scene to try it."
                    : "Import the " + name + " sample: " + blurb;
            }
            return s;
        }

        /// <summary>Null when <paramref name="url"/> can be connected to, else a one-line fix.</summary>
        public static string UrlProblem (string url, bool cloud) {
            if (string.IsNullOrWhiteSpace (url)) return "Enter a URL like " + (cloud ? SyncVerseSettings.DefaultCloudUrl : SyncVerseSettings.DefaultServerUrl) + ".";
            string u = url.Trim ();
            if (u.StartsWith ("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith ("https://", StringComparison.OrdinalIgnoreCase)) {
                return "Use ws:// or wss:// instead of http:// or https:// (same host and port).";
            }
            if (u.IndexOf (' ') >= 0) return "Remove the spaces from the URL.";
            if (!u.Contains ("://")) u = "ws://" + u;
            if (!Uri.TryCreate (u, UriKind.Absolute, out var uri) || string.IsNullOrEmpty (uri.Host)) {
                return "Use the form ws://host:port, for example " + SyncVerseSettings.DefaultServerUrl + ".";
            }
            if (uri.Scheme != "ws" && uri.Scheme != "wss") return "Use ws:// (local) or wss:// (TLS); \"" + uri.Scheme + "://\" is not supported.";
            return null;
        }

        /// <summary>
        /// Plain-language result of a failed connection test, with the fix. <paramref name="refusal"/> is the server's
        /// refusal code when it answered; null when it never answered (timeout) or the socket failed.
        /// </summary>
        public static string DescribeFailure (SyncVerseConnectMode mode, string url, ConnectErrorCode? refusal, string serverMessage, bool timedOut) {
            if (refusal.HasValue) {
                string why = ConnectError.Describe (refusal.Value);
                return string.IsNullOrEmpty (serverMessage) ? why : why + " (server: " + serverMessage + ")";
            }
            string where = string.IsNullOrEmpty (url) ? "the server" : url;
            if (mode == SyncVerseConnectMode.SelfHosted) {
                bool local = url != null && (url.Contains ("localhost") || url.Contains ("127.0.0.1"));
                string start = local ? " " + LocalServerHint : " Check that the server is running and the port is open.";
                return (timedOut ? "No answer from " + where + " within 10 s." : "Could not reach " + where + ".") + start;
            }
            return (timedOut ? "No answer from SyncVerse Cloud within 10 s." : "Could not reach SyncVerse Cloud.")
                + " Check your internet connection and the Cloud URL.";
        }

        static string Shorten (string s) {
            return s.Length <= 40 ? s : s.Substring (0, 37) + "...";
        }
    }
}
