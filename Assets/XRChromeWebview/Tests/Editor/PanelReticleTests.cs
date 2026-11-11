using NUnit.Framework;
using UnityEngine;

namespace XRChromeWebview.Tests
{
    public class PanelReticleTests
    {
        [Test]
        public void RingMesh_CoversTheRingFacingTheViewerOnTheNegativeZSide()
        {
            var mesh = PanelReticle.RingMesh(0.5f, 1f, 8);
            try
            {
                Assert.AreEqual(16, mesh.vertexCount);
                var v = mesh.vertices;
                var t = mesh.triangles;
                Assert.AreEqual(8 * 6, t.Length);
                foreach (var p in v)
                    Assert.That(new Vector2(p.x, p.y).magnitude, Is.EqualTo(0.5f).Within(1e-4f).Or.EqualTo(1f).Within(1e-4f));
                for (int i = 0; i < t.Length; i += 3)
                {
                    var normal = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    Assert.LessOrEqual(normal.z, 1e-6f, "triangle must not face away from the viewer in front of the Panel");
                }
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [TestCase(ReticleShape.Ring)]
        [TestCase(ReticleShape.FilledRing)]
        [TestCase(ReticleShape.IBeam)]
        [TestCase(ReticleShape.Pressed)]
        [TestCase(ReticleShape.Grab)]
        public void ShapeMeshes_AreNonEmptyAndFaceTheViewer(ReticleShape shape)
        {
            var (outline, accent, scale) = PanelReticle.ShapeMeshes(shape);
            try
            {
                Assert.Greater(scale, 0f);
                foreach (var mesh in new[] { outline, accent })
                {
                    var v = mesh.vertices;
                    var t = mesh.triangles;
                    Assert.Greater(t.Length, 0);
                    for (int i = 0; i < t.Length; i += 3)
                        Assert.LessOrEqual(Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).z, 1e-6f, shape + " triangle " + i / 3);
                }
            }
            finally { Object.DestroyImmediate(outline); Object.DestroyImmediate(accent); }
        }
    }
}
