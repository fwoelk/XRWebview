using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class PanelEndpointTests
    {
        const string Serialized = "http://127.0.0.1:9222";

        [Test]
        public void Resolve_NoEditorProvider_UsesSerializedEndpoint()
        {
            Assert.AreEqual(Serialized, PanelEndpoint.Resolve(Serialized, null, true));
        }

        [Test]
        public void Resolve_EditorProviderAndUseEditorChrome_UsesEditorChrome()
        {
            Assert.AreEqual("http://127.0.0.1:5555", PanelEndpoint.Resolve(Serialized, () => "http://127.0.0.1:5555", true));
        }

        [Test]
        public void Resolve_EditorChromeDisabled_UsesSerializedEndpointAndDoesNotLaunch()
        {
            bool launched = false;
            var ep = PanelEndpoint.Resolve(Serialized, () => { launched = true; return "x"; }, false);
            Assert.AreEqual(Serialized, ep);
            Assert.IsFalse(launched);
        }

        [Test]
        public void Resolve_NothingConfigured_IsNull()
        {
            Assert.IsNull(PanelEndpoint.Resolve("", null, true));
        }

        [Test]
        public void Resolve_EmptySerializedWithProvider_FallsBackToEditorChrome()
        {
            Assert.AreEqual("e", PanelEndpoint.Resolve("", () => "e", false));
        }
    }
}
