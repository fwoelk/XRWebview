using NUnit.Framework;

namespace OpenWebViewKit.Tests
{
    public class HoverPayloadTests
    {
        [TestCase("Link\u0001https://example.com/a", WebHoverKind.Link, "https://example.com/a")]
        [TestCase("Control\u0001", WebHoverKind.Control, "")]
        [TestCase("Editable\u0001", WebHoverKind.EditableField, "")]
        [TestCase("Frame\u0001", WebHoverKind.Frame, "")]
        [TestCase("None\u0001", WebHoverKind.None, "")]
        [TestCase("Foo\u0001https://example.com/a", WebHoverKind.None, "https://example.com/a")]
        [TestCase("link\u0001https://example.com/a", WebHoverKind.None, "https://example.com/a")]
        [TestCase("Link", WebHoverKind.None, "")]
        [TestCase("", WebHoverKind.None, "")]
        [TestCase(null, WebHoverKind.None, "")]
        public void Parse_MapsKindAndUrl(string payload, WebHoverKind expectedKind, string expectedUrl)
        {
            WebHoverKind kind = HoverPayload.Parse(payload, out string url);

            Assert.AreEqual(expectedKind, kind);
            Assert.AreEqual(expectedUrl, url);
        }

        [Test]
        public void Parse_KeepsSeparatorsInsideTheUrl()
        {
            WebHoverKind kind = HoverPayload.Parse("Link\u0001https://example.com/a\u0001b", out string url);

            Assert.AreEqual(WebHoverKind.Link, kind);
            Assert.AreEqual("https://example.com/a\u0001b", url);
        }

        [Test]
        public void Parse_KeepsUrlVerbatim()
        {
            const string href = "https://b\u00fccher.example/stra\u00dfe?q=a b,c&x=1";

            WebHoverKind kind = HoverPayload.Parse("Link\u0001" + href, out string url);

            Assert.AreEqual(WebHoverKind.Link, kind);
            Assert.AreEqual(href, url);
        }
    }

    public class HoverStateTests
    {
        [Test]
        public void NewState_IsNoneWithNoUrl()
        {
            var state = new HoverState();

            Assert.AreEqual(WebHoverKind.None, state.Kind);
            Assert.AreEqual("", state.Url);
        }

        [Test]
        public void Update_FirstReportEmits()
        {
            var state = new HoverState();

            Assert.IsTrue(state.Update(WebHoverKind.Link, "https://example.com/a"));
            Assert.AreEqual(WebHoverKind.Link, state.Kind);
            Assert.AreEqual("https://example.com/a", state.Url);
        }

        [Test]
        public void Update_IdenticalPairIsSuppressed()
        {
            var state = new HoverState();
            state.Update(WebHoverKind.Link, "https://example.com/a");

            Assert.IsFalse(state.Update(WebHoverKind.Link, "https://example.com/a"));
        }

        [Test]
        public void Update_NewUrlOnALinkEmits()
        {
            var state = new HoverState();
            state.Update(WebHoverKind.Link, "https://example.com/a");

            Assert.IsTrue(state.Update(WebHoverKind.Link, "https://example.com/b"));
            Assert.AreEqual("https://example.com/b", state.Url);
        }

        [Test]
        public void Update_KindChangeOnSameUrlEmitsAndDropsTheUrl()
        {
            var state = new HoverState();
            state.Update(WebHoverKind.Link, "https://example.com/a");

            Assert.IsTrue(state.Update(WebHoverKind.Control, "https://example.com/a"));
            Assert.AreEqual(WebHoverKind.Control, state.Kind);
            Assert.AreEqual("", state.Url);
        }

        [Test]
        public void Update_LeavingThePanelEmitsNone()
        {
            var state = new HoverState();
            state.Update(WebHoverKind.Link, "https://example.com/a");

            Assert.IsTrue(state.Update(WebHoverKind.None, ""));
            Assert.AreEqual(WebHoverKind.None, state.Kind);
            Assert.AreEqual("", state.Url);
        }

        [Test]
        public void Update_RepeatedNoneIsSuppressed()
        {
            var state = new HoverState();

            Assert.IsFalse(state.Update(WebHoverKind.None, ""));
        }

        [Test]
        public void Update_NonLinkUrlIsNeverStored()
        {
            var state = new HoverState();

            Assert.IsTrue(state.Update(WebHoverKind.Frame, "https://example.com/embed"));
            Assert.AreEqual("", state.Url);
        }

        [Test]
        public void Update_NonLinkUrlChangesAreSuppressed()
        {
            var state = new HoverState();
            state.Update(WebHoverKind.Control, "https://example.com/one");

            Assert.IsFalse(state.Update(WebHoverKind.Control, "https://example.com/two"));
        }

        [Test]
        public void Update_NullUrlIsStoredAsEmpty()
        {
            var state = new HoverState();

            Assert.IsTrue(state.Update(WebHoverKind.Link, null));
            Assert.AreEqual("", state.Url);
            Assert.IsFalse(state.Update(WebHoverKind.Link, ""));
        }
    }
}
