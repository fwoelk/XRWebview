using UnityEngine;

namespace OpenWebViewKit
{
    /// <summary>
    /// Receives <c>UnityPlayer.UnitySendMessage</c> callbacks from the Android bridge and forwards
    /// them to its owning <see cref="OpenWebView"/>.
    ///
    /// UnitySendMessage routes by GameObject *name*, so callbacks would cross-fire if two panels
    /// shared a name (e.g. two clones of the same prefab, both "WebViewPanel(Clone)"). Each panel
    /// therefore creates a private, uniquely-named child carrying this relay; the bridge targets
    /// that unique name, guaranteeing per-instance routing no matter what the panels are called.
    ///
    /// The method names below MUST stay in sync with the targets passed to <c>sendUnity()</c> in
    /// OpenWebViewBridge.java.
    /// </summary>
    [AddComponentMenu("")] // internal helper; not user-addable
    public class WebViewCallbackRelay : MonoBehaviour
    {
        /// <summary>The panel this relay forwards callbacks to. Set by <see cref="OpenWebView"/>.</summary>
        public OpenWebView Owner;

        // ReSharper disable once UnusedMember.Local
        void OnPageStartedInternal(string url) { if (Owner) Owner.HandlePageStarted(url); }

        // ReSharper disable once UnusedMember.Local
        void OnPageLoadedInternal(string url) { if (Owner) Owner.HandlePageLoaded(url); }

        // ReSharper disable once UnusedMember.Local
        void OnErrorInternal(string message) { if (Owner) Owner.HandleError(message); }

        // ReSharper disable once UnusedMember.Local
        void OnMessageInternal(string message) { if (Owner) Owner.HandleMessage(message); }

        // ReSharper disable once UnusedMember.Local
        void OnInputFocusChangedInternal(string focused) { if (Owner) Owner.HandleInputFocus(focused); }

        // ReSharper disable once UnusedMember.Local
        void OnHoverChangedInternal(string payload) { if (Owner) Owner.HandleHoverChanged(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnTitleChangedInternal(string title) { if (Owner) Owner.HandleTitleChanged(title); }

        // ReSharper disable once UnusedMember.Local
        void OnFaviconChangedInternal(string pngBase64) { if (Owner) Owner.HandleFavicon(pngBase64); }

        // ReSharper disable once UnusedMember.Local
        void OnProgressChangedInternal(string percent) { if (Owner) Owner.HandleProgress(percent); }

        // ReSharper disable once UnusedMember.Local
        void OnNavStateInternal(string flags) { if (Owner) Owner.HandleNavState(flags); }

        // ReSharper disable once UnusedMember.Local
        void OnJsDialogInternal(string payload) { if (Owner) Owner.HandleJsDialog(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnFullscreenInternal(string on) { if (Owner) Owner.HandleFullscreen(on); }

        // ReSharper disable once UnusedMember.Local
        void OnNewWindowInternal(string url) { if (Owner) Owner.HandleNewWindow(url); }

        // ReSharper disable once UnusedMember.Local
        void OnJsResultInternal(string payload) { if (Owner) Owner.HandleJsResult(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnDownloadInternal(string payload) { if (Owner) Owner.HandleDownload(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnPermissionInternal(string payload) { if (Owner) Owner.HandlePermission(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnSslErrorInternal(string payload) { if (Owner) Owner.HandleSslError(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnHttpAuthInternal(string payload) { if (Owner) Owner.HandleHttpAuth(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnFileChooserInternal(string payload) { if (Owner) Owner.HandleFileChooser(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnRequestBlockedInternal(string url) { if (Owner) Owner.HandleRequestBlocked(url); }

        // ReSharper disable once UnusedMember.Local
        void OnScrollInternal(string payload) { if (Owner) Owner.HandleScroll(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnFindResultInternal(string payload) { if (Owner) Owner.HandleFindResult(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnTextSelectedInternal(string text) { if (Owner) Owner.HandleTextSelected(text); }

        // ReSharper disable once UnusedMember.Local
        void OnContextMenuInternal(string payload) { if (Owner) Owner.HandleContextMenu(payload); }

        // ReSharper disable once UnusedMember.Local
        void OnNavigationRequestInternal(string url) { if (Owner) Owner.HandleNavigationRequest(url); }

        // ReSharper disable once UnusedMember.Local
        void OnUrlChangedInternal(string url) { if (Owner) Owner.HandleUrlChanged(url); }

        // ReSharper disable once UnusedMember.Local
        void OnZoomChangedInternal(string factor) { if (Owner) Owner.HandleZoomChanged(factor); }
    }
}
