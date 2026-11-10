using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using XRChromeWebview.Cdp;

namespace XRChromeWebview
{
    public sealed class BackendOptions
    {
        public int ViewportWidth = 1280;
        public int ViewportHeight = 720;
        public int JpegQuality = 70;
    }

    public sealed class CdpBackend : IBrowserBackend
    {
#pragma warning disable 0067 // raised by later tickets
        public event Action LoadingStarted;
        public event Action Loaded;
        public event Action<string> TitleChanged;
        public event Action<string> UrlChanged;
        public event Action<string> Error;
#pragma warning restore 0067

        readonly string endpoint;
        CdpClient page;

        /// <param name="endpoint">HTTP debug endpoint of the Remote Browser, e.g. http://127.0.0.1:9222</param>
        public CdpBackend(string endpoint, BackendOptions options = null)
        {
            this.endpoint = endpoint.TrimEnd('/');
            this.options = options ?? new BackendOptions();
            Texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        }

        readonly BackendOptions options;
        readonly ConcurrentQueue<byte[]> frames = new ConcurrentQueue<byte[]>();

        public Texture2D Texture { get; }

        /// <summary>Main-thread tick: decodes only the newest pending Frame into <see cref="Texture"/>.</summary>
        public void Pump()
        {
            byte[] newest = null;
            while (frames.TryDequeue(out var f)) newest = f;
            if (newest != null) Texture.LoadImage(newest);
        }

        void OnEvent(string method, JObject p)
        {
            if (method != "Page.screencastFrame") return;
            frames.Enqueue(Convert.FromBase64String((string)p["data"]));
            _ = AckAsync(page, (int)p["sessionId"]);
        }

        static async Task AckAsync(CdpClient client, int sessionId)
        {
            try { await client.SendAsync("Page.screencastFrameAck", new JObject { ["sessionId"] = sessionId }).ConfigureAwait(false); }
            catch (Exception) { /* connection gone */ }
        }

        /// <summary>Attaches to the first page target, creating one if there is none.</summary>
        public async Task ConnectAsync()
        {
            using (var http = new HttpClient())
            {
                var target = await FirstPage(http).ConfigureAwait(false);
                if (target == null)
                {
                    var version = JObject.Parse(await http.GetStringAsync(endpoint + "/json/version").ConfigureAwait(false));
                    using (var browser = new CdpClient())
                    {
                        await browser.ConnectAsync(new Uri((string)version["webSocketDebuggerUrl"])).ConfigureAwait(false);
                        var created = await browser.SendAsync("Target.createTarget", new JObject { ["url"] = "about:blank" }).ConfigureAwait(false);
                        string id = (string)created["targetId"];
                        target = (await ListTargets(http).ConfigureAwait(false)).First(t => (string)t["id"] == id);
                    }
                }
                page = new CdpClient();
                page.EventReceived += OnEvent;
                await page.ConnectAsync(new Uri((string)target["webSocketDebuggerUrl"])).ConfigureAwait(false);
                await page.SendAsync("Page.enable").ConfigureAwait(false);
                await page.SendAsync("Emulation.setDeviceMetricsOverride", new JObject
                {
                    ["width"] = options.ViewportWidth,
                    ["height"] = options.ViewportHeight,
                    ["deviceScaleFactor"] = 1,
                    ["mobile"] = false,
                }).ConfigureAwait(false);
                await page.SendAsync("Page.startScreencast", new JObject
                {
                    ["format"] = "jpeg",
                    ["quality"] = options.JpegQuality,
                    ["everyNthFrame"] = 1,
                    ["maxWidth"] = options.ViewportWidth,
                    ["maxHeight"] = options.ViewportHeight,
                }).ConfigureAwait(false);
            }
        }

        async Task<JObject> FirstPage(HttpClient http) =>
            (await ListTargets(http).ConfigureAwait(false)).FirstOrDefault(t => (string)t["type"] == "page");

        async Task<JObject[]> ListTargets(HttpClient http) =>
            JArray.Parse(await http.GetStringAsync(endpoint + "/json").ConfigureAwait(false)).Cast<JObject>().ToArray();

        public void Dispose()
        {
            page?.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Texture);
            else UnityEngine.Object.DestroyImmediate(Texture);
        }

        public void Navigate(string url) =>
            _ = page.SendAsync("Page.navigate", new JObject { ["url"] = url });

        public void Reload() => throw new NotImplementedException();
        public void Back() => throw new NotImplementedException();
        public void Forward() => throw new NotImplementedException();
        public void PointerMove(Vector2 uv) => throw new NotImplementedException();
        public void PointerDown(Vector2 uv, PointerButton button) => throw new NotImplementedException();
        public void PointerUp(Vector2 uv, PointerButton button) => throw new NotImplementedException();
        public void Scroll(Vector2 uv, Vector2 delta) => throw new NotImplementedException();
        public void InsertText(string text) => throw new NotImplementedException();
        public void Key(BrowserKey key) => throw new NotImplementedException();
    }
}
