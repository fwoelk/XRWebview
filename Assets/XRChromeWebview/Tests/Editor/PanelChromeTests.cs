using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace XRChromeWebview.Tests
{
    /// <summary>The Toolbar, Status Bar, panel message and Overlay as views over the Panel's UXML (no scene, no XRI: pointer delivery is covered by the Play Mode test).</summary>
    public class PanelChromeTests
    {
        const string UxmlPath = "Assets/XRChromeWebview/Panel/BrowserPanel.uxml";

        VisualElement root;
        RecordingBackend backend;
        float now;

        [SetUp]
        public void SetUp()
        {
            root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath).Instantiate();
            backend = new RecordingBackend();
            now = 0f;
        }

        PanelToolbar NewToolbar() => new PanelToolbar(root, () => backend, () => now);

        // ---------- Toolbar ----------

        [Test]
        public void Uxml_HasAllElementsOfTheChrome()
        {
            foreach (var name in new[] { "back", "forward", "reload", "address", "toolbar", "page-view", "status-bar", "status", "message", "message-text", "overlay" })
                Assert.IsNotNull(root.Q(name), name);
        }

        [Test]
        public void BackForwardReload_GoToTheBackend()
        {
            var toolbar = NewToolbar();
            toolbar.Press(ToolbarItem.Back);
            toolbar.Press(ToolbarItem.Forward);
            toolbar.Press(ToolbarItem.Reload);
            CollectionAssert.AreEqual(new[] { "back", "forward", "reload" }, backend.Calls);
        }

        [Test]
        public void MouseClick_OnAToolbarButton_IsIgnored()
        {
            using var toolbar = NewToolbar();
            using var click = ClickEvent.GetPooled(); // pointerType is "mouse" or empty here, not "tracked"
            click.target = root.Q<Button>("reload");
            root.Q<Button>("reload").SendEvent(click);
            CollectionAssert.IsEmpty(backend.Calls);
        }

        [Test]
        public void Buttons_DoNothingWhileNotConnected()
        {
            backend.IsConnected = false;
            NewToolbar().Press(ToolbarItem.Reload);
            CollectionAssert.IsEmpty(backend.Calls);
        }

        [Test]
        public void Address_ShowsThePageAddress_AndClickingItOpensTheKeyboardWithIt()
        {
            using var toolbar = NewToolbar();
            toolbar.Tick(); // picks up the Backend
            backend.RaiseUrl("https://example.com/a");
            Assert.AreEqual("https://example.com/a", root.Q<Button>("address").text);

            string opened = null;
            System.Action<string> handler = a => opened = a;
            PanelToolbar.AddressClicked += handler;
            try { toolbar.Press(ToolbarItem.Address); }
            finally { PanelToolbar.AddressClicked -= handler; }
            Assert.AreEqual("https://example.com/a", opened);
        }

        [Test]
        public void TypedAddress_ShowsInTheLabelWithCaret_UntilEditingEnds()
        {
            using var toolbar = NewToolbar();
            toolbar.Tick();
            backend.RaiseUrl("https://example.com/");
            PanelToolbar.ShowTypedAddress("wiki");
            Assert.AreEqual("wiki|", root.Q<Button>("address").text);
            backend.RaiseUrl("https://example.com/next"); // the page address does not overwrite what is being typed
            Assert.AreEqual("wiki|", root.Q<Button>("address").text);
            PanelToolbar.ShowTypedAddress(null);
            Assert.AreEqual("https://example.com/next", root.Q<Button>("address").text);
        }

        [Test]
        public void AddressDisplay_ShortensLongAddressesAtTheEnd_AndLongTypedTextAtTheStart()
        {
            var longText = new string('a', 60) + "XYZ";
            Assert.AreEqual(new string('a', 47) + "...", AddressDisplay.Format(longText, null));
            Assert.AreEqual("...", AddressDisplay.Format(longText, longText).Substring(0, 3));
            Assert.IsTrue(AddressDisplay.Format(longText, longText).EndsWith("XYZ|"));
            Assert.AreEqual("abc", AddressDisplay.Format("abc", null));
        }

        [Test]
        public void PressedButtonIcon_PulsesWhileWorking_AndStopsOnceLoaded()
        {
            using var toolbar = NewToolbar();
            toolbar.Tick();
            toolbar.Press(ToolbarItem.Reload);
            now = 0.1f;
            toolbar.Tick();
            float pulsing = root.Q<Button>("reload").style.color.value.a;
            Assert.Less(pulsing, 1f);
            Assert.AreEqual(1f, root.Q<Button>("back").style.color.value.a, "other buttons keep their icon");

            now = 1f;
            backend.RaiseLoaded(); // after the minimum pulse time
            toolbar.Tick();
            Assert.AreEqual(1f, root.Q<Button>("reload").style.color.value.a);
        }

        // ---------- Status Bar ----------

        [Test]
        public void StatusBar_ShowsConnectionLoadingAndLink_WithColorClass()
        {
            var bar = new StatusBar(root);
            var label = root.Q<Label>("status");

            bar.Update(backend, null);
            Assert.AreEqual("Connected", label.text);

            backend.IsLoading = true;
            bar.Update(backend, null);
            Assert.AreEqual("Connected · Loading…", label.text);
            Assert.IsTrue(label.ClassListContains("status-loading"));

            backend.IsLoading = false;
            bar.Update(backend, "https://example.com/x");
            Assert.AreEqual("https://example.com/x", label.text);
            Assert.IsFalse(label.ClassListContains("status-loading"));

            backend.State = ConnectionState.Lost;
            bar.Update(backend, null);
            Assert.AreEqual("Connection lost, retrying…", label.text);
            Assert.IsTrue(label.ClassListContains("status-lost"));
        }

        [Test]
        public void StatusBar_IsEmptyWithoutBackend()
        {
            new StatusBar(root).Update(null, null);
            Assert.AreEqual("", root.Q<Label>("status").text);
        }

        // ---------- panel message ----------

        [Test]
        public void Message_IsHiddenUntilShown_ThenShowsTheText_AndHidesAgain()
        {
            var message = new PanelMessage(root);
            var element = root.Q("message");
            element.style.display = StyleKeyword.Null;
            message.Hide();
            Assert.AreEqual(DisplayStyle.None, element.style.display.value);

            message.Show("Cannot reach the Remote Browser");
            Assert.AreEqual(DisplayStyle.Flex, element.style.display.value);
            Assert.AreEqual("Cannot reach the Remote Browser", root.Q<Label>("message-text").text);

            message.Hide();
            Assert.AreEqual(DisplayStyle.None, element.style.display.value);
        }

        // ---------- Overlay ----------

        [Test]
        public void Overlay_ShowsTheStatisticsLine()
        {
            var stats = new OverlayStats();
            stats.AddFrame(9.5, 4.0);
            stats.AddLatency(120);
            var overlay = new PanelOverlay(root, stats);
            overlay.Update(10.0);
            Assert.AreEqual(stats.Format(10.0), root.Q<Label>("overlay").text);
            StringAssert.Contains("click-to-frame 120 ms", root.Q<Label>("overlay").text);
        }
    }
}
