using System;
using System.Buffers.Binary;
using System.Text;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Little-endian binary reader/writer used for every rooms-channel payload and for
    /// <see cref="ISyncVerseObservable.OnSerializeView"/>. One instance is either writing or reading;
    /// the <c>Serialize(ref T)</c> helpers do the right thing for both so observables can be written once.
    /// Strings and arrays are prefixed with a u16 length.
    /// </summary>
    public sealed class SyncVerseStream {
        byte[] buffer;
        int position;
        int end;
        bool isWriting;

        public bool IsWriting => isWriting;
        public bool IsReading => !isWriting;
        /// <summary>Bytes written so far (writing) or bytes consumed (reading).</summary>
        public int Position => isWriting ? position : position - readStart;
        /// <summary>Bytes still readable. 0 when writing.</summary>
        public int Remaining => isWriting ? 0 : end - position;
        int readStart;

        /// <summary>Creates a writing stream.</summary>
        public SyncVerseStream (int capacity = 256) {
            buffer = new byte[Math.Max (16, capacity)];
            isWriting = true;
        }

        /// <summary>Creates a reading stream over the given bytes (no copy).</summary>
        public SyncVerseStream (ArraySegment<byte> data) {
            SetReadBuffer (data);
        }

        /// <summary>Switches to reading over the given bytes (no copy).</summary>
        public void SetReadBuffer (ArraySegment<byte> data) {
            buffer = data.Array ?? Array.Empty<byte> ();
            position = data.Offset;
            readStart = data.Offset;
            end = data.Offset + data.Count;
            isWriting = false;
        }

        /// <summary>Switches to writing and clears.</summary>
        public void Reset () {
            if (!isWriting) {
                // The read buffer may belong to someone else; start a fresh one.
                buffer = new byte[256];
            }
            position = 0;
            readStart = 0;
            end = 0;
            isWriting = true;
        }

        /// <summary>The written bytes (writing) or the unread remainder (reading). No copy.</summary>
        public ArraySegment<byte> ToArraySegment () {
            return isWriting ? new ArraySegment<byte> (buffer, 0, position) : new ArraySegment<byte> (buffer, position, end - position);
        }

        public byte[] ToArray () {
            var seg = ToArraySegment ();
            var copy = new byte[seg.Count];
            Buffer.BlockCopy (seg.Array, seg.Offset, copy, 0, seg.Count);
            return copy;
        }

        // ---- capacity / bounds ------------------------------------------------

        void Ensure (int count) {
            if (!isWriting) throw new InvalidOperationException ("SyncVerseStream is reading");
            int needed = position + count;
            if (needed <= buffer.Length) return;
            int size = buffer.Length * 2;
            while (size < needed) size *= 2;
            Array.Resize (ref buffer, size);
        }

        void Need (int count) {
            if (isWriting) throw new InvalidOperationException ("SyncVerseStream is writing");
            if (position + count > end) throw new IndexOutOfRangeException ($"SyncVerseStream: need {count} bytes, {end - position} left");
        }

        // ---- write ---------------------------------------------------------------

        public void Write (byte value) { Ensure (1); buffer[position++] = value; }
        public void Write (sbyte value) { Write ((byte) value); }
        public void Write (bool value) { Write ((byte) (value ? 1 : 0)); }
        public void Write (short value) { Ensure (2); BinaryPrimitives.WriteInt16LittleEndian (buffer.AsSpan (position), value); position += 2; }
        public void Write (ushort value) { Ensure (2); BinaryPrimitives.WriteUInt16LittleEndian (buffer.AsSpan (position), value); position += 2; }
        public void Write (int value) { Ensure (4); BinaryPrimitives.WriteInt32LittleEndian (buffer.AsSpan (position), value); position += 4; }
        public void Write (uint value) { Ensure (4); BinaryPrimitives.WriteUInt32LittleEndian (buffer.AsSpan (position), value); position += 4; }
        public void Write (long value) { Ensure (8); BinaryPrimitives.WriteInt64LittleEndian (buffer.AsSpan (position), value); position += 8; }
        public void Write (float value) { Write (BitConverter.SingleToInt32Bits (value)); }
        public void Write (double value) { Write (BitConverter.DoubleToInt64Bits (value)); }

        public void Write (string value) {
            if (value == null) value = string.Empty;
            int byteCount = Encoding.UTF8.GetByteCount (value);
            if (byteCount > ushort.MaxValue) throw new ArgumentException ("string too long for the wire (max 65535 UTF-8 bytes)");
            Write ((ushort) byteCount);
            Ensure (byteCount);
            Encoding.UTF8.GetBytes (value, 0, value.Length, buffer, position);
            position += byteCount;
        }

        public void Write (Vector2 v) { Write (v.x); Write (v.y); }
        public void Write (Vector3 v) { Write (v.x); Write (v.y); Write (v.z); }
        public void Write (Quaternion q) { Write (q.x); Write (q.y); Write (q.z); Write (q.w); }
        public void Write (Color c) { Write (c.r); Write (c.g); Write (c.b); Write (c.a); }

        /// <summary>u16 length + bytes.</summary>
        public void Write (byte[] value) { WriteBytes (value == null ? default : new ArraySegment<byte> (value)); }
        public void WriteBytes (ArraySegment<byte> value) {
            int count = value.Array == null ? 0 : value.Count;
            if (count > ushort.MaxValue) throw new ArgumentException ("byte[] too long for the wire (max 65535)");
            Write ((ushort) count);
            if (count == 0) return;
            Ensure (count);
            Buffer.BlockCopy (value.Array, value.Offset, buffer, position, count);
            position += count;
        }

        /// <summary>Raw bytes, no length prefix.</summary>
        public void WriteRaw (ArraySegment<byte> value) {
            int count = value.Array == null ? 0 : value.Count;
            if (count == 0) return;
            Ensure (count);
            Buffer.BlockCopy (value.Array, value.Offset, buffer, position, count);
            position += count;
        }
        public void WriteRaw (ReadOnlySpan<byte> value) {
            Ensure (value.Length);
            value.CopyTo (buffer.AsSpan (position));
            position += value.Length;
        }

        public void Write (int[] value) { int n = value?.Length ?? 0; Write ((ushort) n); for (int i = 0; i < n; i++) Write (value[i]); }
        public void Write (float[] value) { int n = value?.Length ?? 0; Write ((ushort) n); for (int i = 0; i < n; i++) Write (value[i]); }
        public void Write (string[] value) { int n = value?.Length ?? 0; Write ((ushort) n); for (int i = 0; i < n; i++) Write (value[i]); }

        // ---- read ----------------------------------------------------------------

        public byte ReadByte () { Need (1); return buffer[position++]; }
        public sbyte ReadSByte () { return (sbyte) ReadByte (); }
        public bool ReadBool () { return ReadByte () != 0; }
        public short ReadInt16 () { Need (2); var v = BinaryPrimitives.ReadInt16LittleEndian (buffer.AsSpan (position)); position += 2; return v; }
        public ushort ReadUInt16 () { Need (2); var v = BinaryPrimitives.ReadUInt16LittleEndian (buffer.AsSpan (position)); position += 2; return v; }
        public int ReadInt32 () { Need (4); var v = BinaryPrimitives.ReadInt32LittleEndian (buffer.AsSpan (position)); position += 4; return v; }
        public uint ReadUInt32 () { Need (4); var v = BinaryPrimitives.ReadUInt32LittleEndian (buffer.AsSpan (position)); position += 4; return v; }
        public long ReadInt64 () { Need (8); var v = BinaryPrimitives.ReadInt64LittleEndian (buffer.AsSpan (position)); position += 8; return v; }
        public float ReadSingle () { return BitConverter.Int32BitsToSingle (ReadInt32 ()); }
        public double ReadDouble () { return BitConverter.Int64BitsToDouble (ReadInt64 ()); }

        public string ReadString () {
            int byteCount = ReadUInt16 ();
            Need (byteCount);
            var s = Encoding.UTF8.GetString (buffer, position, byteCount);
            position += byteCount;
            return s;
        }

        public Vector2 ReadVector2 () { return new Vector2 (ReadSingle (), ReadSingle ()); }
        public Vector3 ReadVector3 () { return new Vector3 (ReadSingle (), ReadSingle (), ReadSingle ()); }
        public Quaternion ReadQuaternion () { return new Quaternion (ReadSingle (), ReadSingle (), ReadSingle (), ReadSingle ()); }
        public Color ReadColor () { return new Color (ReadSingle (), ReadSingle (), ReadSingle (), ReadSingle ()); }

        /// <summary>u16 length + bytes (copy).</summary>
        public byte[] ReadBytes () {
            int count = ReadUInt16 ();
            Need (count);
            var copy = new byte[count];
            Buffer.BlockCopy (buffer, position, copy, 0, count);
            position += count;
            return copy;
        }

        /// <summary>u16 length + bytes as a view into the underlying buffer (no copy).</summary>
        public ArraySegment<byte> ReadBytesSegment () {
            int count = ReadUInt16 ();
            return ReadRaw (count);
        }

        /// <summary>Exactly <paramref name="count"/> raw bytes as a view (no copy).</summary>
        public ArraySegment<byte> ReadRaw (int count) {
            Need (count);
            var seg = new ArraySegment<byte> (buffer, position, count);
            position += count;
            return seg;
        }

        /// <summary>Everything left as a view (no copy).</summary>
        public ArraySegment<byte> ReadRest () {
            return ReadRaw (end - position);
        }

        public int[] ReadInt32Array () { int n = ReadUInt16 (); var a = new int[n]; for (int i = 0; i < n; i++) a[i] = ReadInt32 (); return a; }
        public float[] ReadSingleArray () { int n = ReadUInt16 (); var a = new float[n]; for (int i = 0; i < n; i++) a[i] = ReadSingle (); return a; }
        public string[] ReadStringArray () { int n = ReadUInt16 (); var a = new string[n]; for (int i = 0; i < n; i++) a[i] = ReadString (); return a; }

        // ---- bidirectional helpers (PUN-style) -----------------------------------

        public void Serialize (ref byte v) { if (isWriting) Write (v); else v = ReadByte (); }
        public void Serialize (ref bool v) { if (isWriting) Write (v); else v = ReadBool (); }
        public void Serialize (ref short v) { if (isWriting) Write (v); else v = ReadInt16 (); }
        public void Serialize (ref ushort v) { if (isWriting) Write (v); else v = ReadUInt16 (); }
        public void Serialize (ref int v) { if (isWriting) Write (v); else v = ReadInt32 (); }
        public void Serialize (ref uint v) { if (isWriting) Write (v); else v = ReadUInt32 (); }
        public void Serialize (ref long v) { if (isWriting) Write (v); else v = ReadInt64 (); }
        public void Serialize (ref float v) { if (isWriting) Write (v); else v = ReadSingle (); }
        public void Serialize (ref double v) { if (isWriting) Write (v); else v = ReadDouble (); }
        public void Serialize (ref string v) { if (isWriting) Write (v); else v = ReadString (); }
        public void Serialize (ref Vector2 v) { if (isWriting) Write (v); else v = ReadVector2 (); }
        public void Serialize (ref Vector3 v) { if (isWriting) Write (v); else v = ReadVector3 (); }
        public void Serialize (ref Quaternion v) { if (isWriting) Write (v); else v = ReadQuaternion (); }
        public void Serialize (ref Color v) { if (isWriting) Write (v); else v = ReadColor (); }
    }
}
