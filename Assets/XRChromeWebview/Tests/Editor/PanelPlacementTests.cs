using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace XRChromeWebview.Tests
{
    public class PanelPlacementTests
    {
        [Test]
        public void InFrontOfHead_PutsPanelAtEyeHeightAlongHeadYaw()
        {
            PanelPlacement.InFrontOfHead(new Vector3(1f, 1.2f, 2f), Quaternion.Euler(0f, 90f, 0f), 1.5f, out var position, out var rotation);

            Assert.That(position.x, Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(position.y, Is.EqualTo(1.2f).Within(1e-4f));
            Assert.That(position.z, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(rotation * Vector3.forward, Is.EqualTo(Vector3.right).Using(Vector3EqualityComparer.Instance));
        }

        [Test]
        public void InFrontOfHead_IgnoresPitchAndRoll()
        {
            PanelPlacement.InFrontOfHead(Vector3.zero, Quaternion.Euler(60f, 0f, 20f), 2f, out var position, out var rotation);

            Assert.That(position.y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(position.z, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(rotation * Vector3.up, Is.EqualTo(Vector3.up).Using(Vector3EqualityComparer.Instance));
        }

        [Test]
        public void InFrontOfHead_LookingStraightDown_FallsBackToHeadUp()
        {
            PanelPlacement.InFrontOfHead(Vector3.zero, Quaternion.Euler(90f, 0f, 0f), 1.5f, out var position, out _);

            Assert.That(new Vector2(position.x, position.z).magnitude, Is.EqualTo(1.5f).Within(1e-4f));
        }
    }
}
