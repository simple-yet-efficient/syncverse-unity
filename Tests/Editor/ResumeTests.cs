using NUnit.Framework;

namespace SyncVerse.Tests {
    public class ResumeTests {
        [Test]
        public void TheSnapshotClosesItselfWhenTheResumedEventNeverComes () {
            const float at = 100f;
            Assert.IsFalse (SyncVerseRoom.ResumeFinishOverdue (true, at, at), "just answered");
            Assert.IsFalse (SyncVerseRoom.ResumeFinishOverdue (true, at, at + 1.9f), "Resumed may still be on its way");
            Assert.IsTrue (SyncVerseRoom.ResumeFinishOverdue (true, at, at + SyncVerseRoom.ResumeFinishFallbackSeconds), "bounded");
            Assert.IsTrue (SyncVerseRoom.ResumeFinishOverdue (true, at, at + 30f));
        }

        [Test]
        public void NoFallbackWithoutASnapshot () {
            // Before the ResumeResponse (still connecting) or after the Resumed event closed it.
            Assert.IsFalse (SyncVerseRoom.ResumeFinishOverdue (false, 100f, 200f));
        }
    }
}
