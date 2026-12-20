# SyncVerse for Unity

Multiplayer rooms for Unity games. Create or join a room, spawn networked objects, sync their state and call RPCs, against **SyncVerse Cloud** (paste an App ID) or your own [SyncVerse server](https://github.com/simple-yet-efficient/syncverse-server).

- Rooms and a live lobby, room and player properties, master client handover
- Networked objects with ownership (fixed, take over, request)
- Smooth remote movement: transform, animator and rigidbody sync with interpolation
- RPCs, including buffered RPCs that late joiners receive in order
- Works on Windows, macOS, Linux, Android, iOS and WebGL

Requires Unity 2021.3 or newer.

## Install

In Unity: **Window > Package Manager > + > Add package from git URL**, then paste

```
https://github.com/simple-yet-efficient/syncverse-unity.git#v0.2.0
```

or add it to `Packages/manifest.json`:

```json
"com.syncverse.unity": "https://github.com/simple-yet-efficient/syncverse-unity.git#v0.2.0"
```

Drop the `#v0.2.0` to follow `main`. Newtonsoft JSON (`com.unity.nuget.newtonsoft-json`) is installed with it.

## Connect

**SyncVerse Cloud**: open **Window > SyncVerse > Setup Wizard** (it also opens by itself after the first import), pick SyncVerse Cloud, paste your App ID, press **Test connection** (to try the hosted test server, see [below](#try-the-hosted-test-server)). This creates `Assets/Resources/SyncVerseSettings.asset`, which `Connect ()` reads.

**Your own server**: `master.Connect ("ws://localhost:9000")`.

```csharp
using SyncVerse;
using UnityEngine;

public class QuickStart : MonoBehaviour {
    readonly SyncVerseMaster master = new SyncVerseMaster ();

    void Start () {
        master.OnConnectFailed += reason => Debug.LogError ("SyncVerse: " + reason);
        // Creates "my-room", or joins it if it already exists (the response then carries the existing room).
        master.OnConnected += () => master.CreateRoom ("my-room", new RoomOptions { MaxPlayers = 8 }, res => {
            if (res.Room == null) { Debug.LogError ("SyncVerse: create failed: " + res.Status); return; }
            var room = master.ConnectToRoom (res.Room);
            room.OnConnected += () => room.Join ("Player" + Random.Range (1, 1000));
            room.OnJoined += () => room.Instantiate ("Player", Vector3.zero, Quaternion.identity);
        });
        master.Connect (); // no URL: uses the SyncVerseSettings asset
    }
}
```

`Instantiate` loads the prefab from a `Resources` folder; give it a `SyncVerseView` and a `SyncTransform`.

## Fast path for state (datagrams)

Reliable traffic (joins, props, RPCs, instantiate) always uses the WebSocket. `Unreliable` view state can use an unordered, no-retransmit side channel when the server advertises one (CONTRACT §2.13):

| Player | Side channel | How to turn it on |
|---|---|---|
| WebGL | WebRTC data channel, then WebTransport | On by default (`SyncVerseSettings.UseDatagrams`) |
| Android, iOS, Windows, macOS, Linux, editor | WebRTC data channel | Install `com.unity.webrtc` 3.0+ (Unity 6), then tick `SyncVerseSettings.NativeWebRtc` (or set `SyncVerseRoom.NativeWebRtcByDefault = true`) |

If the server, the platform or the network can't do it, state stays on the WebSocket. If the first bind fails, it is retried once after 2 s. `SyncVerseRoom.Transport`, `OnTransportChanged` and the `SyncVerseTransportReadout` component show which path is in use.

## Try the hosted test server

1. Sign up at https://syncverse.online/login (free), create a project and copy its App ID from **Overview**.
2. **Window > SyncVerse > Setup Wizard**: pick SyncVerse Cloud, paste the App ID, Cloud URL `wss://realtime.syncverse.online` (the default on `main`; `v0.2.0` still has a dead placeholder, so set it there), **Test connection**.
3. Press Play with the `QuickStart` above. Room URLs (`wss://realtime.syncverse.online/rooms/<id>`) come from `CreateRoom` / `JoinRoom`; never hard-code them.

Full guide, free plan limits and errors: https://syncverse.online/docs. Builds shipped with the old default `wss://syncverse.aqaddoura.com` keep working: that host still serves `/master` and `/rooms/` with no redirect.

## Editor panels

- **Window > SyncVerse > Setup Wizard**: hosting (self-hosted or Cloud), server URL or App ID, connection test, the
  Quickstart sample scene. Each step shows whether it is done and what to do next.
- **Window > SyncVerse > Diagnostics**: live in Play Mode. Connection, room, player id, master client, ping, messages
  per second, bandwidth and the buffered log. When something is wrong it says what to do.

SyncVerse Voice and SyncVerse Chat add their own pages (Voice Setup / Voice Diagnostics, Chat Setup / Chat Diagnostics)
with the same look.

## Samples

The example project (tanks, third-person movement, a test harness) is in [syncverse-samples](https://github.com/simple-yet-efficient/syncverse-samples).

## Running the tests

Add the package to `testables` in your project's `Packages/manifest.json`, then use **Window > General > Test Runner > EditMode**:

```json
"testables": ["com.syncverse.unity"]
```

Without the editor, `Tools~/CompileCheck` builds the package and runs the codec tests with the .NET SDK (see its README).

## Protocol

`CONTRACT.md` describes every message on the wire. It is identical to the copy in the server repository.

## Docs and help

- [Unity SDK guide](https://syncverse.online/docs/sdk-unity): install, connect, rooms, state and RPCs, chat and voice support
- [Unity quickstart](https://syncverse.online/docs/quickstart)
- [Choose your SDK](https://syncverse.online/docs/choose-sdk): every engine SDK side by side, with its status
- [Troubleshooting and FAQ](https://syncverse.online/docs/troubleshooting): connection refusals, tickets, CORS and allowed origins, WebGL frames, microphone permissions, iOS and Android
- [Report a bug](https://syncverse.online/docs/report-a-bug): where issues go and what to include
- Add-ons: [VoiceVerse](https://voiceverse.online) (voice chat, `com.syncverse.voice`) and [ChatVerse](https://sendverse.online) (text chat, `com.syncverse.chat`)

## License

MIT, see `LICENSE.md`. Includes [SimpleWebTransport](https://github.com/James-Frowen/SimpleWebTransport) 2.2.2 by James Frowen (MIT).
