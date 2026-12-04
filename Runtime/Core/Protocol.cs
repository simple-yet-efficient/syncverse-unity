namespace SyncVerse {
    /// <summary>Wire-level constants. Mirrors the server's src/protocol/ProtocolVersion.ts and CONTRACT.md.</summary>
    public static class Protocol {
        /// <summary>Bumped on any incompatible wire change. The client refuses servers with a different value.</summary>
        public const int Version = 2;

        /// <summary>Largest frame the server accepts by default (MAX_PAYLOAD). Keep client buffers at or below this.</summary>
        public const int MaxFrameSize = 64 * 1024;

        public const string MasterPath = "master";

        /// <summary>Close code after an operator kicked the player.</summary>
        public const int CloseKicked = 4002;
    }

    public enum LogLevel { None = 0, Error = 1, Warning = 2, Info = 3, Verbose = 4 }

    /// <summary>Tiny logger so SDK noise can be turned down in one place.</summary>
    public static class SyncVerseLog {
        public static LogLevel Level = LogLevel.Warning;

        public static void Verbose (string message) { if (Level >= LogLevel.Verbose) UnityEngine.Debug.Log ("[SyncVerse] " + message); }
        public static void Info (string message) { if (Level >= LogLevel.Info) UnityEngine.Debug.Log ("[SyncVerse] " + message); }
        public static void Warning (string message) { if (Level >= LogLevel.Warning) UnityEngine.Debug.LogWarning ("[SyncVerse] " + message); }
        public static void Error (string message) { if (Level >= LogLevel.Error) UnityEngine.Debug.LogError ("[SyncVerse] " + message); }
    }
}
