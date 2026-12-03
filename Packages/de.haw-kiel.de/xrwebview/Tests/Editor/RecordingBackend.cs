#pragma warning disable CS0067 // events of the interface that the tests never raise
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XRWebview.Tests
{
    /// <summary>An <see cref="IBrowserBackend"/> that records the input commands it receives as text lines.</summary>
    public sealed class RecordingBackend : IBrowserBackend
    {
        public readonly List<string> Calls = new List<string>();

        public Texture2D Texture { get; set; }
        public bool IsTextureTopDown { get; set; }
        public bool IsConnected { get; set; } = true;
        public ConnectionState State { get; set; } = ConnectionState.Connected;
        public bool IsLoading { get; set; }
        public bool CanGoBack { get; set; }
        public bool CanGoForward { get; set; }
        public event Action NavigationChanged;
        public event Action<ConnectionState> StateChanged;
        public event Action LoadingStarted;
        public event Action Loaded;
        public event Action<string> TitleChanged;
        public event Action<string> UrlChanged;
        public event Action<string> Error;
        public event Action<HoverTarget> HoverTargetChanged;
        public event Action<bool> EditableFocusChanged;

        public void SetViewport(int width, int height) => Calls.Add($"viewport {width}x{height}");
        public void Navigate(string url) { }
        public void Reload() => Calls.Add("reload");
        public void Back() => Calls.Add("back");
        public void Forward() => Calls.Add("forward");
        public void RaiseUrl(string url) => UrlChanged?.Invoke(url);
        public void RaiseLoaded() => Loaded?.Invoke();
        public void PointerMove(Vector2 uv) => Calls.Add($"move {uv.x:0.##},{uv.y:0.##}");
        public void TouchDown(Vector2 uv) => Calls.Add($"down {uv.x:0.##},{uv.y:0.##}");
        public void TouchMove(Vector2 uv) => Calls.Add($"touchmove {uv.x:0.##},{uv.y:0.##}");
        public void TouchUp(Vector2 uv) => Calls.Add($"up {uv.x:0.##},{uv.y:0.##}");
        public void Scroll(Vector2 uv, Vector2 delta) => Calls.Add($"scroll {uv.x:0.##},{uv.y:0.##} {delta.x + 0f:0.##},{delta.y + 0f:0.##}");
        public void InsertText(string text) { }
        public void Key(BrowserKey key) { }
        public Task<JToken> EvaluateAsync(string js) => Task.FromResult<JToken>(null);
        public void Pump() { }
        public void Dispose() { }
    }
}
