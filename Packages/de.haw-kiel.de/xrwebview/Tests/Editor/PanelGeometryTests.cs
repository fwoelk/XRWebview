using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace XRWebview.Tests
{
    public class PanelGeometryTests
    {
        static readonly Vector2Int Min = new Vector2Int(640, 360);
        static readonly Vector2Int Max = new Vector2Int(1920, 1080);

        [Test]
        public void ViewportFor_UsesTheFixedDensityOf1280PixelsPerMeter()
        {
            Assert.AreEqual(new Vector2Int(1280, 720), PanelGeometry.ViewportFor(new Vector2(1f, 0.5625f), Min, Max));
            Assert.AreEqual(new Vector2Int(1600, 960), PanelGeometry.ViewportFor(new Vector2(1.25f, 0.75f), Min, Max));
        }

        [Test]
        public void ViewportFor_RoundsToWholePixels()
        {
            Assert.AreEqual(new Vector2Int(1000, 500), PanelGeometry.ViewportFor(new Vector2(0.7815f, 0.3904f), Min, Max));
        }

        [Test]
        public void ViewportFor_ClampsWidthAndHeightIndependently()
        {
            Assert.AreEqual(new Vector2Int(640, 1080), PanelGeometry.ViewportFor(new Vector2(0.1f, 5f), Min, Max));
            Assert.AreEqual(new Vector2Int(1920, 360), PanelGeometry.ViewportFor(new Vector2(5f, 0.1f), Min, Max));
        }

        [Test]
        public void SizeMeters_IsViewportAt1280PixelsPerMeter()
        {
            Assert.AreEqual(new Vector2(1f, 0.5625f), PanelGeometry.SizeMeters(new Vector2Int(1280, 720)));
        }

        [Test]
        public void AnchoredPosition_KeepsTheTopLeftCornerInPlace()
        {
            var pos = new Vector3(1f, 2f, 3f);
            var rot = Quaternion.Euler(0f, 90f, 0f);
            var oldSize = new Vector2(2f, 1f);
            var newSize = new Vector2(3f, 2f);
            Vector3 topLeftBefore = pos + rot * new Vector3(-oldSize.x / 2f, oldSize.y / 2f, 0f);

            var moved = PanelGeometry.AnchoredPosition(pos, rot, oldSize, newSize);

            Vector3 topLeftAfter = moved + rot * new Vector3(-newSize.x / 2f, newSize.y / 2f, 0f);
            Assert.That(topLeftAfter, Is.EqualTo(topLeftBefore).Using(Vector3EqualityComparer.Instance));
            Assert.That(moved, Is.Not.EqualTo(pos).Using(Vector3EqualityComparer.Instance));
        }

        [Test]
        public void AnchoredPosition_Unrotated_GrowingMovesRightAndDown()
        {
            var moved = PanelGeometry.AnchoredPosition(Vector3.zero, Quaternion.identity, new Vector2(2f, 1f), new Vector2(4f, 3f));
            Assert.That(moved, Is.EqualTo(new Vector3(1f, -1f, 0f)).Using(Vector3EqualityComparer.Instance));
        }

        // The document is the page plus the bars; the page must stay at the Panel's origin, so the document moves toward the bar that is shown.
        [TestCase(56f, 56f, 0f)]
        [TestCase(0f, 0f, 0f)]
        [TestCase(56f, 0f, 28f / 1280f)] // Toolbar only: the document's center is above the page's, so the document moves up
        [TestCase(0f, 56f, -28f / 1280f)] // Status Bar only: it moves down
        public void DocumentOffsetMeters_KeepsThePageCentered(float topBar, float bottomBar, float expected)
        {
            Assert.AreEqual(expected, PanelGeometry.DocumentOffsetMeters(topBar, bottomBar), 1e-6f);
        }
    }
}
