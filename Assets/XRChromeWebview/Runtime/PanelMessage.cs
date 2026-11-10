using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>Legacy TextMesh with the built-in font (needs no asset import), shared by <see cref="PanelMessage"/> and the Overlay.</summary>
    static class PanelText
    {
        public static TextMesh Add(GameObject go, TextAnchor anchor, Color color, float characterSize)
        {
            var text = go.AddComponent<TextMesh>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = text.font.material;
            text.anchor = anchor;
            text.alignment = TextAlignment.Center;
            text.color = color;
            text.fontSize = 64;
            text.characterSize = characterSize;
            return text;
        }
    }

    /// <summary>Error text on the Panel itself, in front of an opaque backdrop. A child of the Panel; created by <see cref="BrowserPanel"/> on the first message.</summary>
    public sealed class PanelMessage : MonoBehaviour
    {
        TextMesh text;

        public static PanelMessage Create(Transform panel, Material backdropSource)
        {
            var go = new GameObject("PanelMessage");
            go.transform.SetParent(panel, false);
            var message = go.AddComponent<PanelMessage>();
            message.Init(panel, backdropSource);
            return message;
        }

        void Init(Transform panel, Material backdropSource)
        {
            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(back.GetComponent<Collider>()); // must not intercept Panel raycasts
            back.transform.SetParent(transform, false);
            back.transform.localPosition = new Vector3(0f, 0f, 0.005f);
            back.transform.localScale = new Vector3(1.5f, 0.7f, 1f);
            back.GetComponent<Renderer>().material = new Material(backdropSource) { mainTexture = null, color = new Color(0f, 0f, 0f, 1f) };
            // Panel is scaled to its aspect ratio; undo it so the text is not stretched.
            transform.localPosition = new Vector3(0f, 0f, -0.01f);
            transform.localScale = new Vector3(1f / panel.localScale.x, 1f / panel.localScale.y, 1f);
            text = PanelText.Add(gameObject, TextAnchor.MiddleCenter, new Color(1f, 0.45f, 0.4f), 0.012f);
        }

        public void Show(string message)
        {
            text.text = Wrap(message, 38);
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);

        static string Wrap(string text, int width)
        {
            var sb = new System.Text.StringBuilder();
            int col = 0;
            foreach (var word in text.Split(' '))
            {
                if (col > 0 && col + word.Length + 1 > width) { sb.Append('\n'); col = 0; }
                else if (col > 0) { sb.Append(' '); col++; }
                sb.Append(word);
                col += word.Length;
            }
            return sb.ToString();
        }
    }
}
