using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace XRWebview
{
    public enum BrowserKey { Enter, Backspace, Tab }

    /// <summary>Drives a Remote Browser on behalf of a Panel. Pointer positions are Panel texture coordinates.</summary>
    public interface IBrowserBackend : IDisposable
    {
        Texture2D Texture { get; }

        /// <summary>True when <see cref="Texture"/> has row 0 at the top (e.g. Android WebView buffers) and must be flipped vertically for upright display.</summary>
        bool IsTextureTopDown { get; }

        /// <summary>False once the connection to the Remote Browser is lost. There is no automatic reconnect; commands then throw <see cref="InvalidOperationException"/>.</summary>
        bool IsConnected { get; }

        /// <summary>Connecting until the first connect, Lost after a drop until the automatic reconnect succeeds. Updated when the Backend is pumped.</summary>
        ConnectionState State { get; }

        /// <summary>True from the start of a page load until its load event. Updated when the Backend is pumped.</summary>
        bool IsLoading { get; }

        /// <summary>Raised when <see cref="State"/> changes.</summary>
        event Action<ConnectionState> StateChanged;

        /// <summary>The page has an earlier history entry. Updated when the Backend is pumped, after each navigation.</summary>
        bool CanGoBack { get; }

        /// <summary>The page has a later history entry. Updated when the Backend is pumped, after each navigation.</summary>
        bool CanGoForward { get; }

        /// <summary>Raised when <see cref="CanGoBack"/> or <see cref="CanGoForward"/> changes.</summary>
        event Action NavigationChanged;

        event Action LoadingStarted;
        event Action Loaded;
        event Action<string> TitleChanged;
        event Action<string> UrlChanged;
        event Action<string> Error;

        /// <summary>What the page reports under the Pointer; raised only when it changes.</summary>
        event Action<HoverTarget> HoverTargetChanged;

        /// <summary>The page reports an editable element gaining (true) or losing (false) focus.</summary>
        event Action<bool> EditableFocusChanged;

        /// <summary>Requests a new Viewport in page pixels: the page is laid out at this size and the Frames (and the Texture) follow. Kept across reconnects.</summary>
        void SetViewport(int width, int height);

        void Navigate(string url);
        void Reload();
        void Back();
        void Forward();
        /// <summary>Moves the page's mouse pointer (hover only; presses are Touches).</summary>
        void PointerMove(Vector2 uv);

        /// <summary>A Touch begins at <paramref name="uv"/>. Touch events carry no timestamp: Chrome stamps them on arrival (a stamp from this device's clock, which differs from the Remote Browser's, makes Chrome hold the input back, #36).</summary>
        void TouchDown(Vector2 uv);
        void TouchMove(Vector2 uv);
        void TouchUp(Vector2 uv);
        void Scroll(Vector2 uv, Vector2 delta);
        void InsertText(string text);
        void Key(BrowserKey key);

        /// <summary>
        /// Runs <paramref name="js"/> in the page, in call order, and returns its JSON value. Null when there is no answer: not connected, the
        /// Backend is disposed, the page navigates away or the script throws. Never throws, but a page that hangs may leave it pending.
        /// </summary>
        Task<JToken> EvaluateAsync(string js);

        /// <summary>Main-thread tick: dispatches queued events, updates readiness and refreshes <see cref="Texture"/>.</summary>
        void Pump();
    }
}
