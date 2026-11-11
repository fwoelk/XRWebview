using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class KeyboardTypingTests
    {
        [Test]
        public void TypedCharacter_IsInserted()
        {
            var edit = KeyboardTyping.Diff("ab", "abc");
            Assert.AreEqual(0, edit.Backspaces);
            Assert.AreEqual("c", edit.Insert);
        }

        [Test]
        public void FirstCharacter_IsInserted()
        {
            var edit = KeyboardTyping.Diff("", "a");
            Assert.AreEqual(0, edit.Backspaces);
            Assert.AreEqual("a", edit.Insert);
        }

        [Test]
        public void Backspace_DeletesOneCharacter()
        {
            var edit = KeyboardTyping.Diff("abc", "ab");
            Assert.AreEqual(1, edit.Backspaces);
            Assert.AreEqual("", edit.Insert);
        }

        [Test]
        public void Replacement_DeletesTheChangedTailThenInserts()
        {
            var edit = KeyboardTyping.Diff("abc", "axy");
            Assert.AreEqual(2, edit.Backspaces);
            Assert.AreEqual("xy", edit.Insert);
        }

        [Test]
        public void ClearedKeyboard_DeletesEverything()
        {
            var edit = KeyboardTyping.Diff("abc", "");
            Assert.AreEqual(3, edit.Backspaces);
            Assert.AreEqual("", edit.Insert);
        }

        [Test]
        public void ControlCharacters_AreNotInserted()
            => Assert.AreEqual("a", KeyboardTyping.Diff("", "a\n").Insert);
    }
}
