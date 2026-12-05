using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace XRWebview.Tests
{
    /// <summary>The rules behind the Reticle style: defaults, which color and size a shape gets, and the transition. Meshes and drawing are checked on the headset.</summary>
    public class ReticleStyleTests
    {
        static void AssertColor(Color expected, Color actual) => Assert.That(actual, Is.EqualTo(expected).Using(ColorEqualityComparer.Instance));

        [Test]
        public void Default_IsTheLook()
        {
            var style = new ReticleStyle();

            AssertColor(new Color(1f, 1f, 0.878f), style.idleColor);
            AssertColor(new Color(1f, 1f, 0.878f), style.hoverColor);
            AssertColor(new Color(1f, 0.55f, 0.1f), style.pressedColor);
            AssertColor(Color.black, style.outlineColor);
            Assert.AreEqual(0.0046875f, style.diameter);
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
        public void SizeMeters_DefaultSizes()
        {
            var style = new ReticleStyle();

            Assert.AreEqual(0.0046875f, ReticleLook.SizeMeters(style, ReticleShape.Ring), 1e-6f);
            Assert.AreEqual(0.0065625f, ReticleLook.SizeMeters(style, ReticleShape.FilledRing), 1e-6f);
            Assert.AreEqual(0.00609375f, ReticleLook.SizeMeters(style, ReticleShape.IBeam), 1e-6f);
            Assert.AreEqual(0.00328125f, ReticleLook.SizeMeters(style, ReticleShape.Pressed), 1e-6f);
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

        // Unity bakes the defaults of a missing field into the prefab's import the first time and keeps them when the code default changes,
        // so the prefab says its style explicitly (found on the headset: it kept the old look). It must match the code default.
        [Test]
        public void BrowserPanelPrefab_HasTheDefaultStyle()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath("240fb6e9b7b574e61a7508edd52bd2fc"));
            var style = prefab.GetComponentInChildren<BrowserPanel>(true).ReticleStyle;
            var expected = new ReticleStyle();

            Assert.AreEqual(JsonUtility.ToJson(expected), JsonUtility.ToJson(style));
        }
    }
}
