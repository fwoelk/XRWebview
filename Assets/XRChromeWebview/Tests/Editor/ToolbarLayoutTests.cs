using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class ToolbarLayoutTests
    {
        // Panel 1.6 m wide, 0.9 m high; points are meters from the Panel center, y up.
        readonly ToolbarLayout layout = new ToolbarLayout(1.6f, 0.9f);

        [Test]
        public void ButtonCenters_HitTheirOwnButton()
        {
            Assert.AreEqual(ToolbarItem.Back, layout.HitTest(layout.Center(ToolbarItem.Back)));
            Assert.AreEqual(ToolbarItem.Forward, layout.HitTest(layout.Center(ToolbarItem.Forward)));
            Assert.AreEqual(ToolbarItem.Reload, layout.HitTest(layout.Center(ToolbarItem.Reload)));
            Assert.AreEqual(ToolbarItem.Address, layout.HitTest(layout.Center(ToolbarItem.Address)));
        }

        [Test]
        public void ToolbarSitsAboveThePanel_AndOrdersBackForwardReloadAddressLeftToRight()
        {
            float y = layout.Center(ToolbarItem.Back).y;
            Assert.Greater(y - layout.Size(ToolbarItem.Back).y / 2f, 0.45f);
            Assert.Less(layout.Center(ToolbarItem.Back).x, layout.Center(ToolbarItem.Forward).x);
            Assert.Less(layout.Center(ToolbarItem.Forward).x, layout.Center(ToolbarItem.Reload).x);
            Assert.Less(layout.Center(ToolbarItem.Reload).x, layout.Center(ToolbarItem.Address).x);
        }

        [Test]
        public void AddressFieldEndsAtThePanelRightEdge()
        {
            var c = layout.Center(ToolbarItem.Address);
            Assert.AreEqual(0.8f, c.x + layout.Size(ToolbarItem.Address).x / 2f, 0.001f);
        }

        [Test]
        public void PointsOnThePanelOrFarAway_HitNothing()
        {
            Assert.AreEqual(ToolbarItem.None, layout.HitTest(Vector2.zero));
            Assert.AreEqual(ToolbarItem.None, layout.HitTest(new Vector2(0f, 3f)));
        }
    }
}
