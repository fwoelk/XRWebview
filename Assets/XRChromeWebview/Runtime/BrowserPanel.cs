using System;
using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>World-space Panel: owns a Backend, shows its Frames on this object's renderer and keeps the Viewport aspect ratio.</summary>
    [RequireComponent(typeof(Renderer))]
    public sealed class BrowserPanel : MonoBehaviour
    {
        /// <summary>Editor-only seam: when <see cref="endpoint"/> is empty, supplies an endpoint (the Editor assembly launches Chrome here).</summary>
        public static Func<string> EndpointProvider;

        /// <summary>Editor-only seam: set while play mode is ending, so the expected loss of the Remote Browser is not reported as an error.</summary>
        public static bool ShuttingDown;

        [Tooltip("HTTP debug endpoint of the Remote Browser. On a device this is reached through `adb reverse` (scripts/start-remote-browser.sh).")]
        [SerializeField] string endpoint = "http://127.0.0.1:9222";
        [Tooltip("In the Editor, launch and use the Editor Chrome instead of the endpoint above. Untick to point the Editor at the start script's Chrome.")]
        [SerializeField] bool useEditorChrome = true;
        [SerializeField] string startUrl = "https://example.com";
        [SerializeField] int viewportWidth = 1280;
        [SerializeField] int viewportHeight = 720;
        [Tooltip("World height of the Panel in meters; the width follows the Viewport aspect ratio.")]
        [SerializeField] float height = 1f;

        CdpBackend backend;

        public IBrowserBackend Backend => backend;

        async void OnEnable()
        {
            transform.localScale = new Vector3(height * viewportWidth / viewportHeight, height, 1f);
            ShowMessage(null);
            string ep = PanelEndpoint.Resolve(endpoint, EndpointProvider, useEditorChrome);
            if (string.IsNullOrEmpty(ep))
            {
                Fail("No Remote Browser endpoint configured.");
                return;
            }
            var b = new CdpBackend(ep, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = b;
#if UNITY_EDITOR || DEBUG
            overlay = PanelOverlay.Attach(this, b);
#endif
            b.Error += msg => { if (!ShuttingDown) Fail(msg); };
            GetComponent<Renderer>().material.mainTexture = b.Texture;
            try
            {
                await b.ConnectAsync();
                if (backend != b) return; // disabled while connecting
                b.Navigate(startUrl);
            }
            catch (Exception e)
            {
                if (backend == b) Fail("Cannot reach the Remote Browser at " + ep + ". Is scripts/start-remote-browser.sh running? (" + e.Message + ")");
            }
        }

        void Fail(string message)
        {
            Debug.LogError("BrowserPanel: " + message, this);
            ShowMessage(message);
        }

        // Error text on the Panel itself; legacy TextMesh with the built-in font needs no asset import.
        void ShowMessage(string message)
        {
            if (message == null)
            {
                if (messageText != null) messageText.gameObject.SetActive(false);
                return;
            }
            if (messageText == null)
            {
                var go = new GameObject("PanelMessage");
                go.transform.SetParent(transform, false);
                var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(back.GetComponent<Collider>()); // must not intercept Panel raycasts
                back.transform.SetParent(go.transform, false);
                back.transform.localPosition = new Vector3(0f, 0f, 0.005f);
                back.transform.localScale = new Vector3(1.5f, 0.7f, 1f);
                var backRenderer = back.GetComponent<Renderer>();
                backRenderer.material = new Material(GetComponent<Renderer>().sharedMaterial) { mainTexture = null, color = new Color(0f, 0f, 0f, 1f) };
                go.transform.localPosition = new Vector3(0f, 0f, -0.01f);
                go.transform.localScale = new Vector3(1f / (height * viewportWidth / viewportHeight), 1f / height, 1f);
                messageText = go.AddComponent<TextMesh>();
                messageText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                go.GetComponent<MeshRenderer>().sharedMaterial = messageText.font.material;
                messageText.anchor = TextAnchor.MiddleCenter;
                messageText.alignment = TextAlignment.Center;
                messageText.color = new Color(1f, 0.45f, 0.4f);
                messageText.fontSize = 64;
                messageText.characterSize = 0.012f;
            }
            messageText.text = Wrap(message, 38);
            messageText.gameObject.SetActive(true);
        }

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

        TextMesh messageText;

        void Update() => backend?.Pump();

#if UNITY_EDITOR || DEBUG
        PanelOverlay overlay;
#endif

        void OnDisable()
        {
#if UNITY_EDITOR || DEBUG
            if (overlay != null) Destroy(overlay.gameObject);
            overlay = null;
#endif
            backend?.Dispose();
            backend = null;
        }
    }
}
