using System;
using UnityEngine;

namespace SyncVerse {
    /// <summary>Type tags for RPC arguments. Values are the wire contract (CONTRACT.md §2.8).</summary>
    public enum RpcArgType : byte {
        Null = 0,
        Byte = 1,
        Bool = 2,
        Short = 3,
        Int = 4,
        Long = 5,
        Float = 6,
        Double = 7,
        String = 8,
        Vector2 = 9,
        Vector3 = 10,
        Quaternion = 11,
        Color = 12,
        ByteArray = 13,
        IntArray = 14,
        FloatArray = 15,
        StringArray = 16,
        UShort = 17,
    }

    /// <summary>
    /// Serializes RPC argument lists: u8 count, then per argument a u8 tag and its payload.
    /// Enums are sent as Int. Unsupported types throw at call time so mistakes surface on the caller.
    /// </summary>
    public static class RpcArgs {
        public static readonly object[] Empty = Array.Empty<object> ();

        public static void Write (SyncVerseStream stream, object[] args) {
            int count = args?.Length ?? 0;
            if (count > byte.MaxValue) throw new ArgumentException ("Too many RPC arguments (max 255)");
            stream.Write ((byte) count);
            for (int i = 0; i < count; i++) WriteOne (stream, args[i]);
        }

        static void WriteOne (SyncVerseStream s, object value) {
            switch (value) {
                case null: s.Write ((byte) RpcArgType.Null); return;
                case byte v: s.Write ((byte) RpcArgType.Byte); s.Write (v); return;
                case bool v: s.Write ((byte) RpcArgType.Bool); s.Write (v); return;
                case short v: s.Write ((byte) RpcArgType.Short); s.Write (v); return;
                case ushort v: s.Write ((byte) RpcArgType.UShort); s.Write (v); return;
                case int v: s.Write ((byte) RpcArgType.Int); s.Write (v); return;
                case long v: s.Write ((byte) RpcArgType.Long); s.Write (v); return;
                case float v: s.Write ((byte) RpcArgType.Float); s.Write (v); return;
                case double v: s.Write ((byte) RpcArgType.Double); s.Write (v); return;
                case string v: s.Write ((byte) RpcArgType.String); s.Write (v); return;
                case Vector2 v: s.Write ((byte) RpcArgType.Vector2); s.Write (v); return;
                case Vector3 v: s.Write ((byte) RpcArgType.Vector3); s.Write (v); return;
                case Quaternion v: s.Write ((byte) RpcArgType.Quaternion); s.Write (v); return;
                case Color v: s.Write ((byte) RpcArgType.Color); s.Write (v); return;
                case byte[] v: s.Write ((byte) RpcArgType.ByteArray); s.Write (v); return;
                case int[] v: s.Write ((byte) RpcArgType.IntArray); s.Write (v); return;
                case float[] v: s.Write ((byte) RpcArgType.FloatArray); s.Write (v); return;
                case string[] v: s.Write ((byte) RpcArgType.StringArray); s.Write (v); return;
                case Enum v: s.Write ((byte) RpcArgType.Int); s.Write (Convert.ToInt32 (v)); return;
            }
            throw new ArgumentException ($"RPC argument type {value.GetType ().Name} is not supported. Use primitives, string, Vector2/3, Quaternion, Color, or byte[]/int[]/float[]/string[].");
        }

        public static object[] Read (SyncVerseStream stream) {
            int count = stream.ReadByte ();
            if (count == 0) return Empty;
            var args = new object[count];
            for (int i = 0; i < count; i++) args[i] = ReadOne (stream);
            return args;
        }

        static object ReadOne (SyncVerseStream s) {
            var tag = (RpcArgType) s.ReadByte ();
            switch (tag) {
                case RpcArgType.Null: return null;
                case RpcArgType.Byte: return s.ReadByte ();
                case RpcArgType.Bool: return s.ReadBool ();
                case RpcArgType.Short: return s.ReadInt16 ();
                case RpcArgType.UShort: return s.ReadUInt16 ();
                case RpcArgType.Int: return s.ReadInt32 ();
                case RpcArgType.Long: return s.ReadInt64 ();
                case RpcArgType.Float: return s.ReadSingle ();
                case RpcArgType.Double: return s.ReadDouble ();
                case RpcArgType.String: return s.ReadString ();
                case RpcArgType.Vector2: return s.ReadVector2 ();
                case RpcArgType.Vector3: return s.ReadVector3 ();
                case RpcArgType.Quaternion: return s.ReadQuaternion ();
                case RpcArgType.Color: return s.ReadColor ();
                case RpcArgType.ByteArray: return s.ReadBytes ();
                case RpcArgType.IntArray: return s.ReadInt32Array ();
                case RpcArgType.FloatArray: return s.ReadSingleArray ();
                case RpcArgType.StringArray: return s.ReadStringArray ();
            }
            throw new InvalidOperationException ($"Unknown RPC argument tag {(byte) tag}");
        }
    }
}
