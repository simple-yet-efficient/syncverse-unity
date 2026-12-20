# SyncVerse Quickstart

One scene that connects, joins the room `quickstart`, says hello with a buffered RPC and updates a player property five
times a second.

1. **Window > SyncVerse > Setup Wizard**: choose Cloud (App ID) or Self-hosted (`ws://localhost:9000`), test the
   connection, then **Add sample scene**. The wizard creates `SyncVerse Quickstart.unity` next to this file.
2. Press **Play**. The overlay shows the room, player count and ping.
3. Open **Window > SyncVerse > Diagnostics** for the connection state, room, player id, master client, ping, messages
   in/out per second and the buffered log.
4. Join from a second editor or a build: both appear in the same room, and the newcomer receives every earlier hello
   (the buffered log grows by one per player).

Running your own server: `npm install && npm start` in the SyncVerseServer folder (listens on `ws://localhost:9000`).
