using UnityEngine;

namespace XRWebview
{
    /// <summary>The Reticle: the shape on the Panel at the Pointer, showing what a press would do there (see <see cref="ReticleShape"/>). A child of the Panel, drawn only under its owner token.</summary>
    public sealed class PanelReticle : MonoBehaviour
    {
        sealed class Group
        {
            public GameObject Root;
            public Material Outline, Accent;
        }

        // What is drawn now; it follows the style's target with its transition time and snaps when the Reticle appears.
        Color shownColor;
        float shownSize;

        BrowserPanel panel;
        readonly Group[] groups = new Group[System.Enum.GetValues(typeof(ReticleShape)).Length];

        /// <summary>The Panel's Reticle, created on first use.</summary>
        public static PanelReticle GetOrCreate(BrowserPanel panel, Material source)
        {
            var existing = panel.transform.Find("PanelReticle");
            return existing != null ? existing.GetComponent<PanelReticle>() : Create(panel, source);
        }

        static PanelReticle Create(BrowserPanel panel, Material source)
        {
            var go = new GameObject("PanelReticle");
            go.transform.SetParent(panel.transform, false);
            var reticle = go.AddComponent<PanelReticle>();
            reticle.panel = panel;
            foreach (ReticleShape shape in System.Enum.GetValues(typeof(ReticleShape)))
            {
                var (outline, accent, _) = ShapeMeshes(shape);
                var root = new GameObject(shape.ToString());
                root.transform.SetParent(go.transform, false);
                // Dark outline first so the Reticle reads on light and dark pages alike, the accent in front of it.
                var defaults = new ReticleStyle();
                reticle.groups[(int)shape] = new Group
                {
                    Root = root,
                    Outline = AddShape(root.transform, source, defaults.outlineColor, 0f, outline),
                    Accent = AddShape(root.transform, source, defaults.idleColor, -0.001f, accent),
                };
                root.SetActive(false);
            }
            go.SetActive(false);
            return reticle;
        }

        /// <summary>Outline and accent meshes of a shape in a unit square around the Pointer, and the size factor the shape is drawn at.</summary>
        public static (Mesh outline, Mesh accent, float scale) ShapeMeshes(ReticleShape shape)
        {
            switch (shape)
            {
                case ReticleShape.FilledRing: return (RingMesh(0f, 1f, 32), RingMesh(0f, 0.8f, 32), ReticleLook.ShapeScale(shape));
                case ReticleShape.Pressed: return (RingMesh(0f, 1f, 32), RingMesh(0f, 0.75f, 32), ReticleLook.ShapeScale(shape));
                case ReticleShape.IBeam:
                    return (Merge(IBeamRects(0.12f)), Merge(IBeamRects(0f)), ReticleLook.ShapeScale(shape));
                default: return (RingMesh(0.45f, 1f, 32), RingMesh(0.6f, 0.85f, 32), ReticleLook.ShapeScale(shape));
            }
        }

        // Rectangles (x0, y0, x1, y1) grown by 'grow' on every side.
        static Mesh Merge(Vector4[] rects)
        {
            var vertices = new Vector3[rects.Length * 4];
            var triangles = new int[rects.Length * 6];
            for (int i = 0; i < rects.Length; i++)
            {
                var r = rects[i];
                vertices[4 * i] = new Vector3(r.x, r.y, 0f);
                vertices[4 * i + 1] = new Vector3(r.z, r.y, 0f);
                vertices[4 * i + 2] = new Vector3(r.z, r.w, 0f);
                vertices[4 * i + 3] = new Vector3(r.x, r.w, 0f);
                int o = 4 * i;
                int[] t = { o, o + 2, o + 1, o, o + 3, o + 2 };
                t.CopyTo(triangles, 6 * i);
            }
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector4[] Grow(float g, params Vector4[] rects)
        {
            for (int i = 0; i < rects.Length; i++) rects[i] += new Vector4(-g, -g, g, g);
            return rects;
        }

        static Vector4[] IBeamRects(float g) => Grow(g,
            new Vector4(-0.12f, -0.8f, 0.12f, 0.8f),
            new Vector4(-0.45f, 0.62f, 0.45f, 0.8f),
            new Vector4(-0.45f, -0.8f, 0.45f, -0.62f));

        static Material AddShape(Transform parent, Material source, Color color, float z, Mesh mesh)
        {
            var go = new GameObject("Shape");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(source) { mainTexture = null, color = color };
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return material;
        }

        /// <summary>Flat ring in the XY plane, facing the viewer on the negative Z side (like a Quad); <paramref name="inner"/> 0 makes a disc.</summary>
        public static Mesh RingMesh(float inner, float outer, int segments)
        {
            var vertices = new Vector3[segments * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                vertices[2 * i] = dir * inner;
                vertices[2 * i + 1] = dir * outer;
                int j = (i + 1) % segments;
                triangles[6 * i] = 2 * i;
                triangles[6 * i + 1] = 2 * j + 1;
                triangles[6 * i + 2] = 2 * i + 1;
                triangles[6 * i + 3] = 2 * i;
                triangles[6 * i + 4] = 2 * j;
                triangles[6 * i + 5] = 2 * j + 1;
            }
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        object owner;

        /// <summary>Draws the Reticle at <paramref name="uv"/> (Panel texture coordinates) for <paramref name="owner"/>, looking as <paramref name="style"/> says.</summary>
        public void Show(object owner, Vector2 uv, ReticleShape shape, ReticleStyle style)
        {
            this.owner = owner;
            var group = groups[(int)shape];
            for (int i = 0; i < groups.Length; i++) groups[i].Root.SetActive(groups[i] == group);
            var targetColor = ReticleLook.AccentColor(style, shape);
            float targetSize = ReticleLook.SizeMeters(style, shape);
            if (!gameObject.activeSelf)
            {
                shownColor = targetColor;
                shownSize = targetSize;
            }
            else
            {
                shownColor = ReticleLook.Follow(shownColor, targetColor, Time.unscaledDeltaTime, style.transitionSeconds);
                shownSize = ReticleLook.Follow(shownSize, targetSize, Time.unscaledDeltaTime, style.transitionSeconds);
            }
            transform.localScale = new Vector3(shownSize, shownSize, 1f);
            transform.localPosition = panel.PageToLocal(uv, -style.zOffset);
            group.Accent.color = shownColor;
            group.Outline.color = style.outlineColor;
            gameObject.SetActive(true);
        }

        /// <summary>Hides the Reticle unless another owner has taken it over since.</summary>
        public void Hide(object owner)
        {
            if (this.owner != owner) return;
            this.owner = null;
            gameObject.SetActive(false);
        }
    }
}
