using NUnit.Framework;

namespace XRChromeWebview.Tests
{
    public class AddressInputTests
    {
        [TestCase("https://example.com/a?b=1", "https://example.com/a?b=1")]
        [TestCase("http://example.com", "http://example.com")]
        [TestCase("  https://example.com  ", "https://example.com")]
        [TestCase("example.com", "https://example.com")]
        [TestCase("www.wikipedia.org/wiki/Unity", "https://www.wikipedia.org/wiki/Unity")]
        [TestCase("localhost:3000", "http://localhost:3000")]
        [TestCase("localhost", "http://localhost")]
        [TestCase("192.168.0.5:8080/x", "http://192.168.0.5:8080/x")]
        [TestCase("about:blank", "about:blank")]
        public void Resolve_Address_BecomesUrl(string typed, string expected)
        {
            Assert.AreEqual(expected, AddressInput.Resolve(typed));
        }

        [TestCase("unity xr", "https://duckduckgo.com/?q=unity%20xr")]
        [TestCase("cats", "https://duckduckgo.com/?q=cats")]
        [TestCase("what is example.com?", "https://duckduckgo.com/?q=what%20is%20example.com%3F")]
        [TestCase("a&b=c", "https://duckduckgo.com/?q=a%26b%3Dc")]
        public void Resolve_PlainText_BecomesSearch(string typed, string expected)
        {
            Assert.AreEqual(expected, AddressInput.Resolve(typed));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase(null)]
        public void Resolve_Empty_ReturnsNull(string typed)
        {
            Assert.IsNull(AddressInput.Resolve(typed));
        }
    }
}
