using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>Small reticle (ring and center dot) on the Panel where the Pointer is, so the user can see where a click will land. A child of the Panel, created by <see cref="ControllerRayPanelInput"/>.</summary>
    public sealed class PanelCursor : MonoBehaviour
    {
        const float SizeMeters = 0.025f;
        static readonly Color IdleColor = new Color(0.1f, 0.9f, 1f);
        static readonly Color PressedColor = new Color(1f, 0.55f, 0.1f);

        Transform panel;
        Material accent;

        public static PanelCursor Create(Transform panel, Material source)
        {
            var go = new GameObject("PanelCursor");
            go.transform.SetParent(panel, false);
            var cursor = go.AddComponent<PanelCursor>();
            cursor.panel = panel;
            // Dark outline first so the reticle reads on light and dark pages alike, accent shapes in front of it.
            AddShape(go.transform, source, Color.black, 0f, RingMesh(0.45f, 1f, 32));
            AddShape(go.transform, source, Color.black, 0f, RingMesh(0f, 0.3f, 16));
            cursor.accent = AddShape(go.transform, source, IdleColor, -0.001f, RingMesh(0.6f, 0.85f, 32));
            var dot = AddShape(go.transform, source, IdleColor, -0.001f, RingMesh(0f, 0.18f, 16));
            cursor.accentDot = dot;
            go.SetActive(false);
            return cursor;
        }

        Material accentDot;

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

        public void Show(Vector2 uv, bool pressed)
        {
            float size = SizeMeters * (pressed ? 1.4f : 1f);
            // The Panel is scaled to its aspect ratio; undo it so the reticle stays round.
            transform.localScale = new Vector3(size / panel.localScale.x, size / panel.localScale.y, 1f);
            transform.localPosition = new Vector3(uv.x - 0.5f, uv.y - 0.5f, -0.02f);
            accent.color = accentDot.color = pressed ? PressedColor : IdleColor;
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);
    }
}
