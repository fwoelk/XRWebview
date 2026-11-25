using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XRWebview.Tests
{
    /// <summary>Fake Remote Browser: serves /json, /json/version and CDP WebSocket endpoints on 127.0.0.1.</summary>
    public sealed class FakeCdpServer : IDisposable
    {
        public sealed class Received
        {
            public string Path;
            public string Method;
            public JObject Params;
        }

        TcpListener listener;
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly object gate = new object();
        readonly List<JObject> targets = new List<JObject>();
        readonly List<Received> received = new List<Received>();
        readonly List<WebSocket> sockets = new List<WebSocket>();
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        WebSocket pageSocket;
        readonly Dictionary<string, JObject> replies = new Dictionary<string, JObject>();
        readonly Dictionary<string, string> errorReplies = new Dictionary<string, string>();
        TaskCompletionSource<bool> connectGate;
        int createdCount;

        public string Endpoint { get; }

        /// <summary>A small JPEG as base64, the payload of a <c>Page.screencastFrame</c> event.</summary>
        public static string Jpeg(int width, int height)
        {
            var t = new Texture2D(width, height);
            try { return Convert.ToBase64String(t.EncodeToJPG()); }
            finally { UnityEngine.Object.DestroyImmediate(t); }
        }

        public FakeCdpServer(params string[] targetTypes)
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            for (int i = 0; i < targetTypes.Length; i++) AddTarget($"{targetTypes[i]}-{i}", targetTypes[i]);
            _ = Task.Run(AcceptLoop);
        }

        public void Dispose()
        {
            ReleaseConnect();
            cts.Cancel();
            lock (gate) foreach (var s in sockets) s.Abort();
            listener.Stop();
        }

        /// <summary>Holds incoming HTTP requests until <see cref="ReleaseConnect"/> is called, so tests can observe the Connecting state.</summary>
        public void HoldConnect() { lock (gate) connectGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); }

        public void ReleaseConnect()
        {
            TaskCompletionSource<bool> tcs;
            lock (gate) { tcs = connectGate; connectGate = null; }
            tcs?.TrySetResult(true);
        }

        /// <summary>Makes the fake answer <paramref name="method"/> with this result instead of an empty one.</summary>
        public void SetReply(string method, JObject result) { lock (gate) replies[method] = result; }

        /// <summary>Makes the fake answer <paramref name="method"/> with a CDP error reply carrying this message.</summary>
        public void SetErrorReply(string method, string message) { lock (gate) errorReplies[method] = message; }

        /// <summary>Simulates Chrome dying: abruptly closes every open WebSocket.</summary>
        public void DropConnections()
        {
            lock (gate) foreach (var s in sockets) s.Abort();
        }

        public List<Received> Messages { get { lock (gate) return received.ToList(); } }

        public List<Received> MessagesOf(string method) => Messages.Where(m => m.Method == method).ToList();

        public Received WaitForMessage(string method, int timeoutMs = 5000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                var m = Messages.FirstOrDefault(x => x.Method == method);
                if (m != null) return m;
                Thread.Sleep(10);
            }
            throw new TimeoutException($"No '{method}' received. Got: {string.Join(", ", Messages.Select(x => x.Method))}");
        }

        /// <summary>Sends an unsolicited CDP event on the most recently connected page socket.</summary>
        public void EmitEvent(string method, JObject parameters)
        {
            WebSocket ws;
            lock (gate) ws = pageSocket;
            Send(ws, new JObject { ["method"] = method, ["params"] = parameters }.ToString()).Wait(5000);
        }

        async Task Send(WebSocket ws, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await sendLock.WaitAsync().ConfigureAwait(false);
            try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token).ConfigureAwait(false); }
            finally { sendLock.Release(); }
        }

        public void WaitForCount(string method, int count, int timeoutMs = 5000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (MessagesOf(method).Count < count)
            {
                if (DateTime.UtcNow > end) throw new TimeoutException($"Expected {count} '{method}', got {MessagesOf(method).Count}");
                Thread.Sleep(10);
            }
        }

        public string PageWebSocketPath(string targetId) => "/devtools/page/" + targetId;

        void AddTarget(string id, string type)
        {
            lock (gate)
                targets.Add(new JObject
                {
                    ["id"] = id,
                    ["type"] = type,
                    ["url"] = "about:blank",
                    ["webSocketDebuggerUrl"] = $"ws://{Endpoint.Substring("http://".Length)}/devtools/{(type == "page" ? "page" : "other")}/{id}",
                });
        }

        async Task AcceptLoop()
        {
            while (!cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch { return; }
                _ = Task.Run(() => Handle(client));
            }
        }

        // Minimal HTTP/1.1 handling (Mono's HttpListener has no WebSocket support).
        async Task Handle(TcpClient client)
        {
            try
            {
                using (client)
                {
                    var stream = client.GetStream();
                    var header = new StringBuilder();
                    var one = new byte[1];
                    while (!header.ToString().EndsWith("\r\n\r\n"))
                    {
                        if (await stream.ReadAsync(one, 0, 1, cts.Token).ConfigureAwait(false) == 0) return;
                        header.Append((char)one[0]);
                    }
                    var lines = header.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                    string path = lines[0].Split(' ')[1];
                    var key = lines.Skip(1).Select(l => l.Split(new[] { ": " }, 2, StringSplitOptions.None))
                        .FirstOrDefault(p => p[0].Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))?[1];

                    if (key != null)
                    {
                        string accept = Convert.ToBase64String(SHA1.Create().ComputeHash(
                            Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                        await WriteRaw(stream, "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
                        var ws = WebSocket.CreateFromStream(stream, true, null, TimeSpan.FromSeconds(30));
                        lock (gate) { sockets.Add(ws); if (path.StartsWith("/devtools/page/")) pageSocket = ws; }
                        await Serve(ws, path).ConfigureAwait(false);
                        return;
                    }

                    Task wait;
                    lock (gate) wait = connectGate?.Task;
                    if (wait != null) await wait.ConfigureAwait(false);

                    JToken body = null;
                    lock (gate)
                    {
                        if (path == "/json/version")
                            body = new JObject { ["webSocketDebuggerUrl"] = $"ws://{Endpoint.Substring("http://".Length)}/devtools/browser/fake" };
                        else if (path == "/json" || path == "/json/list")
                            body = new JArray(targets.Select(t => t.DeepClone()));
                    }
                    if (body == null) { await WriteRaw(stream, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); return; }
                    string json = body.ToString();
                    await WriteRaw(stream, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "
                        + Encoding.UTF8.GetByteCount(json) + "\r\n\r\n" + json);
                }
            }
            catch (Exception e) { if (!cts.IsCancellationRequested) UnityEngine.Debug.LogWarning("FakeCdpServer: " + e); }
        }

        static async Task WriteRaw(Stream s, string text)
        {
            var b = Encoding.UTF8.GetBytes(text);
            await s.WriteAsync(b, 0, b.Length).ConfigureAwait(false);
        }

        async Task Serve(WebSocket ws, string path)
        {
            var buf = new byte[64 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open && !cts.IsCancellationRequested)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) return;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    } while (!r.EndOfMessage);

                    var msg = JObject.Parse(sb.ToString());
                    string method = (string)msg["method"];
                    lock (gate) received.Add(new Received { Path = path, Method = method, Params = msg["params"] as JObject ?? new JObject() });

                    var result = new JObject();
                    if (method == "Target.createTarget")
                    {
                        string id = "created-" + (++createdCount);
                        AddTarget(id, "page");
                        result["targetId"] = id;
                    }
                    lock (gate) if (replies.TryGetValue(method, out var custom)) result = (JObject)custom.DeepClone();
                    string error;
                    lock (gate) errorReplies.TryGetValue(method, out error);
                    var reply = error != null
                        ? new JObject { ["id"] = msg["id"], ["error"] = new JObject { ["code"] = -32000, ["message"] = error } }
                        : new JObject { ["id"] = msg["id"], ["result"] = result };
                    await Send(ws, reply.ToString()).ConfigureAwait(false);
                }
            }
            catch (WebSocketException) { /* client dropped */ }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }
    }
}
