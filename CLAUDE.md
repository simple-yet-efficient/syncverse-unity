# syncverse-unity — CLAUDE.md

The **SyncVerse Unity SDK** as a UPM package (`com.syncverse.unity`, namespace `SyncVerse`). Users install it by git URL (`https://github.com/simple-yet-efficient/syncverse-unity.git#vX.Y.Z`). It talks to the SyncVerse server over WebSocket: master channel is JSON (in binary frames), room channel is hand-rolled binary. Every byte is in `CONTRACT.md` (**protocol 2**).

Related repos (sibling folders when checked out side by side):
- `syncverse-samples`: the Unity project used to develop and demo this package (harness, Tanks, Player prefab).
- `syncverse-server`: the open-source server (TypeScript). `syncverse-cloud` (private) uses it as a git submodule at `packages/server`.

Two ways to connect: **self-hosted** (`master.Connect ("ws://host:9000")`) or **SyncVerse Cloud** (`master.ConnectCloud (appId, token)`, or `master.Connect ()` with a `Resources/SyncVerseSettings` asset).

## Develop

- Open `../syncverse-samples` in Unity 2021.3 and point its manifest at this folder: `"com.syncverse.unity": "file:../../syncverse-unity"` (don't commit that line; the samples repo pins the git URL).
- Headless: `cd "Tools~/CompileCheck" && dotnet build SyncVerse.Runtime.csproj && dotnet build SyncVerse.Editor.csproj && dotnet test SyncVerse.Tests.csproj` (needs .NET 8 + a Unity 2021.3 install; no project needed).
- Unity 2021.3 is the floor; C# 9 / .NET Standard 2.1 (`Span<T>`, `BinaryPrimitives`); no `record`, no `init`.
- **Every file and folder needs a committed `.meta`.** Git packages are read-only in `Library/PackageCache`, so Unity ignores assets without one. New files: create the `.meta` with a fresh random GUID. Folders ending in `~` (`Tools~`) and dotfiles are ignored by Unity and need none.
- Release: bump `package.json` `version`, add a `CHANGELOG.md` entry, commit, tag `vX.Y.Z`, push the tag.

## Layout

```
package.json                  com.syncverse.unity; depends on com.unity.nuget.newtonsoft-json 3.2.1
Runtime/                      asmdef "SyncVerse" (references SimpleWebTransport by GUID)
  Core/        Protocol (Version 2, MaxFrameSize), SyncVerseStream (LE reader/writer), StringDictionary, RpcArgs, ConnectDiagnostics (/check after a refused handshake)
  Master/      MasterMessageType, MasterMessages (JSON DTOs, RoomInfo, RoomOptions), SyncVerseMaster (Connect / ConnectCloud, AuthToken / TokenProvider, lobby cache, ConnectToRoom)
  Room/        RoomMessageType, RoomMessages (binary frames), Player, SyncVerseRoom (join/leave, props, Instantiate/Destroy, views, RPCs, ownership)
  Transport/   datagram side channel (CONTRACT §2.13): DatagramLink (bind → WebRTC, then WebTransport → rebind; port of syncverse-js bindDatagrams), WebGLDatagramConnector + Plugins/SyncVerseDatagram.jslib (port of syncverse-js datagram.ts), NullDatagramConnector elsewhere, SyncVerseTransportReadout (debug overlay)
  Views/       SyncVerseView, RpcTarget + [SyncRPC], RpcDispatcher (MethodInfo.Invoke, IL2CPP safe), Observables/ (SyncTransform, SyncTransformAdvanced, SyncAnimator, SyncRigidbody)
  Avatars/     AvatarProfile (`avatar` player prop, PlayerPrefs), SyncVerseAvatar (loads the owner's GLB; static Loader), AvaturnCreator + AvaturnExport (WebGL iframe via WebGL/SyncVerseAvaturn.jslib), GltfFast/ (own asmdef, SYNCVERSE_GLTFAST version define; file also #if-guarded so compile-check passes without glTFast)
  SyncVerseRunner.cs          hidden singleton pumping every SimpleWebClient each frame; PumpAll() for editor tools
  SyncVerseSettings.cs        ScriptableObject at Resources/SyncVerseSettings: Mode, AppId, Region, CloudUrl, ServerUrl, LogLevel, UseDatagrams
Editor/                       asmdef SyncVerse.Editor: CloudSetupWindow (SyncVerse > Cloud Setup)
Tests/Editor/                 EditMode tests: VectorTests (golden frames, rooms.json from the server), StreamTests, CloudTests, DatagramLinkTests
ThirdParty/SimpleWebTransport vendored James-Frowen SimpleWebTransport 2.2.2 (MIT, own asmdef)
Tools~/CompileCheck/          dotnet projects for headless build + tests
CONTRACT.md                   wire protocol (identical copy in the server)
```

## Runtime flow

```
SyncVerseMaster.Connect(url)          → Welcome (protocol check) → OnConnected
  .CreateRoom / GetRoomByName / JoinRandomRoom(cb)   (reqId matched)
  .ConnectToRoom(RoomInfo)            → new SyncVerseRoom (disconnects master by default)
SyncVerseRoom  OnConnected → Join(nick, props) → OnJoined (LocalPlayer.Id set, MasterClient known)
  before OnJoined the room already receives PlayerJoinedEvents, Instantiates and buffered RPCs (late-join sync)
  .Instantiate(prefab, pos, rot, OwnershipMode, data) → local spawn + Instantiate frame
SyncVerseView  Update: if IsMine, every 1/SendRate s → observables.OnSerializeView(writing) → Unreliable/Reliable frame
  .RPC(method, RpcTarget, args) → SyncVerseRoom.SendRpc → RpcDispatcher on receivers (and locally for All/AllBuffered/…)
```

- One `SimpleWebClient` per connection; `SyncVerseRunner` drains their queues in `Update`, so every callback is on the main thread.
- Remote prefabs are instantiated **inactive**, set up (`ViewId`, `Owner`, `InstantiationData`), then activated.
- Datagrams (WebGL players only): after `OnJoined` the room binds (0x0d → 0x14) and, if the server's `transports` bits and the browser allow, moves `Unreliable` frames ≤ `maxDatagramSize` to a WebRTC data channel (tried first) or WebTransport. Everything else stays on the WebSocket; any failure (old server, `Unavailable`, 1.5 s bind / 4 s setup timeout) leaves state there too. A WebRTC failure re-binds before trying WebTransport (the token is single use). Channel events are queued and delivered from the room's tick. `SyncVerseRoom.Transport` / `TransportReason` / `OnTransportChanged` / `DatagramStats` expose it; `SyncVerseSettings.UseDatagrams` (default on) or `room.UseDatagrams = false` before joining turns it off. Editor and non-WebGL players report "unavailable on this platform" and never send the bind.
- Scene views: non-zero `sceneViewId` (assigned in the editor by `OnValidate`); owner = master client, always.

## Cloud (protocol 2)

- `ConnectCloud (appId, token = null, cloudUrl = null, region = null)` → `wss://<cloud>/master?appId=..&token=..&region=..&protocol=2`. Default `CloudUrl` (`SyncVerseSettings.DefaultCloudUrl`) is the hosted test server `wss://realtime.syncverse.online` (the old `wss://syncverse.aqaddoura.com` keeps serving shipped builds); that constant is the one place to change. v0.2.0 still has the dead placeholder `wss://connect.syncverse.example`.
- Refusals are HTTP errors before the upgrade. After a failed handshake the SDK asks `GET <same URL>/check` (`ConnectDiagnostics`) for `{ok, code, message}` → `LastError` + `OnConnectRejected (ConnectErrorCode, msg)` then `OnConnectFailed`. Successful connects never call /check.
- In-room: `ErrorEvent(Kicked)` → `OnKicked` (then close 4002). `RoomErrorCode` 10–11 are reserved.
- Room tickets expire after ~30 s: refresh with `GetRoomById` before `ConnectToRoom` if a `RoomInfo` is old.

## Conventions

- Namespace `SyncVerse`, one type per file except message DTO groups. Space before call parens `Foo (x)`, K&R braces, 4 spaces.
- Binary messages: `sealed class X : RoomMessage` + `static ArraySegment<byte> Encode(...)`; decode in `RoomMessage.Decode`.
- **Enum values are the contract**; keep them identical to the server's TS enums.
- Never call SDK methods off the main thread.
- Script GUIDs of `SyncVerseView`, `SyncTransform`, `SyncAnimator` are referenced by prefabs in user projects and in `syncverse-samples`: never regenerate those `.meta` files.

## When changing the protocol

1. Edit the C# enum / codec here and the TS twin in `syncverse-server/src/**`.
2. `npm run vectors` in the server, copy `test/vectors/rooms.json` to `Tests/Editor/rooms.json`.
3. Update **both** `CONTRACT.md` copies; bump `Protocol.Version` / `PROTOCOL_VERSION` if incompatible.
4. `dotnet test` in `Tools~/CompileCheck`, then the editor Test Runner, then the harness in `syncverse-samples`.
