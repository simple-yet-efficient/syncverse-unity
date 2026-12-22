namespace SyncVerse {
    /// <summary>A player in a room. Ids start at 1 and are never reused within a room's lifetime.</summary>
    public sealed class Player {
        public ushort Id { get; internal set; }
        public string NickName { get; internal set; }
        /// <summary>Custom properties. Change the local player's with <see cref="SetCustomProperties"/>.</summary>
        public StringDictionary Props { get; } = new StringDictionary ();
        public SyncVerseRoom Room { get; }
        public bool IsLocal { get; }
        public bool IsMasterClient => Room != null && Room.MasterClient == this;
        /// <summary>
        /// Round trip between this player and the room server in ms, measured by the server (feature "rtt", see
        /// <see cref="SyncVerseRoom.OnPlayerRttUpdated"/>). -1 when unknown or while the player is reconnecting.
        /// </summary>
        public int ServerRtt { get; internal set; } = -1;
        /// <summary>False while the player's seat is held after a drop (feature "resume"); see <see cref="SyncVerseRoom.OnPlayerConnectionChanged"/>.</summary>
        public bool IsConnected { get; internal set; } = true;

        internal Player (SyncVerseRoom room, ushort id, string nickName, bool isLocal) {
            Room = room;
            Id = id;
            NickName = nickName ?? string.Empty;
            IsLocal = isLocal;
        }

        /// <summary>Merges a delta into this player's props (local player only). Empty-string values delete.</summary>
        public void SetCustomProperties (StringDictionary delta) {
            if (!IsLocal) {
                SyncVerseLog.Error ("Only the local player's properties can be set");
                return;
            }
            Room.SetPlayerProps (delta);
        }

        public void SetCustomProperty (string key, string value) {
            SetCustomProperties (new StringDictionary { [key] = value ?? string.Empty });
        }

        public override string ToString () {
            return $"{NickName}#{Id}{(IsLocal ? " (me)" : "")}{(IsMasterClient ? " (master)" : "")}";
        }
    }
}
