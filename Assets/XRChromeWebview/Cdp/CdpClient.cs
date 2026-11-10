using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace XRChromeWebview.Cdp
{
    public sealed class CdpException : Exception
    {
        public CdpException(string message) : base(message) { }
    }

    /// <summary>CDP over one WebSocket: id-tagged requests matched to replies by a background receive loop.</summary>
    public sealed class CdpClient : IDisposable
    {
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly ConcurrentDictionary<int, TaskCompletionSource<JObject>> pending =
            new ConcurrentDictionary<int, TaskCompletionSource<JObject>>();
        int nextId;
        volatile bool ended;

        /// <summary>True once the connection is gone (lost or disposed); new requests then fail immediately.</summary>
        public bool Ended => ended;

        /// <summary>CDP events (messages without an id). Raised on the receive thread.</summary>
        public event Action<string, JObject> EventReceived;

        /// <summary>Raised once on the receive thread when the connection ends unexpectedly (not via Dispose).</summary>
        public event Action<Exception> Closed;

        /// <summary>Raised on the receive thread when an <see cref="EventReceived"/> subscriber throws; the connection stays up.</summary>
        public event Action<Exception> EventHandlerFailed;

        public async Task ConnectAsync(Uri url)
        {
            await socket.ConnectAsync(url, cts.Token).ConfigureAwait(false);
            _ = Task.Run(ReceiveLoop);
        }

        public async Task<JObject> SendAsync(string method, JObject parameters = null)
        {
            int id = Interlocked.Increment(ref nextId);
            var tcs = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = tcs;
            // The receive loop sets 'ended' before draining 'pending', so either it fails this entry or we see the flag here.
            if (ended)
            {
                pending.TryRemove(id, out _);
                throw new CdpException("Connection closed");
            }
            var json = new JObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JObject() }.ToString(Newtonsoft.Json.Formatting.None);
            var bytes = Encoding.UTF8.GetBytes(json);
            try
            {
                await sendLock.WaitAsync(cts.Token).ConfigureAwait(false);
                try { await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token).ConfigureAwait(false); }
                finally { sendLock.Release(); }
            }
            catch (Exception)
            {
                pending.TryRemove(id, out _);
                throw;
            }
            return await tcs.Task.ConfigureAwait(false);
        }

        async Task ReceiveLoop()
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    var ms = new MemoryStream();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) throw new CdpException("Connection closed");
                        ms.Write(buffer, 0, r.Count);
                    } while (!r.EndOfMessage);

                    var msg = JObject.Parse(Encoding.UTF8.GetString(ms.ToArray()));
                    if (msg["id"] == null && msg["method"] != null)
                    {
                        try { EventReceived?.Invoke((string)msg["method"], (msg["params"] as JObject) ?? new JObject()); }
                        catch (Exception e) { EventHandlerFailed?.Invoke(e); }
                        continue;
                    }
                    if (msg["id"] != null && pending.TryRemove((int)msg["id"], out var tcs))
                    {
                        if (msg["error"] != null) tcs.TrySetException(new CdpException((string)msg["error"]["message"]));
                        else tcs.TrySetResult((msg["result"] as JObject) ?? new JObject());
                    }
                }
            }
            catch (Exception e)
            {
                ended = true;
                foreach (var kv in pending)
                    if (pending.TryRemove(kv.Key, out var tcs)) tcs.TrySetException(e);
                if (!cts.IsCancellationRequested) Closed?.Invoke(e);
            }
        }

        public void Dispose()
        {
            ended = true;
            cts.Cancel();
            socket.Dispose();
        }
    }
}
