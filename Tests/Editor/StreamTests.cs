using System;
using NUnit.Framework;
using UnityEngine;

namespace SyncVerse.Tests {
    public class StreamTests {
        enum Team { Red = 1, Blue = 2 }

        [Test]
        public void GrowsPastInitialCapacityForEveryWrite () {
            var s = new SyncVerseStream (4);
            for (int i = 0; i < 100; i++) {
                s.Write (i);
                s.Write ((float) i);
                s.Write (new Vector3 (i, i, i));
                s.Write ("s" + i);
            }
            var r = new SyncVerseStream (s.ToArraySegment ());
            for (int i = 0; i < 100; i++) {
                Assert.AreEqual (i, r.ReadInt32 ());
                Assert.AreEqual ((float) i, r.ReadSingle ());
                Assert.AreEqual (new Vector3 (i, i, i), r.ReadVector3 ());
                Assert.AreEqual ("s" + i, r.ReadString ());
            }
            Assert.AreEqual (0, r.Remaining);
        }

        [Test]
        public void RoundTripsEveryPrimitive () {
            var s = new SyncVerseStream ();
            s.Write ((byte) 250); s.Write (true); s.Write ((short) -3); s.Write ((ushort) 65000); s.Write (-123456); s.Write (4000000000u);
            s.Write (-9000000000L); s.Write (1.5f); s.Write (Math.PI); s.Write ("héllo"); s.Write (new Vector2 (1, 2));
            s.Write (new Quaternion (0, 0.5f, 0, 1)); s.Write (Color.cyan); s.Write (new byte[] { 1, 2, 3 }); s.Write (new int[] { 7, 8 });
            s.Write (new float[] { 0.25f }); s.Write (new[] { "a", "" });
            var r = new SyncVerseStream (s.ToArraySegment ());
            Assert.AreEqual (250, r.ReadByte ()); Assert.IsTrue (r.ReadBool ()); Assert.AreEqual (-3, r.ReadInt16 ()); Assert.AreEqual (65000, r.ReadUInt16 ());
            Assert.AreEqual (-123456, r.ReadInt32 ()); Assert.AreEqual (4000000000u, r.ReadUInt32 ()); Assert.AreEqual (-9000000000L, r.ReadInt64 ());
            Assert.AreEqual (1.5f, r.ReadSingle ()); Assert.AreEqual (Math.PI, r.ReadDouble ()); Assert.AreEqual ("héllo", r.ReadString ());
            Assert.AreEqual (new Vector2 (1, 2), r.ReadVector2 ()); Assert.AreEqual (new Quaternion (0, 0.5f, 0, 1), r.ReadQuaternion ());
            Assert.AreEqual (Color.cyan, r.ReadColor ()); CollectionAssert.AreEqual (new byte[] { 1, 2, 3 }, r.ReadBytes ());
            CollectionAssert.AreEqual (new[] { 7, 8 }, r.ReadInt32Array ()); CollectionAssert.AreEqual (new[] { 0.25f }, r.ReadSingleArray ());
            CollectionAssert.AreEqual (new[] { "a", "" }, r.ReadStringArray ());
            Assert.AreEqual (0, r.Remaining);
        }

        [Test]
        public void ReadingPastTheEndThrows () {
            var r = new SyncVerseStream (new ArraySegment<byte> (new byte[] { 1 }));
            Assert.Throws<IndexOutOfRangeException> (() => r.ReadUInt16 ());
            var s = new SyncVerseStream (new ArraySegment<byte> (new byte[] { 5, 0, 1 }));
            Assert.Throws<IndexOutOfRangeException> (() => s.ReadString ());
        }

        [Test]
        public void SerializeRefWorksBothWays () {
            var s = new SyncVerseStream ();
            float f = 2.5f; Vector3 v = Vector3.one; string str = "x"; bool b = true;
            s.Serialize (ref f); s.Serialize (ref v); s.Serialize (ref str); s.Serialize (ref b);
            var r = new SyncVerseStream (s.ToArraySegment ());
            float f2 = 0; Vector3 v2 = default; string str2 = null; bool b2 = false;
            r.Serialize (ref f2); r.Serialize (ref v2); r.Serialize (ref str2); r.Serialize (ref b2);
            Assert.AreEqual (f, f2); Assert.AreEqual (v, v2); Assert.AreEqual (str, str2); Assert.AreEqual (b, b2);
        }

        [Test]
        public void StringDictionaryRoundTripsAndMerges () {
            var d = new StringDictionary { ["a"] = "1", ["ключ"] = "значение" };
            var s = new SyncVerseStream ();
            StringDictionary.Write (s, d);
            var back = StringDictionary.Read (new SyncVerseStream (s.ToArraySegment ()));
            CollectionAssert.AreEquivalent (d, back);
            back.Merge (new StringDictionary { ["a"] = "", ["b"] = "2" });
            CollectionAssert.AreEquivalent (new StringDictionary { ["ключ"] = "значение", ["b"] = "2" }, back);
            var empty = new SyncVerseStream ();
            StringDictionary.Write (empty, new StringDictionary ());
            CollectionAssert.AreEqual (new byte[] { 0, 0 }, empty.ToArray ());
        }

        [Test]
        public void RpcArgsRoundTripAndTagEnumsAsInt () {
            object[] args = { null, (byte) 1, true, (short) -2, 3, 4L, 5.5f, 6.5, "seven", new Vector2 (8, 9), new Vector3 (1, 2, 3), Quaternion.identity, Color.red, new byte[] { 1 }, new[] { 2, 3 }, new[] { 4f }, new[] { "five" }, (ushort) 6, Team.Blue };
            var s = new SyncVerseStream ();
            RpcArgs.Write (s, args);
            var back = RpcArgs.Read (new SyncVerseStream (s.ToArraySegment ()));
            Assert.AreEqual (args.Length, back.Length);
            for (int i = 0; i < args.Length - 1; i++) {
                if (args[i] is Array a) CollectionAssert.AreEqual (a, (Array) back[i], $"arg {i}");
                else Assert.AreEqual (args[i], back[i], $"arg {i}");
            }
            Assert.AreEqual (2, back[args.Length - 1]); // enum → int on the wire
            Assert.Throws<ArgumentException> (() => RpcArgs.Write (new SyncVerseStream (), new object[] { new object () }));
        }

        [Test]
        public void ViewIdsPackCreatorAndIndex () {
            uint id = ViewIds.Make (7, 3);
            Assert.AreEqual (0x00070003u, id);
            Assert.AreEqual (7, ViewIds.Creator (id));
            Assert.AreEqual (3, ViewIds.Index (id));
            Assert.IsFalse (ViewIds.IsScene (id));
            Assert.IsTrue (ViewIds.IsScene (ViewIds.Make (0, 12)));
        }
    }
}
