using System;
using System.Collections.Generic;
using OpenWebViewKit;
using UnityEngine;

namespace XRWebview.Tests
{
    internal sealed class FakeHeadsetWebView : IHeadsetWebView
    {
        public readonly List<string> Calls = new List<string>();
        public Texture Texture { get; set; }
        public bool IsReady { get; set; }
        public bool Disposed { get; private set; }

        public event Action<string> OnPageStarted;
        public event Action OnPageLoaded;
        public event Action<string> OnUrlChanged;
        public event Action<string> OnTitleChanged;
        public event Action<bool, bool> OnNavStateChanged;
        public event Action<string> OnError;
        public event Action<bool> OnInputFocusChanged;
        public event Action<WebHoverKind, string> OnHoverChanged;

        public void SetResolution(int width, int height, int dpi) => Calls.Add($"resolution {width}x{height}@{dpi}");
        public void LoadUrl(string url) => Calls.Add($"load {url}");
        public void Reload() => Calls.Add("reload");
        public void Back() => Calls.Add("back");
        public void Forward() => Calls.Add("forward");
        public void PointerDown(Vector2 uv) => Calls.Add($"down {uv.x:0.##},{uv.y:0.##}");
        public void PointerMove(Vector2 uv) => Calls.Add($"move {uv.x:0.##},{uv.y:0.##}");
        public void PointerUp(Vector2 uv) => Calls.Add($"up {uv.x:0.##},{uv.y:0.##}");
        public void Hover(Vector2 uv) => Calls.Add($"hover {uv.x:0.##},{uv.y:0.##}");
        public void HoverExit(Vector2 uv) => Calls.Add($"hoverExit {uv.x:0.##},{uv.y:0.##}");
        public void Scroll(Vector2 delta, Vector2 atUv) => Calls.Add($"scroll delta={delta.x:0.##},{delta.y:0.##} at={atUv.x:0.##},{atUv.y:0.##}");
        public void SendText(string text) => Calls.Add($"text {text}");
        public void SendKey(int androidKeyCode) => Calls.Add($"key {androidKeyCode}");
        public void Dispose() => Disposed = true;

        /// <summary>The callbacks of the scripts that were not answered yet, oldest first.</summary>
        public readonly Queue<Action<string>> PendingScripts = new Queue<Action<string>>();

        public void ExecuteJavaScript(string js, Action<string> onResult)
        {
            Calls.Add("js");
            PendingScripts.Enqueue(onResult);
        }

        public void RaisePageStarted(string url) => OnPageStarted?.Invoke(url);
        public void RaisePageLoaded() => OnPageLoaded?.Invoke();
        public void RaiseUrlChanged(string url) => OnUrlChanged?.Invoke(url);
        public void RaiseTitleChanged(string title) => OnTitleChanged?.Invoke(title);
        public void RaiseNavStateChanged(bool back, bool forward) => OnNavStateChanged?.Invoke(back, forward);
        public void RaiseError(string message) => OnError?.Invoke(message);
        public void RaiseInputFocusChanged(bool focused) => OnInputFocusChanged?.Invoke(focused);
        public void RaiseHoverChanged(WebHoverKind kind, string url) => OnHoverChanged?.Invoke(kind, url);
    }
}
