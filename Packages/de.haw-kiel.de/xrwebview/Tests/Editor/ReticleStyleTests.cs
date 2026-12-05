using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace XRWebview.Tests
{
    /// <summary>The rules behind the Reticle style: defaults, which color and size a shape gets, and the transition. Meshes and drawing are checked on the headset.</summary>
    public class ReticleStyleTests
    {
        static void AssertColor(Color expected, Color actual) => Assert.That(actual, Is.EqualTo(expected).Using(ColorEqualityComparer.Instance));

        [Test]
        public void Default_IsTheLookBeforeTheStyleExisted()
        {
            var style = new ReticleStyle();

            AssertColor(new Color(0.1f, 0.9f, 1f), style.idleColor);
            AssertColor(new Color(0.1f, 0.9f, 1f), style.hoverColor);
            AssertColor(new Color(1f, 0.55f, 0.1f), style.pressedColor);
            AssertColor(Color.black, style.outlineColor);
            Assert.AreEqual(0.025f, style.diameter);
            Assert.AreEqual(0.02f, style.zOffset);
            Assert.AreEqual(0f, style.transitionSeconds);
        }

        static ReticleStyle Distinct() => new ReticleStyle
        {
            idleColor = Color.red, hoverColor = Color.green, pressedColor = Color.blue, outlineColor = Color.yellow,
        };

        [Test]
        public void AccentColor_FollowsTheShape()
        {
            var style = Distinct();

            AssertColor(Color.red, ReticleLook.AccentColor(style, ReticleShape.Ring));
            AssertColor(Color.green, ReticleLook.AccentColor(style, ReticleShape.FilledRing));
            AssertColor(Color.green, ReticleLook.AccentColor(style, ReticleShape.IBeam));
            AssertColor(Color.blue, ReticleLook.AccentColor(style, ReticleShape.Pressed));
        }

        [Test]
        public void SizeMeters_DefaultKeepsTheOldSizes()
        {
            var style = new ReticleStyle();

            Assert.AreEqual(0.025f, ReticleLook.SizeMeters(style, ReticleShape.Ring), 1e-6f);
            Assert.AreEqual(0.035f, ReticleLook.SizeMeters(style, ReticleShape.FilledRing), 1e-6f);
            Assert.AreEqual(0.0325f, ReticleLook.SizeMeters(style, ReticleShape.IBeam), 1e-6f);
            Assert.AreEqual(0.0175f, ReticleLook.SizeMeters(style, ReticleShape.Pressed), 1e-6f);
        }

        [Test]
        public void SizeMeters_ScalesWithTheDiameter()
        {
            var style = new ReticleStyle { diameter = 0.014f };

            Assert.AreEqual(0.014f, ReticleLook.SizeMeters(style, ReticleShape.Ring), 1e-6f);
            Assert.AreEqual(0.0196f, ReticleLook.SizeMeters(style, ReticleShape.FilledRing), 1e-6f);
            Assert.AreEqual(0.0098f, ReticleLook.SizeMeters(style, ReticleShape.Pressed), 1e-6f);
        }

        [Test]
        public void Follow_WithoutTransitionTime_SnapsToTheTarget()
        {
            Assert.AreEqual(5f, ReticleLook.Follow(1f, 5f, 0.011f, 0f));
        }

        [Test]
        public void Follow_MovesTowardsTheTarget_AndIsCloseAfterTheTransitionTime()
        {
            Assert.AreEqual(1f, ReticleLook.Follow(1f, 5f, 0f, 0.1f), "no time passed, no movement");

            float half = ReticleLook.Follow(1f, 5f, 0.05f, 0.1f);
            Assert.Greater(half, 1f);
            Assert.Less(half, 5f);

            float after = ReticleLook.Follow(1f, 5f, 0.1f, 0.1f);
            Assert.AreEqual(5f, after, 4f * 0.011f, "within 1% of the way after the transition time");
        }

        [Test]
        public void Follow_Color_MovesEveryChannel()
        {
            var after = ReticleLook.Follow(Color.black, Color.white, 0.1f, 0.1f);

            Assert.AreEqual(1f, after.r, 0.011f);
            Assert.AreEqual(1f, after.g, 0.011f);
            Assert.AreEqual(1f, after.b, 0.011f);
        }
    }
}
