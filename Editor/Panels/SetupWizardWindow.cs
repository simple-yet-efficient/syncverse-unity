using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SyncVerse.Editor {
    /// <summary>
    /// Window > SyncVerse > Setup Wizard: choose Cloud or self-hosted, enter the App ID or server URL, test the connection
    /// from the editor and add the sample scene. Opens by itself once per project after the first import (never in batch
    /// mode; set SYNCVERSE_NO_WIZARD=1 to turn that off). The step logic is <see cref="SetupWizardModel"/>. Voice and Chat
    /// show the same window with their own <see cref="WizardProfile"/> (their sample and diagnostics window).
    /// </summary>
    public sealed class SetupWizardWindow : EditorWindow {
        const string AssetPath = "Assets/Resources/" + SyncVerseSettings.ResourcePath + ".asset";
        const double TestTimeoutSeconds = 10;
        const string DocsUrl = "https://github.com/simple-yet-efficient/syncverse-unity#readme";
        const string DashboardUrl = "https://syncverse.online";

        internal static readonly SampleScenes.Spec QuickstartSample = new SampleScenes.Spec {
            PackageName = "com.syncverse.unity",
            SampleName = "Quickstart",
            BootstrapType = "SyncVerse.Samples.QuickstartBootstrap",
            SceneName = "SyncVerse Quickstart",
            Configure = go => SampleScenes.SetSceneViewId (go.AddComponent<SyncVerseView> (), 1),
        };

        internal static readonly WizardProfile SdkProfile = new WizardProfile {
            Id = WizardProfile.SdkId,
            WindowTitle = "SyncVerse Setup",
            Heading = "Setup Wizard",
            Subtitle = "Connect this project in four steps",
            Sample = QuickstartSample,
            SampleName = "Quickstart",
            SampleBlurb = "one scene that connects, joins a room and feeds the Diagnostics panel.",
            DoneText = "Open the Quickstart scene and press Play. Window > SyncVerse > Diagnostics shows the room, ping and traffic live.",
            DiagnosticsTooltip = "Live connection state, ping and traffic in Play Mode.",
            OpenDiagnostics = DiagnosticsWindow.Open,
            DocsUrl = DocsUrl,
            VersionOf = typeof (SetupWizardWindow),
            Priority = 0,
            WantsFirstRun = () => AssetDatabase.FindAssets ("t:SyncVerseSettings").Length == 0,
        };

        [SerializeField] string profileId = WizardProfile.SdkId;
        WizardProfile Profile => WizardProfile.Find (profileId) ?? SdkProfile;

        SyncVerseSettings settings;
        SyncVerseMaster testMaster;
        double testStartedAt;
        string sampleError;
        bool builtForDark;
        readonly bool[] expanded = new bool[4];

        // UI parts updated in place (rebuilding would steal focus from the text fields).
        StepCard[] cards;
        Label progressLabel;
        PanelStyle.Meter progressMeter;
        VisualElement cloudTile, selfTile, moveRow, cloudFields, selfFields, doneCard;
        TextField appIdField, regionField, cloudUrlField, serverUrlField;
        Button testButton, sampleButton;
        Label testResult;

        [MenuItem ("Window/SyncVerse/Setup Wizard", false, 2000)]
        public static void Open () {
            Open (WizardProfile.SdkId);
        }

        /// <summary>Opens (or switches the open wizard to) the profile registered under <paramref name="id"/>.</summary>
        internal static void Open (string id) {
            var w = GetWindow<SetupWizardWindow> ();
            bool changed = w.profileId != id;
            w.profileId = id;
            w.titleContent = PanelStyle.TitleContent (w.Profile.WindowTitle);
            w.minSize = new Vector2 (440, 520);
            if (changed && w.cards != null) {
                w.sampleError = null;
                w.CreateGUI ();
            }
            w.Show ();
            w.Focus ();
        }

        void OnEnable () {
            settings = FindSettings ();
            titleContent = PanelStyle.TitleContent (Profile.WindowTitle);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable () {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            StopTest ();
            if (settings != null && EditorUtility.IsDirty (settings)) AssetDatabase.SaveAssets ();
        }

        void OnFocus () {
            sampleChecked = false;
            if (cards != null) Refresh ();
        }

        void OnProjectChange () {
            settings = FindSettings ();
            sampleChecked = false;
            if (cards != null) CreateGUI ();
        }

        void OnInspectorUpdate () {
            if (cards != null && builtForDark != PanelStyle.IsDark) CreateGUI ();
        }

        // ---- facts -------------------------------------------------------------------------------------------------

        static SyncVerseSettings FindSettings () {
            var atPath = AssetDatabase.LoadAssetAtPath<SyncVerseSettings> (AssetPath);
            if (atPath != null) return atPath;
            foreach (var guid in AssetDatabase.FindAssets ("t:SyncVerseSettings")) {
                var found = AssetDatabase.LoadAssetAtPath<SyncVerseSettings> (AssetDatabase.GUIDToAssetPath (guid));
                if (found != null) return found;
            }
            return null;
        }

        static bool IsLoadable (SyncVerseSettings s) {
            string path = AssetDatabase.GetAssetPath (s);
            return path.Contains ("/Resources/") && Path.GetFileNameWithoutExtension (path) == SyncVerseSettings.ResourcePath;
        }

        SetupFacts Facts () {
            var f = new SetupFacts {
                HasSettings = settings != null,
                SettingsLoadable = settings != null && IsLoadable (settings),
                Mode = settings != null ? settings.Mode : SyncVerseConnectMode.Cloud,
                AppId = settings != null ? settings.AppId : string.Empty,
                CloudUrl = settings != null ? settings.CloudUrl : SyncVerseSettings.DefaultCloudUrl,
                ServerUrl = settings != null ? settings.ServerUrl : SyncVerseSettings.DefaultServerUrl,
                Test = LoadTest (),
                SampleInProject = HasSampleBootstrap (),
                SampleSceneExists = SampleScenePath () != null,
                SampleName = Profile.SampleName,
                SampleBlurb = Profile.SampleBlurb,
            };
            if (testMaster != null) f.Test = new ConnectionTestResult { Status = ConnectionTestStatus.Running, Target = runningTarget };
            return f;
        }

        string runningTarget;

        // The sample lookups scan every assembly and the AssetDatabase, so they run once per focus / project change /
        // rebuild instead of on every keystroke.
        bool sampleChecked, sampleInProject;
        string samplePath;

        void CheckSample () {
            if (sampleChecked) return;
            sampleChecked = true;
            sampleInProject = SampleScenes.FindBootstrap (Profile.Sample) != null;
            samplePath = SampleScenes.FindScene (Profile.Sample);
        }

        bool HasSampleBootstrap () {
            CheckSample ();
            return sampleInProject;
        }

        string SampleScenePath () {
            CheckSample ();
            return samplePath;
        }

        // The last test result is kept per project so a finished wizard stays finished after a restart.
        static string TestKey => WizardProfile.ProjectKey ("SyncVerse.Setup.Test.");

        static ConnectionTestResult LoadTest () {
            string raw = EditorPrefs.GetString (TestKey, string.Empty);
            var parts = raw.Split (new[] { '\n' }, 3);
            if (parts.Length < 3 || !Enum.TryParse (parts[0], out ConnectionTestStatus status)) return ConnectionTestResult.None;
            return new ConnectionTestResult { Status = status, Target = parts[1], Detail = parts[2] };
        }

        static void SaveTest (ConnectionTestResult r) {
            EditorPrefs.SetString (TestKey, r.Status + "\n" + (r.Target ?? string.Empty) + "\n" + (r.Detail ?? string.Empty));
        }

        // ---- UI ----------------------------------------------------------------------------------------------------

        public void CreateGUI () {
            builtForDark = PanelStyle.IsDark;
            sampleChecked = false;
            var profile = Profile;
            titleContent = PanelStyle.TitleContent (profile.WindowTitle);
            var scroll = PanelStyle.Root (rootVisualElement, profile.Heading, profile.Subtitle, PackageVersion (profile.VersionOf));

            var intro = PanelStyle.Card ();
            var introRow = PanelStyle.HRow ();
            var introText = new VisualElement ();
            introText.style.flexGrow = 1;
            introText.style.flexShrink = 1;
            progressLabel = PanelStyle.Text (string.Empty, 12, true);
            introText.Add (progressLabel);
            introText.Add (PanelStyle.MutedText ("Each step turns green when it is done. You can come back here any time from Window > SyncVerse."));
            introRow.Add (introText);
            intro.Add (introRow);
            progressMeter = new PanelStyle.Meter (6);
            progressMeter.style.marginTop = PanelStyle.S2;
            intro.Add (progressMeter);
            scroll.Add (intro);

            cards = new StepCard[4];
            for (int i = 0; i < cards.Length; i++) {
                int index = i;
                cards[i] = new StepCard (i + 1, () => { expanded[index] = !expanded[index]; Refresh (); });
                scroll.Add (cards[i]);
            }
            BuildHosting (cards[0].Body);
            BuildCredentials (cards[1].Body);
            BuildTest (cards[2].Body);
            BuildSample (cards[3].Body);

            doneCard = PanelStyle.Card ();
            doneCard.style.borderLeftWidth = 3;
            doneCard.style.borderLeftColor = PanelStyle.Colors.Good;
            doneCard.Add (PanelStyle.Text ("You are set", 13, true));
            var doneText = PanelStyle.Text (profile.DoneText, 12);
            doneText.style.marginTop = PanelStyle.S1;
            doneCard.Add (doneText);
            var doneRow = PanelStyle.HRow ();
            doneRow.style.marginTop = PanelStyle.S2;
            doneRow.Add (PanelStyle.PrimaryButton (profile.DiagnosticsLabel, () => profile.OpenDiagnostics?.Invoke (), profile.DiagnosticsTooltip));
            doneRow.Add (PanelStyle.SecondaryButton ("Documentation", () => Application.OpenURL (profile.DocsUrl ?? DocsUrl)));
            doneCard.Add (doneRow);
            scroll.Add (doneCard);

            Refresh ();
        }

        void BuildHosting (VisualElement body) {
            var tiles = PanelStyle.HRow ();
            tiles.style.alignItems = Align.Stretch;
            cloudTile = Tile ("SyncVerse Cloud", "Hosted for you. Paste an App ID; no server to run.", () => ChooseMode (SyncVerseConnectMode.Cloud),
                "Use SyncVerse Cloud: create a project at syncverse.online and paste its App ID.");
            selfTile = Tile ("Self-hosted", "Your own SyncVerse server, e.g. ws://localhost:9000 while developing.", () => ChooseMode (SyncVerseConnectMode.SelfHosted),
                "Run the open-source SyncVerse server yourself (npm start) and connect to its ws:// URL.");
            cloudTile.style.marginRight = PanelStyle.S2;
            tiles.Add (cloudTile);
            tiles.Add (selfTile);
            body.Add (tiles);

            moveRow = PanelStyle.HRow ();
            moveRow.style.marginTop = PanelStyle.S2;
            moveRow.Add (PanelStyle.PrimaryButton ("Move to Resources/SyncVerseSettings", MoveSettings, "SyncVerseMaster.Connect() loads the settings from Resources/SyncVerseSettings."));
            body.Add (moveRow);
        }

        VisualElement Tile (string title, string text, Action onClick, string tooltip) {
            var tile = new VisualElement { tooltip = tooltip };
            tile.style.flexGrow = 1;
            tile.style.flexBasis = 0;
            tile.style.paddingLeft = PanelStyle.S3;
            tile.style.paddingRight = PanelStyle.S3;
            tile.style.paddingTop = PanelStyle.S2 + 2;
            tile.style.paddingBottom = PanelStyle.S2 + 2;
            PanelStyle.SetRadius (tile, 6);
            PanelStyle.SetBorder (tile, 1, PanelStyle.Colors.CardBorder);
            tile.Add (PanelStyle.Text (title, 12, true));
            var t = PanelStyle.MutedText (text);
            t.style.marginTop = 2;
            tile.Add (t);
            tile.RegisterCallback<MouseDownEvent> (_ => onClick ());
            return tile;
        }

        void BuildCredentials (VisualElement body) {
            cloudFields = new VisualElement ();
            var appRow = PanelStyle.HRow ();
            appIdField = Field ("App ID", "sv_app_... from your project in the SyncVerse dashboard.");
            appIdField.style.flexGrow = 1;
            appIdField.RegisterValueChangedCallback (e => Write (s => s.AppId = e.newValue.Trim ()));
            appRow.Add (appIdField);
            var paste = PanelStyle.SecondaryButton ("Paste", () => {
                string clip = (EditorGUIUtility.systemCopyBuffer ?? string.Empty).Trim ();
                appIdField.value = clip;
            }, "Paste the App ID from the clipboard.");
            paste.style.marginLeft = PanelStyle.S1;
            paste.style.marginRight = 0;
            appRow.Add (paste);
            cloudFields.Add (appRow);
            regionField = Field ("Region", "auto picks the closest region; or a region id from the dashboard.");
            regionField.RegisterValueChangedCallback (e => Write (s => s.Region = string.IsNullOrWhiteSpace (e.newValue) ? "auto" : e.newValue.Trim ()));
            cloudFields.Add (regionField);
            var advanced = new Foldout { text = "Advanced", value = false };
            cloudUrlField = Field ("Cloud URL", "Leave as is unless support asked you to change it.");
            cloudUrlField.RegisterValueChangedCallback (e => Write (s => s.CloudUrl = e.newValue.Trim ()));
            advanced.Add (cloudUrlField);
            cloudFields.Add (advanced);
            var dash = PanelStyle.HRow ();
            dash.style.marginTop = PanelStyle.S1;
            dash.Add (PanelStyle.SecondaryButton ("Open dashboard", () => Application.OpenURL (DashboardUrl), "Create a project and copy its App ID."));
            cloudFields.Add (dash);
            body.Add (cloudFields);

            selfFields = new VisualElement ();
            serverUrlField = Field ("Server URL", "ws://host:port of your SyncVerse server. Use wss:// behind TLS.");
            serverUrlField.RegisterValueChangedCallback (e => Write (s => s.ServerUrl = e.newValue.Trim ()));
            selfFields.Add (serverUrlField);
            var localRow = PanelStyle.HRow ();
            localRow.style.marginTop = PanelStyle.S1;
            localRow.Add (PanelStyle.SecondaryButton ("Use ws://localhost:9000", () => serverUrlField.value = SyncVerseSettings.DefaultServerUrl,
                "The default of a server started with npm start on this machine."));
            selfFields.Add (localRow);
            var hint = PanelStyle.MutedText ("Running locally? " + SetupWizardModel.LocalServerHint);
            hint.style.marginTop = PanelStyle.S1;
            selfFields.Add (hint);
            body.Add (selfFields);
        }

        static TextField Field (string label, string tooltip) {
            var f = new TextField (label) { tooltip = tooltip };
            f.style.marginLeft = 0;
            f.style.marginRight = 0;
            f.style.marginTop = 2;
            f.style.marginBottom = 2;
            f.labelElement.style.minWidth = 90;
            return f;
        }

        void BuildTest (VisualElement body) {
            var row = PanelStyle.HRow ();
            testButton = PanelStyle.PrimaryButton ("Test connection", StartTest, "Connects to the master server from the editor (no Play Mode) and disconnects again.");
            row.Add (testButton);
            body.Add (row);
            testResult = PanelStyle.Text (string.Empty, 12);
            testResult.style.marginTop = PanelStyle.S2;
            body.Add (testResult);
        }

        void BuildSample (VisualElement body) {
            var row = PanelStyle.HRow ();
            var profile = Profile;
            sampleButton = PanelStyle.PrimaryButton ("Add sample scene", AddSample, "Imports the " + profile.SampleName + " sample and creates its scene (added to the build settings).");
            row.Add (sampleButton);
            row.Add (PanelStyle.SecondaryButton (profile.DiagnosticsLabel, () => profile.OpenDiagnostics?.Invoke (), profile.DiagnosticsTooltip));
            body.Add (row);
        }

        void Refresh () {
            if (cards == null) return;
            var facts = Facts ();
            var view = SetupWizardModel.Evaluate (facts);

            int done = view.DoneCount;
            progressLabel.text = view.AllDone ? "All four steps are done." : "Step " + (view.Current + 1) + " of 4  ·  " + done + " done";
            progressMeter.Set (done / 4f, done == 4 ? PanelStyle.Colors.Good : PanelStyle.Colors.Accent);

            for (int i = 0; i < cards.Length; i++) {
                var step = view.Steps[i];
                bool open = expanded[i] || i == view.Current || step.Status == StepStatus.Error || step.Status == StepStatus.Running
                    || (step.Status == StepStatus.Next && i > view.Current);
                cards[i].Set (step, open);
            }

            // Hosting tiles.
            bool has = settings != null;
            SelectTile (cloudTile, has && settings.Mode == SyncVerseConnectMode.Cloud);
            SelectTile (selfTile, has && settings.Mode == SyncVerseConnectMode.SelfHosted);
            moveRow.style.display = has && !facts.SettingsLoadable ? DisplayStyle.Flex : DisplayStyle.None;

            // Credentials.
            bool cloud = !has || settings.Mode == SyncVerseConnectMode.Cloud;
            cloudFields.style.display = cloud ? DisplayStyle.Flex : DisplayStyle.None;
            selfFields.style.display = cloud ? DisplayStyle.None : DisplayStyle.Flex;
            Sync (appIdField, has ? settings.AppId : string.Empty);
            Sync (regionField, has ? settings.Region : "auto");
            Sync (cloudUrlField, has ? settings.CloudUrl : SyncVerseSettings.DefaultCloudUrl);
            Sync (serverUrlField, has ? settings.ServerUrl : SyncVerseSettings.DefaultServerUrl);
            appIdField.SetEnabled (has);
            regionField.SetEnabled (has);
            cloudUrlField.SetEnabled (has);
            serverUrlField.SetEnabled (has);

            // Test.
            var test = view[(int) SetupStepId.TestConnection];
            bool canTest = view[(int) SetupStepId.Credentials].Status == StepStatus.Done && view[(int) SetupStepId.Hosting].Status == StepStatus.Done;
            testButton.SetEnabled (canTest && testMaster == null);
            testButton.text = testMaster != null ? "Testing..." : (test.Status == StepStatus.Done || test.Status == StepStatus.Error ? "Test again" : "Test connection");
            bool showResult = test.Status == StepStatus.Done || test.Status == StepStatus.Error || test.Status == StepStatus.Running;
            testResult.style.display = showResult ? DisplayStyle.Flex : DisplayStyle.None;
            testResult.text = test.Status == StepStatus.Error ? test.Fix : test.Summary;
            testResult.style.color = PanelStyle.StepColor (test.Status);

            // Sample.
            var sample = Profile.Sample;
            string scene = SampleScenePath ();
            sampleButton.text = scene != null ? "Open sample scene" : SampleScenes.IsPending (sample) ? "Importing..." : "Add sample scene";
            sampleButton.SetEnabled (!EditorApplication.isPlaying && !SampleScenes.IsPending (sample));
            cards[3].SetExtra (sampleError);

            doneCard.style.display = view.AllDone ? DisplayStyle.Flex : DisplayStyle.None;
        }

        static void Sync (TextField field, string value) {
            value = value ?? string.Empty;
            if (field.value != value && field.focusController?.focusedElement != field) field.SetValueWithoutNotify (value);
        }

        static void SelectTile (VisualElement tile, bool selected) {
            var p = PanelStyle.Colors;
            PanelStyle.SetBorder (tile, selected ? 2 : 1, selected ? p.Accent : p.CardBorder);
            tile.style.backgroundColor = selected ? new Color (p.Accent.r, p.Accent.g, p.Accent.b, 0.10f) : Color.clear;
        }

        // ---- actions -----------------------------------------------------------------------------------------------

        void ChooseMode (SyncVerseConnectMode mode) {
            if (settings == null) CreateSettings ();
            Write (s => s.Mode = mode);
            expanded[0] = false;
            Refresh ();
        }

        void CreateSettings () {
            if (!AssetDatabase.IsValidFolder ("Assets/Resources")) AssetDatabase.CreateFolder ("Assets", "Resources");
            settings = CreateInstance<SyncVerseSettings> ();
            AssetDatabase.CreateAsset (settings, AssetPath);
            AssetDatabase.SaveAssets ();
        }

        void MoveSettings () {
            if (settings == null) return;
            if (!AssetDatabase.IsValidFolder ("Assets/Resources")) AssetDatabase.CreateFolder ("Assets", "Resources");
            string error = AssetDatabase.MoveAsset (AssetDatabase.GetAssetPath (settings), AssetPath);
            if (!string.IsNullOrEmpty (error)) {
                EditorUtility.DisplayDialog ("SyncVerse", "Could not move the settings asset: " + error + "\nMove it to " + AssetPath + " by hand.", "OK");
            }
            settings = FindSettings ();
            Refresh ();
        }

        void Write (Action<SyncVerseSettings> change) {
            if (settings == null) return;
            Undo.RecordObject (settings, "SyncVerse settings");
            change (settings);
            EditorUtility.SetDirty (settings);
            Refresh ();
        }

        void AddSample () {
            string scene = SampleScenes.FindScene (Profile.Sample);
            if (scene != null) {
                SampleScenes.Open (scene);
                return;
            }
            sampleError = SampleScenes.Add (Profile.Sample);
            Refresh ();
        }

        // ---- connection test (pumped by EditorApplication.update, no Play Mode) -----------------------------------

        void StartTest () {
            if (settings == null) return;
            StopTest ();
            AssetDatabase.SaveAssets ();
            var facts = Facts ();
            runningTarget = SetupWizardModel.TargetOf (facts);
            var mode = settings.Mode;
            var master = new SyncVerseMaster ();
            testMaster = master;
            testStartedAt = EditorApplication.timeSinceStartup;
            string target = runningTarget;
            master.OnConnected += () => {
                string region = string.IsNullOrEmpty (master.Region) ? string.Empty : ", region " + master.Region;
                Finish (new ConnectionTestResult {
                    Status = ConnectionTestStatus.Passed, Target = target,
                    Detail = "Connected: server " + master.ServerVersion + ", protocol " + master.ServerProtocol + region + ".",
                });
            };
            master.OnConnectFailed += (reason) => {
                var err = master.LastError;
                Finish (new ConnectionTestResult {
                    Status = ConnectionTestStatus.Failed, Target = target,
                    Detail = SetupWizardModel.DescribeFailure (mode, PanelStateSelector.Display (master.Url), err?.Code, err?.Message, false),
                });
            };
            EditorApplication.update += PumpTest;
            Refresh ();
            try {
                master.Connect (settings);
            } catch (Exception) {
                Finish (new ConnectionTestResult {
                    Status = ConnectionTestStatus.Failed, Target = target,
                    Detail = SetupWizardModel.DescribeFailure (mode, mode == SyncVerseConnectMode.Cloud ? settings.CloudUrl : settings.ServerUrl, null, null, false),
                });
            }
        }

        void PumpTest () {
            SyncVerseRunner.PumpAll ();
            if (testMaster != null && EditorApplication.timeSinceStartup - testStartedAt > TestTimeoutSeconds) {
                var mode = settings != null ? settings.Mode : SyncVerseConnectMode.SelfHosted;
                Finish (new ConnectionTestResult {
                    Status = ConnectionTestStatus.Failed, Target = runningTarget,
                    Detail = SetupWizardModel.DescribeFailure (mode, PanelStateSelector.Display (testMaster.Url), null, null, true),
                });
            }
        }

        void Finish (ConnectionTestResult result) {
            if (testMaster == null) return;
            SaveTest (result);
            StopTest ();
        }

        // A test still open when Play starts (no domain reload) would keep pumping inside the game; drop it.
        void OnPlayModeChanged (PlayModeStateChange change) {
            if (change == PlayModeStateChange.ExitingEditMode) StopTest ();
        }

        void StopTest () {
            EditorApplication.update -= PumpTest;
            if (testMaster == null) return;
            var m = testMaster;
            testMaster = null;
            m.Disconnect ();
            SyncVerseMaster.ForgetLatest (m);
            Refresh ();
            Repaint ();
        }

        internal static string PackageVersion () => PackageVersion (typeof (SetupWizardWindow));

        /// <summary>The installed version of the package that holds <paramref name="type"/>'s assembly ("" when unknown).</summary>
        internal static string PackageVersion (Type type) {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly ((type ?? typeof (SetupWizardWindow)).Assembly);
            return info != null ? info.version : string.Empty;
        }

        // ---- one step card ------------------------------------------------------------------------------------------

        sealed class StepCard : VisualElement {
            readonly Label badge, title, summary, fix, extra;
            readonly Label pill;
            readonly int number;
            public readonly VisualElement Body;

            public StepCard (int number, Action onHeaderClick) {
                this.number = number;
                var card = PanelStyle.Card ();
                Add (card);

                var head = PanelStyle.HRow ();
                head.tooltip = "Click to show or hide this step.";
                head.RegisterCallback<MouseDownEvent> (_ => onHeaderClick ());
                badge = PanelStyle.Badge (number.ToString (), PanelStyle.Colors.Muted, false);
                head.Add (badge);
                var texts = new VisualElement ();
                texts.style.flexGrow = 1;
                texts.style.flexShrink = 1;
                title = PanelStyle.Text (string.Empty, 13, true);
                texts.Add (title);
                summary = PanelStyle.MutedText (string.Empty);
                summary.style.marginTop = 1;
                texts.Add (summary);
                head.Add (texts);
                pill = PanelStyle.Pill (string.Empty, PanelStyle.Colors.Muted);
                head.Add (pill);
                card.Add (head);

                fix = PanelStyle.Text (string.Empty, 12);
                fix.style.marginTop = PanelStyle.S2;
                fix.style.marginLeft = 32;
                card.Add (fix);

                Body = new VisualElement ();
                Body.style.marginTop = PanelStyle.S2 + 2;
                Body.style.marginLeft = 32;
                card.Add (Body);

                extra = PanelStyle.Text (string.Empty, 12);
                extra.style.marginTop = PanelStyle.S2;
                extra.style.marginLeft = 32;
                extra.style.color = PanelStyle.Colors.Bad;
                card.Add (extra);
            }

            public void Set (WizardStep step, bool open) {
                var color = PanelStyle.StepColor (step.Status);
                bool filled = step.Status == StepStatus.Done || step.Status == StepStatus.Next || step.Status == StepStatus.Error || step.Status == StepStatus.Running;
                badge.style.color = filled ? PanelStyle.Colors.OnFill : color;
                badge.style.backgroundColor = filled ? color : Color.clear;
                PanelStyle.SetBorder (badge, 1.5f, color);
                badge.text = number.ToString ();
                title.text = step.Title;
                summary.text = step.Summary;
                PanelStyle.SetPill (pill, PanelStyle.StepLabel (step.Status), color);
                bool hasFix = step.Status == StepStatus.Error && !string.IsNullOrEmpty (step.Fix);
                fix.text = hasFix ? "How to fix: " + step.Fix : string.Empty;
                fix.style.color = PanelStyle.Colors.Bad;
                fix.style.display = hasFix && step.Id != SetupWizardModel.StepTest ? DisplayStyle.Flex : DisplayStyle.None;
                Body.style.display = open && step.Status != StepStatus.Locked ? DisplayStyle.Flex : DisplayStyle.None;
                style.opacity = step.Status == StepStatus.Locked ? 0.55f : 1f;
            }

            public void SetExtra (string text) {
                extra.text = text ?? string.Empty;
                extra.style.display = string.IsNullOrEmpty (text) ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }
    }

    /// <summary>
    /// Opens the wizard once per project after a package is first imported: the SDK's when the project has no settings
    /// yet, an add-on's (Voice, Chat) while its sample scene is missing. Every profile seen is marked shown, so each opens
    /// at most once per project; when several are new together, the highest priority wins.
    /// </summary>
    [InitializeOnLoad]
    static class SetupWizardFirstRun {
        static bool scheduled;

        static SetupWizardFirstRun () {
            WizardProfile.Register (SetupWizardWindow.SdkProfile);
        }

        public static void Schedule () {
            if (scheduled) return;
            scheduled = true;
            EditorApplication.delayCall += Run;
        }

        static void Run () {
            scheduled = false;
            if (Application.isBatchMode || !string.IsNullOrEmpty (Environment.GetEnvironmentVariable ("SYNCVERSE_NO_WIZARD"))) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var wanted = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>> ();
            foreach (var profile in WizardProfile.All) {
                string key = WizardProfile.ProjectKey ("SyncVerse.Setup.Shown." + profile.Id + ".");
                if (EditorPrefs.GetBool (key, false)) continue;
                EditorPrefs.SetBool (key, true);
                bool wants;
                try {
                    wants = profile.WantsFirstRun == null || profile.WantsFirstRun ();
                } catch (Exception) {
                    wants = false;
                }
                if (wants) wanted.Add (new System.Collections.Generic.KeyValuePair<string, int> (profile.Id, profile.Priority));
            }
            string pick = WizardProfile.PickFirstRun (wanted);
            if (pick != null) SetupWizardWindow.Open (pick);
        }
    }
}
