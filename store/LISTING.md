# Asset Store listing: SyncVerse

Draft copy for the Unity Asset Store submission of `com.syncverse.unity`. The fields follow the order of the publisher portal's metadata form. The tone matches the other Simple yet Efficient (SyE) listings (Universal Integration for Google Sign-In, Biometrics Authentication, REST Express, Scene Compass): a one-line summary, a plain description, a short list of what's in it, links to the docs.

All URLs use the temporary `aqaddoura.com` domain. Replace them in one pass when the final domain is decided (syncverse-cloud#7).

## Title

SyncVerse: Multiplayer Rooms

(29 characters. Alternative: "SyncVerse Multiplayer Networking".)

## Short description (summary)

Multiplayer rooms for Unity: lobby, networked objects with ownership, interpolated state sync and buffered RPCs. Use the free hosted test server or run the open-source server yourself.

(185 characters.)

## Long description

SyncVerse adds room-based multiplayer to your Unity project. Players connect to a lobby, create or join rooms, spawn networked objects and call RPCs on them. Late joiners get the current room state and the buffered RPCs in the order they were sent, so they see the same game as everyone else.

It connects to SyncVerse Cloud with an App ID, or to the open-source SyncVerse server (Node.js, MIT) on your own machine. The free test plan needs no credit card: sign up, create a project, paste its App ID in **SyncVerse > Cloud Setup**, press Play.

The same code runs on desktop, mobile and WebGL. Everything goes over WebSockets in a compact binary format, so browser builds work without a relay or extra plugins.

Key features

- Lobby with a live room list: create, join by name, join random; rooms can be closed or hidden from the list
- Room, public and player properties, synced to everyone and merged on change
- Master client with automatic handover when it leaves
- Networked objects (`SyncVerseView`) spawned from `Resources`, plus scene objects
- Ownership: Fixed, Takeover or Request, with transfer events
- State sync components: `SyncTransform`, `SyncTransformAdvanced` (snapshot interpolation on a shared server clock), `SyncAnimator`, `SyncRigidbody`
- RPCs with a `[SyncRPC]` attribute: All, Others, MasterClient, AllViaServer (same order for everyone), plus buffered and last-buffered variants for late joiners
- Access tokens, room tickets and readable refusal reasons for SyncVerse Cloud
- Editor window to set the App ID and test the connection
- Full C# source, MIT licence

What you need

- Unity 2021.3 or newer
- A SyncVerse Cloud App ID (free test plan: 2 projects, 20 concurrent users per project, 16 players per room), or your own server (Node.js 18+, see the syncverse-server README)

Documentation: https://syncverse.aqaddoura.com/docs

Free test server sign-up: https://syncverse.aqaddoura.com/login?plan=free

A complete game built with it, Hot Potato, is free on the Asset Store and playable at https://play.syncverse.aqaddoura.com.

I hope it is as simple as you need.

## Technical details

- Package: `com.syncverse.unity` 0.2.0 (UPM layout, assembly definitions `SyncVerse`, `SyncVerse.Editor`, `SyncVerse.Tests.Editor`)
- Dependency: Newtonsoft JSON (`com.unity.nuget.newtonsoft-json` 3.2.1), resolved by the Package Manager
- Transport: WebSockets (ws/wss) through the embedded SimpleWebTransport 2.2.2 (MIT, James Frowen). Binary little-endian room protocol, JSON lobby protocol in binary frames. Wire spec in `CONTRACT.md`.
- Networking model: room-based relay with a server-authoritative check on ownership, master-only properties and view updates. No dedicated game server code needed.
- Sync modes per view: Off, Unreliable (every tick), UnreliableOnChange (default), Reliable (on change); send rate per view
- Server clock estimate (`SyncVerseRoom.ServerTimeMs`) for timers and interpolation
- Render pipeline: not applicable (no rendering code). Works with Built-in, URP and HDRP.
- Scripting backends: Mono and IL2CPP. RPC methods are found by reflection; keep them with `[Preserve]` or `link.xml` if you strip aggressively.
- No native plugins. One `.jslib` for the WebGL WebSocket.
- Source: all C#, no DLLs
- Tests: EditMode tests for codecs and golden protocol frames (add the package to `testables`)

## Supported platforms and versions

| | |
|---|---|
| Unity | 2021.3 LTS, 2022.3 LTS, Unity 6 (6000.0 and 6000.3 tested by compile check) |
| Platforms | Windows, macOS, Linux, Android, iOS, WebGL |
| Render pipelines | Built-in, URP, HDRP (no rendering code) |
| Server | SyncVerse Cloud (hosted protocol 2) or syncverse-server, self-hosted |

## Pricing

Free. The package is MIT and already free through the Package Manager git URL. A free Asset Store listing is for discovery, and paid plans live on the hosted service, not on the package.

## Category

Tools / Network

## Keywords

The portal accepts a limited number of tags; these are in priority order. Competitor product names are left out on purpose (the submission guidelines don't allow other brands in keywords).

multiplayer, networking, netcode, rooms, lobby, matchmaking, rpc, websocket, webgl multiplayer, state sync, interpolation, ownership, realtime, open source

## Media shot list

Screenshots (1920x1080 PNG, no device frames; the first image is the cover):

1. Cover: Hot Potato with 6 players on the island, the SyncVerse wordmark and "Multiplayer rooms for Unity" (brand assets from Mohammed; do not restyle).
2. Two Unity Game views side by side (editor + WebGL build) with the same room, a remote character mid-move, showing interpolation.
3. **SyncVerse > Cloud Setup** window with an App ID pasted and "Connected" after **Test connection**.
4. The QuickStart script from the README in the code editor, under 20 lines, next to a running scene.
5. Inspector of a networked prefab: `SyncVerseView` (ownership mode, sync mode) and `SyncTransformAdvanced`.
6. The SyncVerse Cloud dashboard: project overview with App ID, live CCU and rooms.
7. Diagram: client, lobby (master), rooms, late joiner receiving the buffered log.
8. Feature grid: rooms and lobby, ownership, state sync, buffered RPCs, WebGL, open-source server.

Video (60 to 90 seconds, 1080p, no voice needed, captions on screen):

1. 0:00 Hot Potato in a browser with 4 players passing the potato (from play.syncverse.aqaddoura.com).
2. 0:10 Unity: Package Manager, add the git URL or import from the Asset Store.
3. 0:20 Cloud Setup: sign up for the free plan in the browser, copy the App ID, paste, Test connection.
4. 0:35 Add `SyncVerseView` + `SyncTransformAdvanced` to a cube prefab in `Resources`, add the QuickStart script, press Play.
5. 0:50 Open a second client (build or ParrelSync clone), both cubes move smoothly on both screens.
6. 1:05 Late join: a third client joins and sees the current state.
7. 1:15 End card: docs URL, free test server URL, "Open source server on GitHub".

## Links

- Documentation: https://syncverse.aqaddoura.com/docs
- Free test server: https://syncverse.aqaddoura.com/login?plan=free
- Source (once public): https://github.com/simple-yet-efficient/syncverse-unity
- Server (once public): https://github.com/simple-yet-efficient/syncverse-server
- Discord: TODO (invite link)
- Support e-mail: the publisher support contact

## Package contents

```
com.syncverse.unity/
  package.json, README.md, CHANGELOG.md, LICENSE.md, CONTRACT.md
  Runtime/
    SyncVerse.asmdef
    SyncVerseRunner.cs, SyncVerseSettings.cs
    Core/       Protocol, SyncVerseStream, RpcArgs, StringDictionary, ConnectDiagnostics
    Master/     SyncVerseMaster (lobby), messages
    Room/       SyncVerseRoom, Player, messages
    Views/      SyncVerseView, RpcDispatcher, RpcTarget
    Views/Observables/  SyncTransform, SyncTransformAdvanced, SyncAnimator, SyncRigidbody
  Editor/       SyncVerse.Editor.asmdef, CloudSetupWindow (SyncVerse > Cloud Setup)
  Tests/Editor/ codec and golden-frame tests (rooms.json)
  ThirdParty/SimpleWebTransport/  WebSocket transport 2.2.2 (MIT), WebGL .jslib
```

About 70 source files, under 1 MB. No art, no scenes. For a sample scene see the Hot Potato listing or syncverse-samples.

## Submission notes

- Asset Store packages that ship UPM content are uploaded as a "UPM package" or "hybrid package" from Asset Store Publisher Tools. The listing above assumes the package is uploaded from `Packages/com.syncverse.unity` in a host project.
- `Tools~/` and `CLAUDE.md` are repository files and stay out of the upload.
- The Asset Store review asks for a demo; point reviewers at the Hot Potato package and the README QuickStart.
