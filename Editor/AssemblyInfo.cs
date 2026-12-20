using System.Runtime.CompilerServices;

// The panel view-models are internal; the EditMode tests exercise them directly.
[assembly: InternalsVisibleTo ("SyncVerse.Tests.Editor")]
// SyncVerse Voice and SyncVerse Chat build their panels on this kit (PanelStyle, PanelKit, SampleScenes, WizardProfile)
// so all SyncVerse windows look and behave the same. Internal, not public API: it may change between minor versions.
[assembly: InternalsVisibleTo ("SyncVerse.Voice.Editor")]
[assembly: InternalsVisibleTo ("SyncVerse.Voice.Tests.Editor")]
[assembly: InternalsVisibleTo ("SyncVerse.Chat.Editor")]
[assembly: InternalsVisibleTo ("SyncVerse.Chat.Tests.Editor")]
