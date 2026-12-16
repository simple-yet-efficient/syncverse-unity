using System.Collections.Generic;
using SyncVerse;
using UnityEngine;

// Browser end-to-end probe for the datagram side channel. Query: ?server=ws://host:port&room=name&dg=1
public sealed class E2E : MonoBehaviour {
    readonly SyncVerseMaster master = new SyncVerseMaster ();
    readonly Dictionary<SyncVerseView, Vector3> remote = new Dictionary<SyncVerseView, Vector3> ();
    SyncVerseRoom room;
    GameObject mine;
    int remoteMoves;
    float next;

    static Dictionary<string, string> Query () {
        var q = new Dictionary<string, string> ();
        var url = Application.absoluteURL ?? "";
        int i = url.IndexOf ('?');
        if (i < 0) return q;
        foreach (var kv in url.Substring (i + 1).Split ('&')) {
            int e = kv.IndexOf ('=');
            if (e > 0) q[kv.Substring (0, e)] = System.Uri.UnescapeDataString (kv.Substring (e + 1));
        }
        return q;
    }

    void Start () {
        Application.runInBackground = true;
        Application.targetFrameRate = 30;
        var q = Query ();
        string server = q.TryGetValue ("server", out var s) ? s : "ws://127.0.0.1:9000";
        string roomName = q.TryGetValue ("room", out var r) ? r : "e2e";
        SyncVerseRoom.UseDatagramsByDefault = !(q.TryGetValue ("dg", out var d) && d == "0");
        Debug.Log ($"E2E start server={server} room={roomName} datagrams={SyncVerseRoom.UseDatagramsByDefault}");
        master.OnConnectFailed += why => Debug.Log ("E2E master failed " + why);
        master.OnConnected += () => master.CreateRoom (roomName, new RoomOptions { MaxPlayers = 8 }, res => {
            if (res.Room == null) { Debug.Log ("E2E create failed " + res.Status); return; }
            room = master.ConnectToRoom (res.Room);
            room.OnTransportChanged += (t, why) => Debug.Log ($"E2E transport {t} ({why})");
            room.OnViewInstantiated += v => { if (!v.IsMine) remote[v] = v.transform.position; };
            room.OnConnected += () => room.Join ("P" + Random.Range (1, 1000));
            room.OnJoined += () => {
                mine = room.Instantiate ("Player", Vector3.zero, Quaternion.identity);
                Debug.Log ("E2E joined id=" + room.LocalPlayer.Id);
            };
        });
        master.Connect (server);
    }

    void Update () {
        if (mine != null) mine.transform.position = new Vector3 (Mathf.Sin (Time.time * 3f) * 5f, Mathf.Cos (Time.time * 3f) * 5f, 0f);
        var keys = new List<SyncVerseView> (remote.Keys);
        foreach (var v in keys) {
            if (v == null) { remote.Remove (v); continue; }
            var p = v.transform.position;
            if ((p - remote[v]).sqrMagnitude > 1e-6f) remoteMoves++;
            remote[v] = p;
        }
        if (Time.time >= next) {
            next = Time.time + 1f;
            Debug.Log ($"E2E stat {SyncVerseTransportReadout.Describe (room)} | remoteViews {remote.Count} remoteMoves {remoteMoves}");
        }
    }
}
