using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json.Linq;

namespace XRChromeWebview.Tests
{
    public class CdpBackendHoverTests
    {
        FakeCdpServer server;
        CdpBackend backend;
        readonly List<HoverTarget> hovers = new List<HoverTarget>();
        readonly List<bool> focuses = new List<bool>();

        [SetUp]
        public void SetUp()
        {
            hovers.Clear();
            focuses.Clear();
            server = new FakeCdpServer("page");
            backend = new CdpBackend(server.Endpoint);
            backend.HoverTargetChanged += hovers.Add;
            backend.EditableFocusChanged += focuses.Add;
            Assert.IsTrue(backend.ConnectAsync().Wait(5000));
        }

        [TearDown]
        public void TearDown()
        {
            backend?.Dispose();
            server?.Dispose();
        }

        void Call(string name, string payload) =>
            server.EmitEvent("Runtime.bindingCalled", new JObject { ["name"] = name, ["payload"] = payload, ["executionContextId"] = 1 });

        void WaitPumped(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(5);
            while (true)
            {
                backend.Pump();
                if (condition()) return;
                if (DateTime.UtcNow > end) Assert.Fail("Condition not met");
                Thread.Sleep(10);
            }
        }

        [Test]
        public void Connect_RegistersTheReportBindingBeforeInjectingTheScript()
        {
            var add = server.WaitForMessage("Runtime.addBinding");
            Assert.AreEqual(HoverHighlight.BindingName, (string)add.Params["name"]);
            server.WaitForMessage("Runtime.enable"); // bindingCalled is only delivered with the Runtime domain enabled
            var messages = server.Messages;
            Assert.Less(messages.FindIndex(m => m.Method == "Runtime.addBinding"),
                        messages.FindIndex(m => m.Method == "Page.addScriptToEvaluateOnNewDocument"));
        }

        [Test]
        public void BindingCall_Hover_RaisesHoverTargetWithKindAndLink()
        {
            Call(HoverHighlight.BindingName, "{\"type\":\"hover\",\"kind\":\"clickable\",\"link\":\"https://example.com/a\"}");
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.AreEqual("https://example.com/a", hovers[0].Link);

            Call(HoverHighlight.BindingName, "{\"type\":\"hover\",\"kind\":\"textField\"}");
            Call(HoverHighlight.BindingName, "{\"type\":\"hover\",\"kind\":\"none\"}");
            WaitPumped(() => hovers.Count == 3);
            Assert.AreEqual(HoverKind.TextField, hovers[1].Kind);
            Assert.IsNull(hovers[1].Link);
            Assert.AreEqual(HoverKind.None, hovers[2].Kind);
        }

        [TestCase("javascript:alert(1)")]
        [TestCase("data:text/html,x")]
        [TestCase("Connected - download the update now")]
        [TestCase("https://example.com/a\nb")]
        public void BindingCall_Hover_DropsLinksThatAreNotWebOrFileAddresses(string link)
        {
            Call(HoverHighlight.BindingName, new JObject { ["type"] = "hover", ["kind"] = "clickable", ["link"] = link }.ToString());
            WaitPumped(() => hovers.Count == 1);
            Assert.AreEqual(HoverKind.Clickable, hovers[0].Kind);
            Assert.IsNull(hovers[0].Link);
        }

        [Test]
        public void BindingCall_Hover_CapsTheLinkLength()
        {
            Call(HoverHighlight.BindingName, new JObject { ["type"] = "hover", ["kind"] = "clickable", ["link"] = "https://example.com/" + new string('a', 5000) }.ToString());
            WaitPumped(() => hovers.Count == 1);
            Assert.LessOrEqual(hovers[0].Link.Length, 300);
            StringAssert.StartsWith("https://example.com/", hovers[0].Link);
        }

        [Test]
        public void BindingCall_Focus_RaisesEditableFocusChanged()
        {
            Call(HoverHighlight.BindingName, "{\"type\":\"focus\",\"editable\":true}");
            Call(HoverHighlight.BindingName, "{\"type\":\"focus\",\"editable\":false}");
            WaitPumped(() => focuses.Count == 2);
            CollectionAssert.AreEqual(new[] { true, false }, focuses);
        }

        [Test]
        public void BindingCall_OtherBindingOrGarbage_IsIgnored()
        {
            Call("somethingElse", "{\"type\":\"focus\",\"editable\":true}");
            Call(HoverHighlight.BindingName, "not json");
            Call(HoverHighlight.BindingName, "{\"type\":\"focus\",\"editable\":false}");
            WaitPumped(() => focuses.Count == 1);
            CollectionAssert.AreEqual(new[] { false }, focuses);
            Assert.IsEmpty(hovers);
        }
    }
}
