using NUnit.Framework;
using SyncVerse.Editor;

namespace SyncVerse.Tests {
    /// <summary>The editor panels' pure logic: wizard steps, diagnostics rows and the empty / waiting / live / error choice.</summary>
    public class SetupWizardModelTests {
        static SetupFacts SelfHosted (string url = "ws://localhost:9000") {
            return new SetupFacts {
                HasSettings = true, SettingsLoadable = true, Mode = SyncVerseConnectMode.SelfHosted,
                ServerUrl = url, CloudUrl = SyncVerseSettings.DefaultCloudUrl, AppId = string.Empty,
                Test = ConnectionTestResult.None,
            };
        }

        static SetupFacts Passed (SetupFacts f) {
            f.Test = new ConnectionTestResult { Status = ConnectionTestStatus.Passed, Target = SetupWizardModel.TargetOf (f), Detail = "Connected" };
            return f;
        }

        [Test]
        public void WizardSteps_HaveStableIds () {
            var view = SetupWizardModel.Evaluate (SelfHosted ());
            Assert.AreEqual (4, view.Steps.Length);
            Assert.AreEqual (SetupWizardModel.StepHosting, view[0].Id);
            Assert.AreEqual (SetupWizardModel.StepServer, view[1].Id);
            Assert.AreEqual (SetupWizardModel.StepTest, view[2].Id);
            Assert.AreEqual (SetupWizardModel.StepSample, view[3].Id);
        }

        [Test]
        public void FreshProjectStartsAtHostingAndLocksTheRest () {
            var view = SetupWizardModel.Evaluate (new SetupFacts { Mode = SyncVerseConnectMode.Cloud, Test = ConnectionTestResult.None });
            Assert.AreEqual (0, view.Current);
            Assert.AreEqual (StepStatus.Next, view[0].Status);
            Assert.AreEqual (StepStatus.Locked, view[1].Status);
            Assert.AreEqual (StepStatus.Locked, view[2].Status);
            Assert.AreEqual (StepStatus.Locked, view[3].Status);
            Assert.AreEqual (0, view.DoneCount);
            Assert.IsFalse (view.AllDone);
        }

        [Test]
        public void SettingsOutsideResourcesIsAnErrorWithAFix () {
            var f = SelfHosted ();
            f.SettingsLoadable = false;
            var view = SetupWizardModel.Evaluate (f);
            Assert.AreEqual (StepStatus.Error, view[0].Status);
            StringAssert.Contains ("Resources", view[0].Fix);
            Assert.AreEqual (0, view.Current);
        }

        [Test]
        public void SelfHostedWithValidUrlMovesToTheTest () {
            var view = SetupWizardModel.Evaluate (SelfHosted ());
            Assert.AreEqual (StepStatus.Done, view[0].Status);
            Assert.AreEqual (StepStatus.Done, view[1].Status);
            Assert.AreEqual (StepStatus.Next, view[2].Status);
            Assert.AreEqual ((int) SetupStepId.TestConnection, view.Current);
            // The sample scene may be added while the test is still open.
            Assert.AreEqual (StepStatus.Next, view[3].Status);
        }

        [Test]
        public void HttpUrlIsRejectedWithTheWsFix () {
            var view = SetupWizardModel.Evaluate (SelfHosted ("http://localhost:9000"));
            Assert.AreEqual (StepStatus.Error, view[1].Status);
            StringAssert.Contains ("ws://", view[1].Fix);
            Assert.AreEqual (StepStatus.Locked, view[2].Status);
            Assert.AreEqual (string.Empty, view[2].Fix);
        }

        [Test]
        public void CloudNeedsAnAppIdWithThePrefix () {
            var f = SelfHosted ();
            f.Mode = SyncVerseConnectMode.Cloud;
            Assert.AreEqual (StepStatus.Next, SetupWizardModel.Evaluate (f)[1].Status);
            f.AppId = "hello";
            var view = SetupWizardModel.Evaluate (f);
            Assert.AreEqual (StepStatus.Error, view[1].Status);
            StringAssert.Contains (SyncVerseSettings.AppIdPrefix, view[1].Fix);
            f.AppId = SyncVerseSettings.AppIdPrefix + "abc123";
            Assert.AreEqual (StepStatus.Done, SetupWizardModel.Evaluate (f)[1].Status);
        }

        [Test]
        public void PassedTestIsDoneUntilTheUrlChanges () {
            var f = Passed (SelfHosted ());
            Assert.AreEqual (StepStatus.Done, SetupWizardModel.Evaluate (f)[2].Status);
            f.ServerUrl = "ws://localhost:9001";
            var view = SetupWizardModel.Evaluate (f);
            Assert.AreEqual (StepStatus.Next, view[2].Status);
            StringAssert.Contains ("changed", view[2].Summary);
        }

        [Test]
        public void FailedTestShowsTheDetailAsTheFix () {
            var f = SelfHosted ();
            f.Test = new ConnectionTestResult { Status = ConnectionTestStatus.Failed, Target = SetupWizardModel.TargetOf (f), Detail = "Start the server" };
            var view = SetupWizardModel.Evaluate (f);
            Assert.AreEqual (StepStatus.Error, view[2].Status);
            Assert.AreEqual ("Start the server", view[2].Fix);
            Assert.AreEqual (2, view.Current);
        }

        [Test]
        public void RunningTestIsRunning () {
            var f = SelfHosted ();
            f.Test = new ConnectionTestResult { Status = ConnectionTestStatus.Running, Target = SetupWizardModel.TargetOf (f) };
            Assert.AreEqual (StepStatus.Running, SetupWizardModel.Evaluate (f)[2].Status);
        }

        [Test]
        public void EverythingDoneWhenTheSceneExists () {
            var f = Passed (SelfHosted ());
            f.SampleInProject = true;
            f.SampleSceneExists = true;
            var view = SetupWizardModel.Evaluate (f);
            Assert.IsTrue (view.AllDone);
            Assert.AreEqual (4, view.DoneCount);
        }

        [Test]
        public void SampleStepNamesTheProfileSample () {
            var f = Passed (SelfHosted ());
            StringAssert.Contains ("Quickstart", SetupWizardModel.Evaluate (f)[3].Summary, "no name means the SDK's Quickstart");
            f.SampleName = "Voice Demo";
            f.SampleBlurb = "talk to the other players.";
            var step = SetupWizardModel.Evaluate (f)[3];
            Assert.AreEqual (StepStatus.Next, step.Status);
            Assert.AreEqual ("Import the Voice Demo sample: talk to the other players.", step.Summary);
            f.SampleInProject = true;
            f.SampleSceneExists = true;
            StringAssert.Contains ("Voice Demo scene", SetupWizardModel.Evaluate (f)[3].Summary);
        }

        [Test]
        public void TargetDependsOnModeUrlAndAppId () {
            var a = SelfHosted ();
            var b = SelfHosted ("ws://example.com:9000");
            Assert.AreNotEqual (SetupWizardModel.TargetOf (a), SetupWizardModel.TargetOf (b));
            var c = a;
            c.Mode = SyncVerseConnectMode.Cloud;
            c.AppId = "sv_app_1";
            var d = c;
            d.AppId = "sv_app_2";
            Assert.AreNotEqual (SetupWizardModel.TargetOf (c), SetupWizardModel.TargetOf (d));
        }

        [TestCase ("ws://localhost:9000", true)]
        [TestCase ("wss://rooms.example.com", true)]
        [TestCase ("localhost:9000", true)]
        [TestCase ("https://example.com", false)]
        [TestCase ("ws://local host", false)]
        [TestCase ("ftp://example.com", false)]
        [TestCase ("", false)]
        public void UrlProblem (string url, bool ok) {
            Assert.AreEqual (ok, SetupWizardModel.UrlProblem (url, false) == null, SetupWizardModel.UrlProblem (url, false));
        }

        [Test]
        public void LocalFailureSuggestsStartingTheServer () {
            string text = SetupWizardModel.DescribeFailure (SyncVerseConnectMode.SelfHosted, "ws://localhost:9000", null, null, false);
            StringAssert.Contains ("npm start", text);
            string cloud = SetupWizardModel.DescribeFailure (SyncVerseConnectMode.Cloud, "wss://x", null, null, true);
            StringAssert.Contains ("10 s", cloud);
            string refused = SetupWizardModel.DescribeFailure (SyncVerseConnectMode.Cloud, "wss://x", ConnectErrorCode.InvalidAppId, "nope", false);
            StringAssert.Contains ("nope", refused);
        }
    }

    public class WizardViewTests {
        [Test]
        public void LaterDoneStepsStayDone () {
            var view = WizardView.Resolve (new[] {
                new WizardStep { Status = StepStatus.Done },
                new WizardStep { Status = StepStatus.Next },
                new WizardStep { Status = StepStatus.Done },
                new WizardStep { Status = StepStatus.Error, Fix = "x" },
            });
            Assert.AreEqual (1, view.Current);
            Assert.AreEqual (StepStatus.Done, view[2].Status);
            Assert.AreEqual (StepStatus.Locked, view[3].Status);
            Assert.AreEqual (string.Empty, view[3].Fix ?? string.Empty);
        }

        [Test]
        public void AllDoneHasCurrentPastTheEnd () {
            var view = WizardView.Resolve (new[] { new WizardStep { Status = StepStatus.Done } });
            Assert.IsTrue (view.AllDone);
            Assert.AreEqual (1, view.DoneCount);
        }
    }

    public class PanelStateSelectorTests {
        static DiagnosticsSnapshot Joined () {
            return new DiagnosticsSnapshot {
                IsPlaying = true, HasRoom = true, RoomState = RoomState.Joined, RoomName = "quickstart", RoomId = "r1",
                PlayerId = 2, NickName = "Ann", MasterClientId = 1, MasterClientName = "Bob", PlayerCount = 2, MaxPlayers = 16,
                Ping = 42, LastRoundTrip = 40,
            };
        }

        [Test]
        public void EditModeWithNothingIsEmptyWithTheWizard () {
            var s = PanelStateSelector.Select (new DiagnosticsSnapshot ());
            Assert.AreEqual (PanelKind.Empty, s.Kind);
            Assert.AreEqual (PanelAction.OpenWizard, s.Action);
        }

        [Test]
        public void PlayingWithoutConnectingExplainsWhatToDo () {
            var s = PanelStateSelector.Select (new DiagnosticsSnapshot { IsPlaying = true });
            Assert.AreEqual (PanelKind.Empty, s.Kind);
            StringAssert.Contains ("Connect", s.Message);
        }

        [Test]
        public void JoinedIsLive () {
            var s = PanelStateSelector.Select (Joined ());
            Assert.AreEqual (PanelKind.Live, s.Kind);
            StringAssert.Contains ("quickstart", s.Title);
            StringAssert.Contains ("Ann", s.Message);
        }

        [Test]
        public void ConnectingRoomIsWaiting () {
            var snap = Joined ();
            snap.RoomState = RoomState.Connecting;
            Assert.AreEqual (PanelKind.Waiting, PanelStateSelector.Select (snap).Kind);
            snap.RoomState = RoomState.Joining;
            Assert.AreEqual (PanelKind.Waiting, PanelStateSelector.Select (snap).Kind);
        }

        [Test]
        public void RefusalBeatsDisconnected () {
            var snap = Joined ();
            snap.RoomState = RoomState.Disconnected;
            snap.HasConnectError = true;
            snap.ConnectErrorCode = ConnectErrorCode.RoomNotFound;
            var s = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Error, s.Kind);
            Assert.IsFalse (s.Message.Contains ("   at "), "no stack traces");
        }

        [Test]
        public void KickIsAnError () {
            var snap = Joined ();
            snap.RoomState = RoomState.Disconnected;
            snap.Kicked = true;
            snap.KickMessage = "bye";
            var s = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Error, s.Kind);
            StringAssert.Contains ("bye", s.Message);
        }

        [Test]
        public void DisconnectedRoomInPlayIsEmpty () {
            var snap = Joined ();
            snap.RoomState = RoomState.Disconnected;
            Assert.AreEqual (PanelKind.Empty, PanelStateSelector.Select (snap).Kind);
        }

        [Test]
        public void LeftRoomWithLobbyConnectedShowsLobby () {
            var snap = Joined ();
            snap.RoomState = RoomState.Disconnected;
            snap.HasMaster = true;
            snap.MasterConnected = true;
            var s = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Live, s.Kind);
            Assert.AreEqual ("In the lobby", s.Title);
        }

        [Test]
        public void KickByMasterClientSaysSo () {
            var snap = Joined ();
            snap.RoomState = RoomState.Disconnected;
            snap.Kicked = true;
            snap.KickedByMaster = true;
            var s = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Error, s.Kind);
            StringAssert.Contains ("master client kicked", s.Message);
            Assert.IsFalse (s.Message.Contains ("Server:"));
        }

        [Test]
        public void StableHashIsDeterministic () {
            Assert.AreEqual ("811c9dc5", WizardProfile.StableHash (string.Empty));
            Assert.AreEqual ("e40c292c", WizardProfile.StableHash ("a"));
            Assert.AreEqual (WizardProfile.StableHash ("/home/me/Game/Assets"), WizardProfile.StableHash ("/home/me/Game/Assets"));
            Assert.AreNotEqual (WizardProfile.StableHash ("/a/Assets"), WizardProfile.StableHash ("/b/Assets"));
        }

        [Test]
        public void MasterStates () {
            var snap = new DiagnosticsSnapshot { IsPlaying = true, HasMaster = true, MasterUrl = "ws://localhost:9000/master?appId=secret" };
            snap.MasterConnecting = true;
            snap.MasterConnectingSeconds = 2;
            var waiting = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Waiting, waiting.Kind);
            Assert.IsFalse (waiting.Message.Contains ("secret"), "query string is not shown");

            snap.MasterConnectingSeconds = 11;
            var slow = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Error, slow.Kind);
            StringAssert.Contains ("npm start", slow.Message);

            snap.MasterConnecting = false;
            snap.MasterConnected = true;
            snap.LobbyRoomCount = 3;
            Assert.AreEqual (PanelKind.Live, PanelStateSelector.Select (snap).Kind);

            snap.MasterConnected = false;
            Assert.AreEqual (PanelKind.Error, PanelStateSelector.Select (snap).Kind, "never connected");
            snap.MasterWasConnected = true;
            Assert.AreEqual (PanelKind.Empty, PanelStateSelector.Select (snap).Kind, "connected before, then closed");

            snap.HasMasterError = true;
            snap.MasterErrorCode = ConnectErrorCode.InvalidAppId;
            var refused = PanelStateSelector.Select (snap);
            Assert.AreEqual (PanelKind.Error, refused.Kind);
            Assert.AreEqual (PanelAction.OpenWizard, refused.Action);
        }

        [Test]
        public void MasterIsIgnoredOutsidePlayMode () {
            var snap = new DiagnosticsSnapshot { HasMaster = true, MasterConnected = true };
            Assert.AreEqual (PanelKind.Empty, PanelStateSelector.Select (snap).Kind);
        }
    }

    public class DiagnosticsModelTests {
        static DiagnosticsSnapshot Room (long framesIn, long framesOut) {
            return new DiagnosticsSnapshot {
                IsPlaying = true, HasRoom = true, RoomState = RoomState.Joined, RoomName = "q", RoomId = "r1", RoomServer = "ws://x/rooms/r1",
                PlayerId = 1, MasterClientId = 1, IsMasterClient = true, PlayerCount = 1, MaxPlayers = 8, Ping = 30, LastRoundTrip = 28,
                FramesIn = framesIn, FramesOut = framesOut, BytesIn = framesIn * 100, BytesOut = framesOut * 50, ReplayedOnJoin = 3, ViewCount = 2,
            };
        }

        static string Value (DiagnosticsModel m, string label) {
            foreach (var r in m.Rows) if (r.Label == label) return r.Value;
            Assert.Fail ("no row " + label);
            return null;
        }

        [Test]
        public void RowsCoverTheBrief () {
            var m = new DiagnosticsModel ();
            m.Update (Room (0, 0), 0);
            foreach (var label in new[] { "Connection", "Room", "Player id", "Master client", "Ping", "Messages in", "Messages out", "Buffered log" }) Value (m, label);
            StringAssert.Contains ("you", Value (m, "Master client"));
            StringAssert.Contains ("3 entries", Value (m, "Buffered log"));
            Assert.AreEqual ("30 ms   (last 28 ms)", Value (m, "Ping"));
        }

        [Test]
        public void RatesComeFromCounterDeltas () {
            var m = new DiagnosticsModel ();
            m.Update (Room (0, 0), 0);
            m.Update (Room (20, 10), 1);
            m.Update (Room (40, 20), 2);
            Assert.AreEqual (20, m.InPerSecond, 0.01);
            Assert.AreEqual (10, m.OutPerSecond, 0.01);
            StringAssert.StartsWith ("20 /s", Value (m, "Messages in"));
        }

        [Test]
        public void ANewRoomResetsRatesAndHistory () {
            var m = new DiagnosticsModel ();
            m.Update (Room (0, 0), 0);
            m.Update (Room (50, 50), 1);
            m.Sample ();
            Assert.AreEqual (1, m.InHistory.Count);
            var other = Room (500, 500);
            other.RoomId = "r2";
            m.Update (other, 2);
            Assert.AreEqual (0, m.InHistory.Count);
            Assert.AreEqual (0, m.InPerSecond, 0.01);
        }

        [Test]
        public void NoRowsWhenNotInARoom () {
            var m = new DiagnosticsModel ();
            m.Update (new DiagnosticsSnapshot { IsPlaying = true }, 0);
            Assert.AreEqual (0, m.Rows.Count);
            m.Sample ();
            Assert.AreEqual (0, m.PingHistory.Count);
        }

        [Test]
        public void SeveritiesAndFormats () {
            Assert.AreEqual (Severity.Good, DiagnosticsModel.PingSeverity (50));
            Assert.AreEqual (Severity.Warning, DiagnosticsModel.PingSeverity (150));
            Assert.AreEqual (Severity.Bad, DiagnosticsModel.PingSeverity (400));
            Assert.AreEqual (Severity.Neutral, DiagnosticsModel.PingSeverity (-1));
            Assert.AreEqual ("2.5", DiagnosticsModel.FormatRate (2.5));
            Assert.AreEqual ("12", DiagnosticsModel.FormatRate (12.4));
            Assert.AreEqual ("512 B", DiagnosticsModel.FormatBytes (512));
            Assert.AreEqual ("1.5 KB", DiagnosticsModel.FormatBytes (1536));
        }

        [Test]
        public void BigBufferedLogIsAWarning () {
            var m = new DiagnosticsModel ();
            var s = Room (0, 0);
            s.ReplayedOnJoin = 900;
            m.Update (s, 0);
            foreach (var r in m.Rows) if (r.Label == "Buffered log") Assert.AreEqual (Severity.Warning, r.Severity);
        }
    }

    public class WizardProfileTests {
        static System.Collections.Generic.KeyValuePair<string, int> P (string id, int priority) {
            return new System.Collections.Generic.KeyValuePair<string, int> (id, priority);
        }

        [Test]
        public void FirstRunPicksTheHighestPriorityNewProfile () {
            Assert.IsNull (WizardProfile.PickFirstRun (new System.Collections.Generic.KeyValuePair<string, int>[0]), "nothing new: no window");
            Assert.AreEqual ("sdk", WizardProfile.PickFirstRun (new[] { P ("sdk", 0) }));
            Assert.AreEqual ("voice", WizardProfile.PickFirstRun (new[] { P ("sdk", 0), P ("voice", 10) }), "an add-on imported with the SDK opens its own wizard");
            Assert.AreEqual ("chat", WizardProfile.PickFirstRun (new[] { P ("chat", 10), P ("voice", 10) }), "ties keep the first registered");
        }
    }

    public class PanelKitTests {
        [Test]
        public void RateMeterNeedsSpacedSamplesAndResetsOnDrop () {
            var r = new RateMeter ();
            r.Add (0, 0);
            r.Add (0.1, 1);
            Assert.AreEqual (0, r.Rate, 0.001, "samples closer than 0.25 s give no rate yet");
            r.Add (1, 10);
            Assert.AreEqual (10, r.Rate, 0.001);
            r.Add (1.5, 5); // counter went down (new room): start over
            Assert.AreEqual (0, r.Rate, 0.001);
        }

        [Test]
        public void HistoryKeepsTheNewest () {
            var h = new History (3);
            for (int i = 1; i <= 5; i++) h.Push (i);
            Assert.AreEqual (3, h.Count);
            Assert.AreEqual (3, h[0]);
            Assert.AreEqual (5, h[2]);
            Assert.AreEqual (5, h.Max ());
            h.Clear ();
            Assert.AreEqual (0, h.Count);
        }
    }
}
