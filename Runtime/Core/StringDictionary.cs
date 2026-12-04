using System.Collections.Generic;
using System.Text;

namespace SyncVerse {
    /// <summary>
    /// string → string properties, the only property type on the wire (u16 count, then u16-len key / u16-len value pairs).
    /// Deltas use an empty-string value to mean "delete".
    /// </summary>
    public sealed class StringDictionary : Dictionary<string, string> {
        public StringDictionary () { }
        public StringDictionary (int capacity) : base (capacity) { }
        public StringDictionary (IDictionary<string, string> source) : base (source ?? new Dictionary<string, string> ()) { }

        public static void Write (SyncVerseStream stream, IReadOnlyDictionary<string, string> dictionary) {
            int count = dictionary?.Count ?? 0;
            stream.Write ((ushort) count);
            if (count == 0) return;
            foreach (var pair in dictionary) {
                stream.Write (pair.Key);
                stream.Write (pair.Value ?? string.Empty);
            }
        }

        public static StringDictionary Read (SyncVerseStream stream) {
            int count = stream.ReadUInt16 ();
            var dictionary = new StringDictionary (count);
            for (int i = 0; i < count; i++) {
                string key = stream.ReadString ();
                dictionary[key] = stream.ReadString ();
            }
            return dictionary;
        }

        /// <summary>Applies a delta in place: empty-string values delete the key. Returns this.</summary>
        public StringDictionary Merge (IReadOnlyDictionary<string, string> delta) {
            if (delta == null) return this;
            foreach (var pair in delta) {
                if (string.IsNullOrEmpty (pair.Value)) Remove (pair.Key);
                else this[pair.Key] = pair.Value;
            }
            return this;
        }

        public StringDictionary Clone () {
            return new StringDictionary (this);
        }

        public override string ToString () {
            var sb = new StringBuilder ("{");
            bool first = true;
            foreach (var pair in this) {
                if (!first) sb.Append (", ");
                first = false;
                sb.Append (pair.Key).Append ('=').Append (pair.Value);
            }
            return sb.Append ('}').ToString ();
        }
    }
}
