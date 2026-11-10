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
        public event Action LoadingStarted;
        public event Action Loaded;
        public event Action<string> TitleChanged;
        public event Action<string> UrlChanged;
        public event Action<string> Error;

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
        readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        readonly ConcurrentQueue<byte[]> frames = new ConcurrentQueue<byte[]>();

        public Texture2D Texture { get; }

        public bool IsConnected => connected;
        volatile bool connected;

        /// <summary>Main-thread tick: decodes only the newest pending Frame into <see cref="Texture"/>.</summary>
        public void Pump()
        {
            while (mainThread.TryDequeue(out var action)) action();
            byte[] newest = null;
            while (frames.TryDequeue(out var f)) newest = f;
            if (newest != null) Texture.LoadImage(newest);
        }

        void OnEvent(string method, JObject p)
        {
            switch (method)
            {
                case "Page.screencastFrame":
                    frames.Enqueue(Convert.FromBase64String((string)p["data"]));
                    _ = AckAsync(page, (int)p["sessionId"]);
                    break;
                case "Page.frameStartedLoading":
                    mainThread.Enqueue(() => LoadingStarted?.Invoke());
                    break;
                case "Page.loadEventFired":
                    mainThread.Enqueue(() => Loaded?.Invoke());
                    break;
                case "Page.frameNavigated":
                    if (p["frame"]["parentId"] == null) OnUrl((string)p["frame"]["url"]);
                    break;
                case "Target.targetInfoChanged":
                    OnTitle((string)p["targetInfo"]["title"]);
                    OnUrl((string)p["targetInfo"]["url"]);
                    break;
            }
        }

        // Receive-thread only; used to report each change once even when two CDP events carry it.
        string lastTitle, lastUrl;

        void OnTitle(string title)
        {
            if (title == null || title == lastTitle) return;
            lastTitle = title;
            mainThread.Enqueue(() => TitleChanged?.Invoke(title));
        }

        void OnUrl(string url)
        {
            if (url == null || url == lastUrl) return;
            lastUrl = url;
            mainThread.Enqueue(() => UrlChanged?.Invoke(url));
        }

        void OnClosed(Exception e)
        {
            connected = false;
            mainThread.Enqueue(() => Error?.Invoke("Connection to Remote Browser lost: " + e.Message));
        }

        void RequireConnected()
        {
            if (!connected) throw new InvalidOperationException("Not connected to a Remote Browser.");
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
                page.Closed += OnClosed;
                await page.ConnectAsync(new Uri((string)target["webSocketDebuggerUrl"])).ConfigureAwait(false);
                await page.SendAsync("Page.enable").ConfigureAwait(false);
                await page.SendAsync("Target.setDiscoverTargets", new JObject { ["discover"] = true }).ConfigureAwait(false);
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
                connected = true;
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

        public void Navigate(string url)
        {
            RequireConnected();
            _ = page.SendAsync("Page.navigate", new JObject { ["url"] = url });
        }

        public void Reload()
        {
            RequireConnected();
            _ = page.SendAsync("Page.reload");
        }

        public void Back() { RequireConnected(); _ = StepHistoryAsync(-1); }
        public void Forward() { RequireConnected(); _ = StepHistoryAsync(+1); }

        async Task StepHistoryAsync(int delta)
        {
            try
            {
                var history = await page.SendAsync("Page.getNavigationHistory").ConfigureAwait(false);
                var entries = (JArray)history["entries"];
                int target = (int)history["currentIndex"] + delta;
                if (target < 0 || target >= entries.Count) return;
                await page.SendAsync("Page.navigateToHistoryEntry", new JObject { ["entryId"] = (int)entries[target]["id"] }).ConfigureAwait(false);
            }
            catch (Exception) { /* connection gone */ }
        }
        public void PointerMove(Vector2 uv) => throw new NotImplementedException();
        public void PointerDown(Vector2 uv, PointerButton button) => throw new NotImplementedException();
        public void PointerUp(Vector2 uv, PointerButton button) => throw new NotImplementedException();
        public void Scroll(Vector2 uv, Vector2 delta) => throw new NotImplementedException();
        public void InsertText(string text) => throw new NotImplementedException();
        public void Key(BrowserKey key) => throw new NotImplementedException();
    }
}
