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

**SyncVerse Cloud**: open **SyncVerse > Cloud Setup**, paste your App ID, press **Test connection** (to try the hosted test server, see [below](#try-the-hosted-test-server)). This creates `Assets/Resources/SyncVerseSettings.asset`, which `Connect ()` reads.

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

## Try the hosted test server

There is a hosted SyncVerse Cloud test server you can use right now, no server to run. The domain is temporary and will change; this table is the place to update when it does.

| What | Where |
|---|---|
| Sign up / dashboard | https://syncverse.aqaddoura.com/login (email magic link; new accounts are on the Free plan) |
| Docs | https://syncverse.aqaddoura.com/docs |
| Cloud URL (gateway) | `wss://syncverse.aqaddoura.com` |

1. Sign up at the dashboard link and create a project.
2. On the project's **Overview** page, copy the **App ID** (`sv_app_...`).
3. In Unity open **SyncVerse > Cloud Setup**. Press **Create settings asset** if there is none, set **Mode** to `Cloud`, paste the App ID and set **Cloud URL** to `wss://syncverse.aqaddoura.com`.
   On `main` that is already the default (`SyncVerseSettings.DefaultCloudUrl`). The `v0.2.0` tag still defaults to the dead placeholder `wss://connect.syncverse.example`, so set it by hand there.
4. Press **Test connection**. It should report `Connected: server ..., protocol 2`. An unknown App ID is refused with `InvalidAppId`.
5. Press Play with the `QuickStart` script above. `master.Connect ()` reads the settings asset and opens `wss://syncverse.aqaddoura.com/master?appId=...`. Rooms come back from `CreateRoom` / `JoinRoom` as `wss://syncverse.aqaddoura.com/rooms/<roomId>`; `ConnectToRoom` uses that URL, so never hard-code a room id or room URL.

Without the settings asset, pass the values in code: `master.ConnectCloud ("sv_app_...", null, "wss://syncverse.aqaddoura.com")`.

Free plan limits on the test server: 2 projects per account, 20 concurrent connections per project (a lobby socket and a room socket each count), 16 players per room, 10 open rooms per project. The server runs in the EU (DigitalOcean, Frankfurt). Details: https://syncverse.aqaddoura.com/docs/limits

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

## License

MIT, see `LICENSE.md`. Includes [SimpleWebTransport](https://github.com/James-Frowen/SimpleWebTransport) 2.2.2 by James Frowen (MIT).
