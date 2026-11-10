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

        [Tooltip("HTTP debug endpoint of the Remote Browser, e.g. http://127.0.0.1:9222. Empty: the Editor launches its own Chrome.")]
        [SerializeField] string endpoint = "";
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
            string ep = !string.IsNullOrEmpty(endpoint) ? endpoint : EndpointProvider?.Invoke();
            if (string.IsNullOrEmpty(ep))
            {
                Debug.LogError("BrowserPanel: no endpoint configured.", this);
                return;
            }
            var b = new CdpBackend(ep, new BackendOptions { ViewportWidth = viewportWidth, ViewportHeight = viewportHeight });
            backend = b;
            b.Error += msg => { if (!ShuttingDown) Debug.LogError("BrowserPanel: " + msg, this); };
            GetComponent<Renderer>().material.mainTexture = b.Texture;
            try
            {
                await b.ConnectAsync();
                if (backend != b) return; // disabled while connecting
                b.Navigate(startUrl);
            }
            catch (Exception e)
            {
                if (backend == b) Debug.LogError("BrowserPanel: connect failed: " + e.Message, this);
            }
        }

        void Update() => backend?.Pump();

        void OnDisable()
        {
            backend?.Dispose();
            backend = null;
        }
    }
}
