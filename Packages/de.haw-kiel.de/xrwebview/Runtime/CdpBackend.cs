using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using XRWebview.Cdp;

namespace XRWebview
{
    public sealed class BackendOptions
    {
        public int ViewportWidth = 1280;
        public int ViewportHeight = 720;
        public int JpegQuality = 90;
        /// <summary>Device pixel ratio passed to Chrome; CSS viewport is divided by this while screencast frames stay at Viewport pixels.</summary>
        public float DeviceScaleFactor = 1.5f;
        /// <summary>Pause between attempts to re-establish a lost connection.</summary>
        public int ReconnectIntervalMs = 3000;
    }

    public enum ConnectionState { Connecting, Connected, Lost }

    /// <summary>Timing of one decoded Frame. Seconds are on the <see cref="Stopwatch"/> clock.</summary>
    public readonly struct FrameTiming
    {
        public readonly double ReceivedAtSeconds;
        public readonly double DecodedAtSeconds;
        public readonly double DecodeMs;

        public FrameTiming(double receivedAtSeconds, double decodedAtSeconds, double decodeMs)
        {
            ReceivedAtSeconds = receivedAtSeconds;
            DecodedAtSeconds = decodedAtSeconds;
            DecodeMs = decodeMs;
        }
    }

    public sealed class CdpBackend : IBrowserBackend
    {
        public event Action LoadingStarted;
        public event Action Loaded;
        public event Action<string> TitleChanged;
        public event Action<string> UrlChanged;
        public event Action<string> Error;
        public event Action<HoverTarget> HoverTargetChanged;
        public event Action<bool> EditableFocusChanged;

        public event Action<ConnectionState> StateChanged;

        /// <summary>Raised from <see cref="Pump"/> after each Frame decode (only the newest pending Frame is decoded).</summary>
        public event Action<FrameTiming> FrameDecoded;

        /// <summary>Raised from <see cref="Pump"/> with the milliseconds between a Touch start and the next received Frame.</summary>
        public event Action<double> PointerToFrameLatency;

        /// <summary>
        /// Raised from <see cref="Pump"/> with the milliseconds between the oldest <see cref="TouchMove"/> that no Frame has answered yet
        /// and the end of the decode of the next Frame (the moment the changed page is on the texture).
        /// </summary>
        public event Action<double> MoveToFrameLatency;

        /// <summary>Raised from <see cref="Pump"/> with the milliseconds from receiving a Frame until Chrome replied to its acknowledgement.</summary>
        public event Action<double> FrameAcked;

        /// <summary>
        /// One line per received Frame, shown Frame and Touch event, with wall-clock (Unix epoch) seconds, so a log from the headset and
        /// the Remote Browser's Frame capture times can be compared. Raised on the main thread from <see cref="Pump"/> and the touch calls.
        /// Nothing is formatted while there is no subscriber.
        /// </summary>
        public event Action<string> Trace;

        /// <summary>Wall-clock seconds since the Unix epoch: the clock of the <see cref="Trace"/> lines.</summary>
        public static double EpochNow => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

        static string Seconds(double v) => v.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The clock of all Backend timings (<see cref="FrameTiming"/>, latency): <see cref="Stopwatch"/> seconds.</summary>
        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        readonly string endpoint;
        CdpClient page;

        /// <param name="endpoint">HTTP debug endpoint of the Remote Browser, e.g. http://127.0.0.1:9222</param>
        public CdpBackend(string endpoint, BackendOptions options = null)
        {
            this.endpoint = endpoint.TrimEnd('/');
            this.options = options ?? new BackendOptions();
            deviceScaleFactor = this.options.DeviceScaleFactor > 0f ? this.options.DeviceScaleFactor : 1f;
            viewportWidth = this.options.ViewportWidth;
            viewportHeight = this.options.ViewportHeight;
            Texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        }

        readonly BackendOptions options;
        readonly float deviceScaleFactor;
        // The requested Viewport: the single source of truth, re-applied on every (re)connect.
        volatile int viewportWidth, viewportHeight;

        int CssSize(int physical) => Math.Max(1, Mathf.RoundToInt(physical / deviceScaleFactor));
        readonly SemaphoreSlim viewportLock = new SemaphoreSlim(1, 1);
        readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        sealed class PendingFrame { public byte[] Data; public double ReceivedAt; public double MovedAt = double.NaN; public int Seq; }
        PendingFrame newestFrame; // only the newest undecoded frame is kept, so memory stays bounded even if Pump is not called

        public Texture2D Texture { get; }
        public bool IsTextureTopDown => false;

        public bool IsConnected => connected;
        volatile bool connected;

        public ConnectionState State { get; private set; } = ConnectionState.Connecting;

        public bool IsLoading { get; private set; }

        public bool CanGoBack { get; private set; }
        public bool CanGoForward { get; private set; }
        public event Action NavigationChanged;

        void SetState(ConnectionState state)
        {
            mainThread.Enqueue(() =>
            {
                if (state != ConnectionState.Connected) IsLoading = false;
                if (State == state) return;
                State = state;
                if (state == ConnectionState.Lost) HoverTargetChanged?.Invoke(HoverTarget.None); // the Pointer's old Hover target is stale
                StateChanged?.Invoke(state);
            });
        }

        /// <summary>Main-thread tick: decodes only the newest pending Frame into <see cref="Texture"/>.</summary>
        public void Pump()
        {
            while (mainThread.TryDequeue(out var action)) action();
            var newest = Interlocked.Exchange(ref newestFrame, null);
            if (newest != null)
            {
                double start = Now;
                Texture.LoadImage(newest.Data);
                double end = Now;
                Trace?.Invoke($"shown seq={newest.Seq} at={Seconds(EpochNow)}");
                FrameDecoded?.Invoke(new FrameTiming(newest.ReceivedAt, end, (end - start) * 1000.0));
                if (!double.IsNaN(newest.MovedAt)) MoveToFrameLatency?.Invoke((end - newest.MovedAt) * 1000.0);
            }
        }

        // Time of the latest Touch start that no Frame has answered yet (NaN: none). Written on the main thread, consumed on the receive thread.
        double touchDownAt = double.NaN;
        // Time of the oldest TouchMove that no Frame has answered yet (NaN: none). Written on the main thread, consumed on the receive thread.
        double touchMoveAt = double.NaN;
        int frameSeq;

        void OnEvent(string method, JObject p)
        {
            switch (method)
            {
                case "Page.screencastFrame":
                    var data = Convert.FromBase64String((string)p["data"]);
                    double receivedAt = Now;
                    int seq = Interlocked.Increment(ref frameSeq);
                    if (Trace != null)
                    {
                        var meta = p["metadata"];
                        string line = $"frame seq={seq} chrome={Seconds((double?)meta?["timestamp"] ?? double.NaN)} recv={Seconds(EpochNow)} " +
                                      $"bytes={data.Length} scrollY={((double?)meta?["scrollOffsetY"] ?? double.NaN).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                        mainThread.Enqueue(() => Trace?.Invoke(line));
                    }
                    // A superseded undecoded Frame hands its older unanswered move on: the move is answered when a Frame is shown.
                    var frame = new PendingFrame { Data = data, ReceivedAt = receivedAt, MovedAt = Interlocked.Exchange(ref touchMoveAt, double.NaN), Seq = seq };
                    while (true)
                    {
                        var old = newestFrame;
                        if (old != null && !double.IsNaN(old.MovedAt)) frame.MovedAt = old.MovedAt;
                        if (ReferenceEquals(Interlocked.CompareExchange(ref newestFrame, frame, old), old)) break;
                    }
                    double downAt = Interlocked.Exchange(ref touchDownAt, double.NaN);
                    if (!double.IsNaN(downAt))
                    {
                        double ms = (receivedAt - downAt) * 1000.0;
                        mainThread.Enqueue(() => PointerToFrameLatency?.Invoke(ms));
                    }
                    _ = AckAsync(page, (int)p["sessionId"], receivedAt);
                    break;
                case "Runtime.bindingCalled":
                    if ((string)p["name"] == HoverHighlight.BindingName) OnPageReport((string)p["payload"]);
                    break;
                case "Page.frameStartedLoading":
                    // Sub-frames (ads, iframes) start loading too, but only the main frame's load event is reported.
                    var loadingFrame = (string)p["frameId"];
                    if (mainFrameId != null && loadingFrame != mainFrameId) break;
                    mainThread.Enqueue(() => { IsLoading = true; LoadingStarted?.Invoke(); });
                    break;
                case "Page.frameStoppedLoading":
                    // History and same-document navigations may send no load event; the main frame stopping is the end of loading too.
                    if (mainFrameId != null && (string)p["frameId"] != mainFrameId) break;
                    mainThread.Enqueue(() => IsLoading = false);
                    break;
                case "Page.loadEventFired":
                    mainThread.Enqueue(() => { IsLoading = false; Loaded?.Invoke(); });
                    break;
                case "Page.frameNavigated":
                    if (p["frame"]["parentId"] == null)
                    {
                        mainFrameId = (string)p["frame"]["id"] ?? mainFrameId;
                        OnUrl((string)p["frame"]["url"]);
                        _ = RefreshHistoryAsync();
                    }
                    break;
                case "Page.navigatedWithinDocument":
                    if (mainFrameId == null || (string)p["frameId"] == mainFrameId) _ = RefreshHistoryAsync();
                    break;
                case "Target.targetInfoChanged":
                    OnTitle((string)p["targetInfo"]["title"]);
                    OnUrl((string)p["targetInfo"]["url"]);
                    break;
            }
        }

        void OnPageReport(string payload)
        {
            JObject report;
            try { report = JObject.Parse(payload ?? ""); }
            catch (Exception) { return; } // the page script is ours, but any page can call the binding
            switch ((string)report["type"])
            {
                case "hover":
                    HoverKind kind;
                    switch ((string)report["kind"])
                    {
                        case "clickable": kind = HoverKind.Clickable; break;
                        case "textField": kind = HoverKind.TextField; break;
                        default: kind = HoverKind.None; break;
                    }
                    var target = new HoverTarget(kind, HoverTarget.SanitizeLink((string)report["link"]));
                    mainThread.Enqueue(() => HoverTargetChanged?.Invoke(target));
                    break;
                case "focus":
                    bool editable = (bool?)report["editable"] ?? false;
                    mainThread.Enqueue(() => EditableFocusChanged?.Invoke(editable));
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
            bool wasConnected = connected;
            connected = false;
            if (!wasConnected || disposed) return; // a failed reconnect attempt, or a connect that never completed
            SetState(ConnectionState.Lost);
            mainThread.Enqueue(() => Error?.Invoke("Connection to Remote Browser lost: " + e.Message));
            _ = ReconnectAsync();
        }

        // Retries every ReconnectIntervalMs until connected or disposed.
        async Task ReconnectAsync()
        {
            while (!disposed)
            {
                await Task.Delay(options.ReconnectIntervalMs).ConfigureAwait(false);
                if (disposed) return;
                try
                {
                    page?.Dispose();
                    await ConnectAsync().ConfigureAwait(false);
                    // A restarted Chrome shows a blank page; bring back what the user was looking at.
                    if (connected && connectedTargetUrl == "about:blank" && !string.IsNullOrEmpty(lastUrl) && lastUrl != "about:blank")
                        Navigate(lastUrl);
                    if (connected) return;
                }
                catch (Exception) { /* Remote Browser still unreachable; try again */ }
            }
        }

        // Written on the connecting thread, read on the receive thread.
        volatile string connectedTargetUrl;
        // Frame id of the page's main frame; null while unknown (then every frame's loading start counts).
        volatile string mainFrameId;

        void RequireConnected()
        {
            if (!connected) throw new InvalidOperationException("Not connected to a Remote Browser.");
        }

        // Observes a command's outcome: CDP error replies and failed sends raise Error. Connection loss is reported once via OnClosed.
        async Task Observe(Task<JObject> send)
        {
            try
            {
                var result = await send.ConfigureAwait(false);
                string errorText = (string)result["errorText"]; // Page.navigate reports failures in its result
                if (errorText != null) Fail(errorText);
            }
            catch (Exception e) { ReportFailure(e); }
        }

        void ReportFailure(Exception e)
        {
            if (!page.Ended) Fail(e.Message);
        }

        void Fail(string message) => mainThread.Enqueue(() => Error?.Invoke("Remote Browser command failed: " + message));

        async Task AckAsync(CdpClient client, int sessionId, double receivedAt)
        {
            try
            {
                await client.SendAsync("Page.screencastFrameAck", new JObject { ["sessionId"] = sessionId }).ConfigureAwait(false);
                double ms = (Now - receivedAt) * 1000.0;
                mainThread.Enqueue(() => FrameAcked?.Invoke(ms));
            }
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
                connectedTargetUrl = (string)target["url"];
                page = new CdpClient();
                page.EventReceived += OnEvent;
                page.Closed += OnClosed;
                page.EventHandlerFailed += e => mainThread.Enqueue(() => Error?.Invoke("Handling a Remote Browser event failed: " + e.Message));
                await page.ConnectAsync(new Uri((string)target["webSocketDebuggerUrl"])).ConfigureAwait(false);
                await page.SendAsync("Page.enable").ConfigureAwait(false);
                await page.SendAsync("Runtime.enable").ConfigureAwait(false); // bindingCalled needs the Runtime domain
                await page.SendAsync("Runtime.addBinding", new JObject { ["name"] = HoverHighlight.BindingName }).ConfigureAwait(false);
                await page.SendAsync("Page.addScriptToEvaluateOnNewDocument", new JObject { ["source"] = HoverHighlight.Script }).ConfigureAwait(false);
                // On a reconnect the script is already in the page: the call re-reports what is under the Pointer.
                await page.SendAsync("Runtime.evaluate", new JObject { ["expression"] = HoverHighlight.Script + HoverHighlight.RehoverCall }).ConfigureAwait(false);
                var frameTree = await page.SendAsync("Page.getFrameTree").ConfigureAwait(false);
                mainFrameId = (string)frameTree["frameTree"]?["frame"]?["id"];
                await page.SendAsync("Target.setDiscoverTargets", new JObject { ["discover"] = true }).ConfigureAwait(false);
                await ApplyViewportAsync(page, restartScreencast: false).ConfigureAwait(false);
                if (disposed) { page.Dispose(); return; } // disposed while connecting
                connected = true;
                SetState(ConnectionState.Connected);
            }
        }

        /// <summary>
        /// Requests a new Viewport: Chrome lays the page out at this size and the screencast restarts at it (the Frames, and the Texture
        /// they are decoded into, follow). While not connected the size is applied on the next (re)connect.
        /// </summary>
        public void SetViewport(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "The Viewport must be at least 1x1.");
            viewportWidth = width;
            viewportHeight = height;
            var client = page;
            if (connected && client != null) _ = Observe(ApplyViewportAsync(client, restartScreencast: true));
        }

        // Sends the requested Viewport; repeats while it changed meanwhile. The screencast (re)starts at the applied size.
        async Task<JObject> ApplyViewportAsync(CdpClient client, bool restartScreencast)
        {
            await viewportLock.WaitAsync().ConfigureAwait(false);
            try
            {
                int w, h;
                do
                {
                    w = viewportWidth;
                    h = viewportHeight;
                    await client.SendAsync("Emulation.setDeviceMetricsOverride", new JObject
                    {
                        ["width"] = CssSize(w),
                        ["height"] = CssSize(h),
                        ["deviceScaleFactor"] = deviceScaleFactor,
                        ["mobile"] = false,
                    }).ConfigureAwait(false);
                    if (restartScreencast) await client.SendAsync("Page.stopScreencast").ConfigureAwait(false);
                    await client.SendAsync("Page.startScreencast", new JObject
                    {
                        ["format"] = "jpeg",
                        ["quality"] = options.JpegQuality,
                        ["everyNthFrame"] = 1,
                        ["maxWidth"] = w,
                        ["maxHeight"] = h,
                    }).ConfigureAwait(false);
                    restartScreencast = true;
                } while (w != viewportWidth || h != viewportHeight);
                return new JObject();
            }
            finally { viewportLock.Release(); }
        }

        async Task<JObject> FirstPage(HttpClient http) =>
            (await ListTargets(http).ConfigureAwait(false)).FirstOrDefault(t => (string)t["type"] == "page");

        async Task<JObject[]> ListTargets(HttpClient http) =>
            JArray.Parse(await http.GetStringAsync(endpoint + "/json").ConfigureAwait(false)).Cast<JObject>().ToArray();

        volatile bool disposed;

        public void Dispose()
        {
            disposed = true;
            connected = false;
            page?.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Texture);
            else UnityEngine.Object.DestroyImmediate(Texture);
        }

        public void Navigate(string url)
        {
            RequireConnected();
            _ = Observe(page.SendAsync("Page.navigate", new JObject { ["url"] = url }));
        }

        public void Reload()
        {
            RequireConnected();
            _ = Observe(page.SendAsync("Page.reload"));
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
            catch (Exception e) { ReportFailure(e); }
        }

        // Reads the page's history to update CanGoBack and CanGoForward after a navigation.
        async Task RefreshHistoryAsync()
        {
            try
            {
                var history = await page.SendAsync("Page.getNavigationHistory").ConfigureAwait(false);
                int? index = (int?)history["currentIndex"];
                if (index == null || !(history["entries"] is JArray entries)) return;
                bool back = index > 0, forward = index < entries.Count - 1;
                mainThread.Enqueue(() =>
                {
                    if (CanGoBack == back && CanGoForward == forward) return;
                    CanGoBack = back;
                    CanGoForward = forward;
                    NavigationChanged?.Invoke();
                });
            }
            catch (Exception e) { ReportFailure(e); }
        }

        double CssX(float u) => u * CssSize(viewportWidth);
        double CssY(float v) => (1 - v) * CssSize(viewportHeight);

        JObject MouseEvent(string type, Vector2 uv) => new JObject
        {
            ["type"] = type,
            ["x"] = CssX(uv.x),
            ["y"] = CssY(uv.y),
        };

        public void PointerMove(Vector2 uv)
        {
            RequireConnected();
            var e = MouseEvent("mouseMoved", uv);
            e["buttons"] = 0;
            e["button"] = "none";
            _ = Observe(page.SendAsync("Input.dispatchMouseEvent", e));
        }

        // Touch emulation stays off (ADR 0003): raw touch events scroll, tap and fling without changing what the page reports about itself.
        public void TouchDown(Vector2 uv)
        {
            RequireConnected();
            Interlocked.Exchange(ref touchDownAt, Now);
            SendTouch("touchStart", uv);
        }

        public void TouchMove(Vector2 uv)
        {
            Interlocked.CompareExchange(ref touchMoveAt, Now, double.NaN);
            SendTouch("touchMove", uv);
        }

        public void TouchUp(Vector2 uv) => SendTouch("touchEnd", uv);

        void SendTouch(string type, Vector2 uv)
        {
            RequireConnected();
            Trace?.Invoke($"touch type={type} sent={Seconds(EpochNow)}");
            var points = new JArray();
            if (type != "touchEnd")
                points.Add(new JObject { ["x"] = CssX(uv.x), ["y"] = CssY(uv.y), ["id"] = 0 });
            var e = new JObject { ["type"] = type, ["touchPoints"] = points };
            _ = Observe(page.SendAsync("Input.dispatchTouchEvent", e));
        }

        /// <summary>Wheel delta in page pixels; positive y scrolls the page down (CDP convention).</summary>
        public void Scroll(Vector2 uv, Vector2 delta)
        {
            RequireConnected();
            var e = MouseEvent("mouseWheel", uv);
            e["deltaX"] = delta.x;
            e["deltaY"] = delta.y;
            _ = Observe(page.SendAsync("Input.dispatchMouseEvent", e));
        }
        public void InsertText(string text)
        {
            RequireConnected();
            _ = Observe(page.SendAsync("Input.insertText", new JObject { ["text"] = text }));
        }
        public void Key(BrowserKey key)
        {
            RequireConnected();
            string name; int vk; string text = null;
            switch (key)
            {
                case BrowserKey.Enter: name = "Enter"; vk = 13; text = "\r"; break;
                case BrowserKey.Backspace: name = "Backspace"; vk = 8; break;
                case BrowserKey.Tab: name = "Tab"; vk = 9; break;
                default: throw new ArgumentOutOfRangeException(nameof(key));
            }
            JObject KeyEvent(string type) => new JObject
            {
                ["type"] = type,
                ["key"] = name,
                ["code"] = name,
                ["windowsVirtualKeyCode"] = vk,
            };
            // keyDown with text makes Chrome also generate the character (Enter); rawKeyDown only triggers the key action.
            var down = KeyEvent(text != null ? "keyDown" : "rawKeyDown");
            if (text != null) down["text"] = text;
            _ = SendKeyAsync(down, KeyEvent("keyUp"));
        }

        public async Task<JToken> EvaluateAsync(string js)
        {
            if (!connected) return null;
            try
            {
                var reply = await page.SendAsync("Runtime.evaluate", new JObject { ["expression"] = js, ["returnByValue"] = true }).ConfigureAwait(false);
                return reply["exceptionDetails"] == null ? reply["result"]?["value"] : null;
            }
            catch (Exception) { return null; } // connection gone, or the page navigated away
        }

        // Sequential so Chrome sees keyDown before keyUp.
        async Task SendKeyAsync(JObject down, JObject up)
        {
            try
            {
                await page.SendAsync("Input.dispatchKeyEvent", down).ConfigureAwait(false);
                await page.SendAsync("Input.dispatchKeyEvent", up).ConfigureAwait(false);
            }
            catch (Exception e) { ReportFailure(e); }
        }
    }
}
