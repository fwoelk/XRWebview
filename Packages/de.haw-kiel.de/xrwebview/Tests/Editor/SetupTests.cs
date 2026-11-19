using Newtonsoft.Json;
using NUnit.Framework;

namespace XRWebview.Tests
{
    public class SetupTests
    {
        [Test]
        public void NewtonsoftJson_IsAvailable()
        {
            Assert.AreEqual("{\"id\":1}", JsonConvert.SerializeObject(new { id = 1 }));
        }
    }
}
