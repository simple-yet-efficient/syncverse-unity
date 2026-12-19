using NUnit.Framework;
using SyncVerse.Avatars;

namespace SyncVerse.Tests {
    /// <summary>Avatar player prop (shared with the web island), Avaturn export parsing, creator URL.</summary>
    public class AvatarTests {
        const string Glb = "https://assets.avaturn.me/exports/abc123/model.glb";

        [Test]
        public void AcceptsOnlyHttpsUrlsOfASaneLength () {
            Assert.IsTrue (AvatarProfile.IsValidUrl (Glb));
            Assert.IsFalse (AvatarProfile.IsValidUrl ("http://assets.avaturn.me/x.glb"));
            Assert.IsFalse (AvatarProfile.IsValidUrl ("javascript:alert(1)"));
            Assert.IsFalse (AvatarProfile.IsValidUrl ("https://a b/x.glb"));
            Assert.IsFalse (AvatarProfile.IsValidUrl ("https://h/" + new string ('x', AvatarProfile.UrlMax)));
            Assert.IsFalse (AvatarProfile.IsValidUrl (""));
            Assert.IsFalse (AvatarProfile.IsValidUrl (null));
            Assert.AreEqual (Glb, AvatarProfile.Sanitize (Glb));
            Assert.IsNull (AvatarProfile.Sanitize ("ftp://h/x.glb"));
        }

        [Test]
        public void ReadsTheUrlFromProps () {
            Assert.AreEqual (Glb, AvatarProfile.UrlOf (new StringDictionary { ["name"] = "Ada", [AvatarProfile.UrlProp] = Glb }));
            Assert.IsNull (AvatarProfile.UrlOf (new StringDictionary { ["name"] = "Ada" }));
            Assert.IsNull (AvatarProfile.UrlOf (new StringDictionary { [AvatarProfile.UrlProp] = "http://x" }));
            Assert.IsNull (AvatarProfile.UrlOf ((StringDictionary) null));
            Assert.IsNull (AvatarProfile.UrlOf ((Player) null));
        }

        [Test]
        public void BuildsJoinPropsAndDeltas () {
            var join = AvatarProfile.JoinProps (Glb, new StringDictionary { ["team"] = "red" });
            Assert.AreEqual ("red", join["team"]);
            Assert.AreEqual (Glb, join[AvatarProfile.UrlProp]);
            var none = AvatarProfile.JoinProps (null, new StringDictionary { ["team"] = "red", [AvatarProfile.UrlProp] = "stale" });
            Assert.IsFalse (none.ContainsKey (AvatarProfile.UrlProp));
            Assert.AreEqual (1, none.Count);
            Assert.AreEqual (0, AvatarProfile.JoinProps ("not a url").Count);

            Assert.AreEqual (Glb, AvatarProfile.Delta (Glb)[AvatarProfile.UrlProp]);
            // An empty string deletes the prop (CONTRACT.md §2.10).
            Assert.AreEqual (string.Empty, AvatarProfile.Delta (null)[AvatarProfile.UrlProp]);
            Assert.AreEqual (string.Empty, AvatarProfile.Delta ("http://insecure/x.glb")[AvatarProfile.UrlProp]);
        }

        [Test]
        public void ParsesAvaturnExports () {
            var e = AvaturnExport.Parse ("{\"url\":\"" + Glb + "\",\"urlType\":\"httpURL\",\"avatarId\":\"a1\",\"bodyId\":\"b\",\"gender\":\"male\",\"sessionId\":\"s\",\"avatarSupportsFaceAnimations\":true}");
            Assert.IsNotNull (e);
            Assert.IsTrue (e.IsHttpUrl);
            Assert.AreEqual (Glb, e.url);
            Assert.AreEqual ("a1", e.avatarId);
            Assert.IsTrue (e.avatarSupportsFaceAnimations);

            var inline = AvaturnExport.Parse ("{\"url\":\"data:model/gltf-binary;base64,Z2xURg==\",\"urlType\":\"dataURL\"}");
            Assert.IsNotNull (inline);
            Assert.IsFalse (inline.IsHttpUrl);

            Assert.IsNull (AvaturnExport.Parse (null));
            Assert.IsNull (AvaturnExport.Parse (""));
            Assert.IsNull (AvaturnExport.Parse ("{nope"));
            Assert.IsNull (AvaturnExport.Parse ("{}"));
            Assert.IsNull (AvaturnExport.Parse ("[1,2]"));
            Assert.IsFalse (AvaturnExport.Parse ("{\"url\":\"http://x/y.glb\",\"urlType\":\"httpURL\"}").IsHttpUrl);
        }

        [Test]
        public void BuildsTheCreatorUrl () {
            Assert.AreEqual ("https://demo.avaturn.dev", AvaturnCreator.CreatorUrl ("demo"));
            Assert.AreEqual ("https://my-game2.avaturn.dev", AvaturnCreator.CreatorUrl ("my-game2"));
            Assert.AreEqual ("https://demo.avaturn.dev", AvaturnCreator.CreatorUrl ("Evil.example.com"));
            Assert.AreEqual ("https://demo.avaturn.dev", AvaturnCreator.CreatorUrl (""));
            Assert.AreEqual ("https://demo.avaturn.dev", AvaturnCreator.CreatorUrl (null));
        }
    }
}
