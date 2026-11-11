using System;
using UnityEngine;

namespace XRChromeWebview
{
    public enum PointerButton { Left, Middle, Right }

    public enum BrowserKey { Enter, Backspace, Tab }

    /// <summary>Drives a Remote Browser on behalf of a Panel. Pointer positions are Panel texture coordinates.</summary>
    public interface IBrowserBackend : IDisposable
    {
        Texture2D Texture { get; }

        /// <summary>False once the connection to the Remote Browser is lost. There is no automatic reconnect; commands then throw <see cref="InvalidOperationException"/>.</summary>
        bool IsConnected { get; }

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
        void PointerMove(Vector2 uv);
        void PointerDown(Vector2 uv, PointerButton button);
        void PointerUp(Vector2 uv, PointerButton button);
        void Scroll(Vector2 uv, Vector2 delta);
        void InsertText(string text);
        void Key(BrowserKey key);
    }
}
