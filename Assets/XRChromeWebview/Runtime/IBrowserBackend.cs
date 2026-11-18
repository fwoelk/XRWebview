using System;
using UnityEngine;

namespace XRChromeWebview
{
    public enum BrowserKey { Enter, Backspace, Tab }

    /// <summary>Drives a Remote Browser on behalf of a Panel. Pointer positions are Panel texture coordinates.</summary>
    public interface IBrowserBackend : IDisposable
    {
        Texture2D Texture { get; }

        /// <summary>False once the connection to the Remote Browser is lost. There is no automatic reconnect; commands then throw <see cref="InvalidOperationException"/>.</summary>
        bool IsConnected { get; }

        /// <summary>Connecting until the first connect, Lost after a drop until the automatic reconnect succeeds. Updated when the Backend is pumped.</summary>
        ConnectionState State { get; }

        /// <summary>True from the start of a page load until its load event. Updated when the Backend is pumped.</summary>
        bool IsLoading { get; }

        /// <summary>Raised when <see cref="State"/> changes.</summary>
        event Action<ConnectionState> StateChanged;

        event Action LoadingStarted;
        event Action Loaded;
        event Action<string> TitleChanged;
        event Action<string> UrlChanged;
        event Action<string> Error;

        /// <summary>What the page reports under the Pointer; raised only when it changes.</summary>
        event Action<HoverTarget> HoverTargetChanged;

        /// <summary>The page reports an editable element gaining (true) or losing (false) focus.</summary>
        event Action<bool> EditableFocusChanged;

        void Navigate(string url);
        void Reload();
        void Back();
        void Forward();
        /// <summary>Moves the page's mouse pointer (hover only; presses are Touches).</summary>
        void PointerMove(Vector2 uv);

        /// <summary>A Touch begins at <paramref name="uv"/>. <paramref name="timestamp"/> is seconds since the Unix epoch on this device, taken from the Unity frame time, so Chrome's momentum follows the hand and not the network. The Backend shifts it into the Remote Browser's clock.</summary>
        void TouchDown(Vector2 uv, double timestamp);
        void TouchMove(Vector2 uv, double timestamp);
        void TouchUp(Vector2 uv, double timestamp);
        void Scroll(Vector2 uv, Vector2 delta);
        void InsertText(string text);
        void Key(BrowserKey key);
    }
}
