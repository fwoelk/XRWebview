package com.reidpersson.openwebview;

import android.app.Activity;
import android.app.Presentation;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.hardware.HardwareBuffer;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.view.Surface;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.Message;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.util.Log;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.webkit.DownloadListener;
import android.webkit.JavascriptInterface;
import android.webkit.URLUtil;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import java.io.File;
import java.io.FileOutputStream;
import java.lang.reflect.Method;
import java.nio.ByteBuffer;

/**
 * Tier A OpenWebView Android bridge.
 *
 * Hosts an {@link android.webkit.WebView} inside a {@link Presentation} on a
 * {@link VirtualDisplay} so the page gets a real display/rendering context (layout, JS timers,
 * animation, and touch all behave normally) without ever appearing on screen. The virtual display
 * is backed by an {@link ImageReader} {@link Surface}, which keeps it ON so the WebView actually
 * composites; we read the composited RGBA pixels from the ImageReader and hand the bytes to Unity.
 *
 * Unity uploads those bytes via {@code Texture2D.LoadRawTextureData} — no GL/Vulkan interop on the
 * Unity side — so it works under Vulkan. (A null-surface virtual display stays OFF and never paints,
 * which is why a real Surface is required.)
 *
 * All WebView calls run on the Android UI thread. Callbacks return to Unity through
 * {@code UnityPlayer.UnitySendMessage} (invoked by reflection, so this library compiles without
 * the Unity classes jar).
 */
public class OpenWebViewBridge {

    private static final String TAG = "OpenWebView";
    private static final char SEP = '\u0001'; // matches PayloadSeparator in OpenWebView.cs

    private final Activity activity;
    private final String unityObject; // GameObject name that receives UnitySendMessage callbacks
    private final Handler ui;

    private WebView webView;
    private Presentation presentation;
    private VirtualDisplay virtualDisplay;
    // B2: when true, host the WebView on the activity's own window (a real application window
    // context that can show native popups/IME) instead of a Presentation on a VirtualDisplay.
    private boolean gpuCompositing;
    private android.widget.FrameLayout contentRoot; // the Presentation's content (holds webView; fullscreen view added here)
    private View customView; // active HTML5-fullscreen view (e.g. fullscreen <video>), or null
    private WebChromeClient.CustomViewCallback customViewCallback;
    private int fsScrollX, fsScrollY; // page scroll saved on fullscreen-enter, restored on exit
    // Letterboxed fullscreen view geometry (centered fsViewW x fsViewH at fsViewLeft/fsViewTop within
    // the panel). 0 size = not letterboxed (no custom view, or it fills the panel) -> input is 1:1.
    // Used to translate panel-space pointer coords into the custom view's local space.
    private int fsViewLeft, fsViewTop, fsViewW, fsViewH;
    private final android.graphics.Point fsTmp = new android.graphics.Point(); // scratch, UI thread only
    // B2b: AHB-backed reader for hardware-canvas capture. Its images wrap AHardwareBuffers that are
    // both renderable (lockHardwareCanvas) and GPU-sampleable (imported into Vulkan in B3).
    private ImageReader hwReader;
    private Surface hwSurface;
    private long hwFrameCount;
    private boolean hwLogged;

    // Tier B is FRAME-DRIVEN: the compositor invokes this exactly when it produces a new composited
    // frame, so we import on demand instead of polling at a fixed rate — smooth video/animation, no
    // wasted captures, no ~12 Hz cap. Registered on hwReader with the `ui` handler, so it runs on the
    // UI thread — the same thread that owns the native import cache, so no new cross-thread races.
    // When paused (capturing==false) we still drain the reader so the producer can't back-pressure.
    private final ImageReader.OnImageAvailableListener onHwFrame = new ImageReader.OnImageAvailableListener() {
        @Override public void onImageAvailable(ImageReader reader) {
            if (!capturing) {
                try { Image im = reader.acquireLatestImage(); if (im != null) im.close(); } catch (Throwable ignored) {}
                return;
            }
            importLatestHwFrame();
            pollScroll();
        }
    };

    private int width;
    private int height;
    private int intervalMs = 80; // ~12.5 Hz default

    // Engine-native touch-scroll gesture state (scrollTouch/scrollTouchEnd). A synthetic finger pan so
    // Chromium does the kinetic scroll + fling itself. UI thread only.
    private boolean touchScrolling;
    private float scrollFingerX, scrollFingerY; // current virtual finger (target-local px, top-left origin)
    private float scrollStartX, scrollStartY;   // finger position at ACTION_DOWN (for net-displacement gate)
    private long scrollDownTime;                // downTime of the current touch session (for the fling tracker)
    // Nested-scroller mode: some sites (e.g. m.youtube.com comments) put the scrollable content in an
    // overflow:hidden/clip container scrolled by their own JS — the browser will NOT touch-scroll those,
    // so the synthetic finger pan can't move them. When the gesture starts over such a container we divert
    // to scrolling it directly via JS scrollTop (and CANCEL the native touch so it doesn't fight the page).
    // The page and real auto/scroll containers stay on the native path (preserving kinetic fling).
    private boolean nestedScrollActive; // this gesture is JS-scrolling an overflow:hidden nested container
    // A session whose NET displacement from the down point stays under this ends as CANCEL, not a tap.
    // Must use NET (not path length): Chromium decides tap-vs-scroll on net move from DOWN, so a jittery
    // wobble (large path, small net) would otherwise send ACTION_UP and be read as a tap (phantom click).
    // Value is empirical (device logs): scroll-ends at net 39-41 px were tapped by Chromium as clicks,
    // net >= 46 px were not — so its tap cutoff is ~42-45 px. 50 sits safely above it (no phantom taps)
    // and below real flicks (net 55+ here), so fling is preserved; only sub-50px micro-flicks don't fling.
    private static final float SCROLL_TAP_SLOP = 50f;

    private float zoomPrevScale = -1f; // last settled WebView scale (zoomBy focal comp / limit detection)
    // Page-zoom tracking for absolute zoom (req #5). baseScale = the page's scale at load (= 100%),
    // lastScale = current scale (both via onScaleChanged). CurrentZoom = lastScale/baseScale.
    private volatile float baseScale = 0f, lastScale = 0f;

    private ImageReader imageReader; // backs the virtual display surface to keep it ON
    private Bitmap bitmap;
    private Canvas canvas;

    // Triple-buffered direct ByteBuffers. Unity reads a buffer's native address directly via
    // AndroidJNI.GetDirectBufferAddress (no per-frame array allocation or JNI marshalling). The
    // producer (UI thread) and consumer (Unity thread) only ever touch DIFFERENT buffers; only the
    // small index bookkeeping is synchronized, never the pixel copies.
    private static final int BUFFER_COUNT = 3;
    private final Object frameLock = new Object();
    private ByteBuffer[] buffers;
    private int frameBytes;
    private int writeIndex;      // buffer the producer writes next
    private int readyIndex = -1; // latest fully-written buffer, or -1 if already consumed
    private int readIndex = -1;  // buffer currently held by the consumer, or -1

    private long downTime;
    private boolean capturing;

    // The unresolved JS dialog (alert/confirm/prompt) awaiting an app response; JS blocks until then.
    private android.webkit.JsResult pendingDialog;

    // The unresolved permission prompt awaiting an app response. Only one is non-null at a time:
    // camera/mic come via a PermissionRequest; geolocation via a callback + the requesting origin.
    private android.webkit.PermissionRequest pendingPermission;
    private android.webkit.GeolocationPermissions.Callback pendingGeo;
    private String pendingGeoOrigin;

    // The unresolved SSL certificate error awaiting an app decision (proceed/cancel). The load is
    // paused until then; a bad cert is never silently accepted.
    private android.webkit.SslErrorHandler pendingSsl;

    // The unresolved HTTP (Basic/Digest) auth challenge awaiting credentials or cancel.
    private android.webkit.HttpAuthHandler pendingAuth;

    // The unresolved <input type=file> chooser awaiting the app's chosen URI(s) (or cancel). The
    // page's file input stays "open" until we call this back, so it must always be resolved.
    private android.webkit.ValueCallback<android.net.Uri[]> pendingFileChooser;

    // Cached User-Agent so getUserAgent() can return it off the UI thread (WebView getters are
    // thread-affined). Initialized to the default in create(); updated by setUserAgent().
    private volatile String currentUa = "";

    // URL substrings (lower-cased) to block in shouldInterceptRequest. Read on the network thread,
    // written by setUrlBlockList — volatile so updates publish without locking the request path.
    private volatile String[] blockSubstrings = new String[0];

    // Custom resources served by shouldInterceptRequest: a request URL containing `match` (lower-cased)
    // gets `body` with content-type `mime` instead of hitting the network. Lets the app serve local
    // content / mock responses / custom-scheme bodies with no server. Volatile snapshot, network thread.
    private static final class CustomResource { final String match, mime; final byte[] body;
        CustomResource(String m, String t, byte[] b) { match = m; mime = t; body = b; } }
    private volatile CustomResource[] customResources = new CustomResource[0];

    // Last scroll position/extent pushed to Unity (-1 = none yet, so the first poll always sends).
    private int lastScrollY = -1;
    private int lastScrollMax = -1;

    // ── Debug: dump the current page bitmap to a PNG on `adb shell am broadcast -a <DUMP_ACTION>`.
    // Dev/visibility tool only (see ROADMAP Phase 1). TODO: gate behind a debug flag before shipping.
    static final String DUMP_ACTION = "com.reidpersson.openwebview.DUMP";
    private boolean dumpRegistered;
    private final BroadcastReceiver dumpReceiver = new BroadcastReceiver() {
        @Override public void onReceive(Context ctx, Intent intent) {
            // Runs on the UI thread (same as the capture loop), so reading `bitmap` is race-free.
            try {
                if (bitmap == null) { Log.w(TAG, "dump: no frame yet"); return; }
                File out = new File(activity.getExternalFilesDir(null), "owv_frame.png");
                FileOutputStream fos = new FileOutputStream(out);
                bitmap.compress(Bitmap.CompressFormat.PNG, 100, fos);
                fos.flush();
                fos.close();
                Log.i(TAG, "frame dumped to " + out.getAbsolutePath());
            } catch (Throwable t) {
                Log.e(TAG, "frame dump failed", t);
            }
        }
    };

    // B3b: the native render plugin (also loaded by Unity for its C# entry points) exposes a JNI
    // method to import a frame's HardwareBuffer into a Vulkan VkImage for zero-copy display.
    static {
        try { System.loadLibrary("openwebview_native"); }
        catch (Throwable t) { Log.e(TAG, "loadLibrary openwebview_native failed", t); }
    }
    private native long nativeCreateInstance();
    private native void nativeDestroyInstance(long handle);
    private native long nativeImportAhb(long handle, HardwareBuffer hb);
    private native void nativeReleaseImages(long handle);
    private native void nativeRetireImages(long handle);
    private long nativeHandle; // per-panel native import-instance handle (Tier B); 0 until create

    public OpenWebViewBridge(Activity activity, String unityObject) {
        this.activity = activity;
        this.unityObject = unityObject;
        this.ui = new Handler(Looper.getMainLooper());
    }

    // ------------------------------------------------------------------ lifecycle

    public void create(final int w, final int h, final int hz, final int dpiOverride, final boolean gpuCompositing) {
        this.width = w;
        this.height = h;
        this.gpuCompositing = gpuCompositing;
        this.intervalMs = Math.max(16, 1000 / Math.max(1, hz));
        // Tier A only: the software bitmap + triple ByteBuffers + drain ImageReader (~26 MB at 1280²).
        // Tier B captures via the AHB/VkImage path and never touches them, so don't allocate them there.
        if (!gpuCompositing) allocateBuffers(w, h);

        // Allocate the per-panel native import instance SYNCHRONOUSLY (it's just a slot reservation —
        // no Vulkan/UI work) so getNativeHandle() is valid the moment create() returns. The body below
        // runs later on the UI thread, so setting nativeHandle there would race C#'s getNativeHandle()
        // call (-> handle 0 -> external texture never created -> black panel).
        if (gpuCompositing) nativeHandle = nativeCreateInstance();

        runOnUi(new Runnable() {
            @Override public void run() {
                try {
                    DisplayManager dm = (DisplayManager) activity.getSystemService(Context.DISPLAY_SERVICE);
                    // Deliberate density (not the device's) so devicePixelRatio and the page's CSS
                    // layout width are deterministic across devices: cssWidth = w * 160 / dpi.
                    int dpi = resolveDpi(dpiOverride);

                    // Both tiers host the WebView in a Presentation on a VirtualDisplay (a real display
                    // context, so it composites/rasterizes the page properly). They differ only in the
                    // display's OUTPUT surface + how we capture it:
                    //  - Tier B (gpuCompositing): a GPU/AHB-backed ImageReader. The system composites the
                    //    WHOLE live page — incl. WebGL/<video> and properly-rasterized scrolled content —
                    //    into these buffers, which we import directly as VkImages (zero-copy, no draw()).
                    //  - Tier A: a software ImageReader that just keeps the display ON; we capture by
                    //    asking the view to paint itself via webView.draw(software canvas).
                    Surface outputSurface;
                    if (gpuCompositing) {
                        // nativeHandle already allocated synchronously above (before this runnable).
                        hwReader = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 3,
                                HardwareBuffer.USAGE_GPU_COLOR_OUTPUT | HardwareBuffer.USAGE_GPU_SAMPLED_IMAGE);
                        hwReader.setOnImageAvailableListener(onHwFrame, ui); // frame-driven capture
                        hwSurface = hwReader.getSurface();
                        outputSurface = hwSurface;
                    } else {
                        outputSurface = imageReader.getSurface();
                    }

                    // A real Surface keeps the virtual display ON so the WebView actually composites. A
                    // null surface leaves it OFF and the page never paints (blank frames).
                    virtualDisplay = dm.createVirtualDisplay(
                            "OpenWebView", w, h, dpi, outputSurface,
                            DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION
                                    | DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY);
                    presentation = new Presentation(activity, virtualDisplay.getDisplay());
                    Context ctx = presentation.getContext();

                    // Tier A only: render the WHOLE document from the top (so scrolled content isn't
                    // blank under webView.draw) — this forces a software-style draw. Tier B composites
                    // via the real display, so it stays hardware-accelerated and needs neither this nor
                    // a software layer (both would defeat WebGL/<video> capture).
                    if (!gpuCompositing) WebView.enableSlowWholeDocumentDraw();

                    webView = new CaptureWebView(ctx);
                    if (!gpuCompositing) webView.setLayerType(View.LAYER_TYPE_SOFTWARE, null);

                    WebSettings s = webView.getSettings();
                    s.setJavaScriptEnabled(true);
                    s.setDomStorageEnabled(true);
                    s.setDatabaseEnabled(true);
                    s.setLoadWithOverviewMode(true);
                    s.setUseWideViewPort(true);
                    s.setMediaPlaybackRequiresUserGesture(true);
                    // Zoom: enable the built-in multitouch pinch mechanism (required for any pinch-zoom,
                    // including our synthesized two-finger gesture), but hide the legacy on-screen +/-
                    // controls. FORCE_ZOOM_JS then removes per-page user-scalable=no so it works anywhere.
                    s.setSupportZoom(true);
                    s.setBuiltInZoomControls(true);
                    s.setDisplayZoomControls(false);
                    // Let window.open / target="_blank" reach onCreateWindow (we surface the URL as an
                    // event instead of opening a native window, which would freeze in VR).
                    s.setSupportMultipleWindows(true);
                    s.setJavaScriptCanOpenWindowsAutomatically(true);
                    currentUa = s.getUserAgentString(); // cache default UA (read here on the UI thread)
                    webView.setOverScrollMode(View.OVER_SCROLL_NEVER); // no bounce/glow past content edges

                    webView.setWebViewClient(new WebViewClient() {
                        @Override public void onPageStarted(WebView view, String url, android.graphics.Bitmap favicon) {
                            baseScale = 0f; // re-capture the new page's default scale (= 100%) on next scale report
                            sendUnity("OnPageStartedInternal", url == null ? "" : url);
                        }
                        @Override public void onPageFinished(WebView view, String url) {
                            Log.i(TAG, "onPageFinished: " + url);
                            view.evaluateJavascript(FOCUS_HOOK_JS, null); // report editable-focus changes
                            view.evaluateJavascript(HOVER_HOOK_JS, null); // report the hovered element's kind
                            view.evaluateJavascript(SELECT_SHIM_JS, null); // in-VR <select> (no native popup)
                            view.evaluateJavascript(FORCE_ZOOM_JS, null); // allow pinch-zoom on every page
                            view.evaluateJavascript(SELECT_RANGE_JS, null); // link-agnostic JS text selection
                            if (baseScale <= 0f) { baseScale = view.getScale(); lastScale = baseScale; reportZoom(); } // settled default
                            requestFrame();
                            pushNavState(); // back/forward availability may have changed
                            sendUnity("OnPageLoadedInternal", url == null ? "" : url);
                        }
                        // Fires whenever the page scale changes (page load fit, pinch/stick zoom, our zoomBy).
                        // baseScale latches the first (= the page's natural 100%); CurrentZoom = lastScale/baseScale.
                        @Override public void onScaleChanged(WebView view, float oldScale, float newScale) {
                            lastScale = newScale;
                            if (baseScale <= 0f) baseScale = newScale;
                            reportZoom();
                        }
                        @Override public void doUpdateVisitedHistory(WebView view, String url, boolean isReload) {
                            // Fires on full loads AND client-side History API changes (pushState/replaceState/
                            // hash) — the only reliable URL signal for SPA sites (YouTube/Reddit/X), where
                            // onPageStarted never fires for the in-app navigation. Surface the live URL so the
                            // app can update its address bar / history accurately.
                            sendUnity("OnUrlChangedInternal", url == null ? "" : url);
                            pushNavState(); // canonical hook for history (back/forward) changes
                        }
                        // Main-frame load errors only (sub-resource failures are noise for a browser).
                        // Structured payload: isHttp(1/0) SEP code SEP url SEP isMainFrame(1/0) SEP description.
                        // isHttp=0 ⇒ code is an Android WebView/net error (negative net::ERR_*); isHttp=1 ⇒
                        // code is the HTTP status (the server returned a body — NOT a navigation failure).
                        @Override public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                            if (request == null || !request.isForMainFrame()) return; // ignore sub-resource errors
                            String url = request.getUrl() != null ? request.getUrl().toString() : "";
                            String desc = error.getDescription() == null ? "" : error.getDescription().toString();
                            Log.w(TAG, "onReceivedError " + error.getErrorCode() + " " + desc + " " + url);
                            sendUnity("OnErrorInternal", "0" + SEP + error.getErrorCode() + SEP + url + SEP + "1" + SEP + desc);
                        }
                        @Override public void onReceivedHttpError(WebView view, WebResourceRequest request, WebResourceResponse errorResponse) {
                            if (request == null || !request.isForMainFrame()) return;
                            String url = request.getUrl() != null ? request.getUrl().toString() : "";
                            String reason = errorResponse.getReasonPhrase() == null ? "" : errorResponse.getReasonPhrase();
                            Log.w(TAG, "onReceivedHttpError " + errorResponse.getStatusCode() + " " + url);
                            sendUnity("OnErrorInternal", "1" + SEP + errorResponse.getStatusCode() + SEP + url + SEP + "1" + SEP + reason);
                        }
                        // SSL cert error: the default WebView behavior CANCELS the load (a blank page with
                        // no explanation in VR). Intercept, hold the handler, and surface the error so the
                        // app can warn the user in-VR and decide. SECURITY-CRITICAL: if nothing handles it
                        // we cancel (never silently proceed past a bad certificate).
                        @Override public void onReceivedSslError(WebView view, android.webkit.SslErrorHandler handler, android.net.http.SslError error) {
                            holdSslError(handler, error);
                        }
                        // HTTP auth (401 Basic/Digest): the default WebView cancels, so the page just
                        // fails. Intercept, hold the handler, surface host+realm; the app collects
                        // credentials in-VR and calls respondHttpAuth(). Cancels if unhandled.
                        @Override public void onReceivedHttpAuthRequest(WebView view, android.webkit.HttpAuthHandler handler, String host, String realm) {
                            holdHttpAuth(handler, host, realm);
                        }
                        // Request interception (ad-block / content filtering): called on the network
                        // thread for EVERY resource, so we match a native block-list here (no per-request
                        // round-trip to Unity — that would stall the page). A match returns an empty,
                        // denied response so the resource fails to load; we also fire OnRequestBlocked
                        // (only on matches, so it's low-frequency). Non-matches return null = allow.
                        @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                            if (request == null || request.getUrl() == null) return null;
                            CustomResource[] res = customResources; // volatile snapshots
                            String[] pats = blockSubstrings;
                            if (res.length == 0 && pats.length == 0) return null; // fast path: nothing registered
                            String url = request.getUrl().toString();
                            String lower = url.toLowerCase();
                            // Custom resources first: serve an app-provided body instead of the network.
                            for (CustomResource r : res) {
                                if (lower.contains(r.match)) {
                                    return new WebResourceResponse(r.mime, "utf-8",
                                            new java.io.ByteArrayInputStream(r.body));
                                }
                            }
                            for (String p : pats) {
                                if (lower.contains(p)) {
                                    sendUnity("OnRequestBlockedInternal", url);
                                    return new WebResourceResponse("text/plain", "utf-8",
                                            new java.io.ByteArrayInputStream(new byte[0]));
                                }
                            }
                            return null; // allow
                        }
                        // A non-web scheme (tel:, mailto:, geo:, intent:, or a custom app scheme) can't load
                        // in the WebView — by default it just errors. Surface it so the app can handle the
                        // deep link / external action; web schemes stay in this view. Returning true means
                        // we've consumed the navigation.
                        @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                            if (request == null || request.getUrl() == null) return false;
                            String scheme = request.getUrl().getScheme();
                            if (scheme != null) {
                                String s = scheme.toLowerCase();
                                if (!s.equals("http") && !s.equals("https") && !s.equals("file")
                                        && !s.equals("about") && !s.equals("data") && !s.equals("blob")
                                        && !s.equals("javascript")) {
                                    sendUnity("OnNavigationRequestInternal", request.getUrl().toString());
                                    return true; // don't try to load a non-web scheme here
                                }
                            }
                            return false; // keep web navigation inside this WebView
                        }
                    });
                    webView.setWebChromeClient(new WebChromeClient() {
                        @Override public void onReceivedTitle(WebView view, String title) {
                            sendUnity("OnTitleChangedInternal", title == null ? "" : title);
                        }
                        @Override public void onProgressChanged(WebView view, int newProgress) {
                            sendUnity("OnProgressChangedInternal", String.valueOf(newProgress)); // 0..100
                        }
                        @Override public void onReceivedIcon(WebView view, android.graphics.Bitmap icon) {
                            if (icon == null) return;
                            try {
                                java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
                                icon.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, bos);
                                // Favicons are tiny (~16-64px); base64 the PNG and let C# decode to a Texture2D.
                                String b64 = android.util.Base64.encodeToString(bos.toByteArray(), android.util.Base64.NO_WRAP);
                                sendUnity("OnFaviconChangedInternal", b64);
                            } catch (Throwable t) { Log.e(TAG, "favicon encode failed", t); }
                        }
                        // JS dialogs: the default impls show a native dialog that FREEZES the VR panel
                        // (it can't render on the invisible window). Intercept, hold the result, and
                        // surface an event; the app renders it in-VR and calls respondJsDialog() to
                        // resolve it (JS blocks until then). Return true = we handle it.
                        @Override public boolean onJsAlert(WebView view, String url, String message, android.webkit.JsResult result) {
                            return holdDialog("alert", message, "", result);
                        }
                        @Override public boolean onJsConfirm(WebView view, String url, String message, android.webkit.JsResult result) {
                            return holdDialog("confirm", message, "", result);
                        }
                        @Override public boolean onJsPrompt(WebView view, String url, String message, String defaultValue, android.webkit.JsPromptResult result) {
                            return holdDialog("prompt", message, defaultValue == null ? "" : defaultValue, result);
                        }
                        // Permission prompts (getUserMedia camera/mic, geolocation): the default impls
                        // either deny or show a native prompt that's invisible in VR. Intercept, hold
                        // the request, and surface an event; the app responds via respondPermission().
                        // NOTE: the *app* must also hold the matching Android runtime permissions
                        // (CAMERA / RECORD_AUDIO / ACCESS_FINE_LOCATION) for a grant to actually work.
                        @Override public void onPermissionRequest(android.webkit.PermissionRequest request) {
                            holdPermission(request);
                        }
                        @Override public void onGeolocationPermissionsShowPrompt(String origin, android.webkit.GeolocationPermissions.Callback callback) {
                            holdGeoPermission(origin, callback);
                        }
                        // File upload (<input type=file>): the default chooser is a native UI that's
                        // invisible/freezes in VR. Intercept, hold the callback, surface accept-types +
                        // mode; the app shows an in-VR picker and calls respondFileChooser() with the
                        // chosen file URI(s) (or empty to cancel). Returning true = we own the callback.
                        @Override public boolean onShowFileChooser(WebView view, android.webkit.ValueCallback<android.net.Uri[]> filePathCallback, FileChooserParams params) {
                            return holdFileChooser(filePathCallback, params);
                        }
                        // window.open / target="_blank": surface the destination URL as an event (the
                        // app decides what to do — new panel, new tab, open in place). We can't get the
                        // URL directly, so hand window.open a throwaway WebView and capture the URL it
                        // tries to load, then discard it (we never actually open a second window).
                        @Override public boolean onCreateWindow(WebView view, boolean isDialog, boolean isUserGesture, android.os.Message resultMsg) {
                            final WebView temp = new WebView(view.getContext());
                            temp.setWebViewClient(new WebViewClient() {
                                @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest req) {
                                    String u = (req != null && req.getUrl() != null) ? req.getUrl().toString() : "";
                                    sendUnity("OnNewWindowInternal", u);
                                    ui.post(new Runnable() { @Override public void run() { temp.destroy(); } });
                                    return true; // don't load it in the throwaway
                                }
                            });
                            ((WebView.WebViewTransport) resultMsg.obj).setWebView(temp);
                            resultMsg.sendToTarget();
                            return true;
                        }
                        // HTML5 fullscreen (e.g. a <video> fullscreen button). Add the fullscreen view to
                        // the Presentation content so it composites into our captured output; hide the
                        // page underneath. Surface an event so the app knows it's fullscreen.
                        @Override public void onShowCustomView(View v, CustomViewCallback cb) {
                            if (customView != null) { cb.onCustomViewHidden(); return; } // already fullscreen
                            if (webView != null) { fsScrollX = webView.getScrollX(); fsScrollY = webView.getScrollY(); }
                            customView = v;
                            customViewCallback = cb;
                            if (contentRoot != null) {
                                contentRoot.addView(v, new FrameLayout.LayoutParams(
                                        FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));
                            }
                            if (webView != null) webView.setVisibility(View.GONE);
                            // Black background so the letterbox bars (the area the aspect-fit view doesn't
                            // cover) capture as black, not transparent/garbage.
                            if (contentRoot != null) contentRoot.setBackgroundColor(Color.BLACK);
                            sendUnity("OnFullscreenInternal", "1");
                            requestFrame();
                            // Letterbox the fullscreen view to the video's aspect ratio (CSS object-fit is
                            // unreliable here — Chromium fullscreens a DIV and renders the <video> stretched
                            // to fill it). Query the fullscreen video's intrinsic size, then size the custom
                            // view to contain that aspect within the panel.
                            if (webView != null) webView.postDelayed(new Runnable() {
                                @Override public void run() {
                                    if (webView == null) return;
                                    webView.evaluateJavascript(FS_ASPECT_JS, new android.webkit.ValueCallback<String>() {
                                        @Override public void onReceiveValue(String s) { applyFullscreenAspect(s); }
                                    });
                                }
                            }, 100);
                        }
                        @Override public void onHideCustomView() {
                            if (customView == null) return;
                            if (contentRoot != null) {
                                contentRoot.removeView(customView);
                                contentRoot.setBackgroundColor(Color.TRANSPARENT); // remove letterbox bars
                            }
                            customView = null;
                            fsViewW = fsViewH = fsViewLeft = fsViewTop = 0; // back to 1:1 webView input
                            if (webView != null) {
                                webView.setVisibility(View.VISIBLE);
                                // Restore the pre-fullscreen scroll once the page has reflowed (the
                                // video returning to flow resets it to the top otherwise).
                                final int sx = fsScrollX, sy = fsScrollY;
                                webView.postDelayed(new Runnable() {
                                    @Override public void run() { if (webView != null) webView.scrollTo(sx, sy); }
                                }, 80);
                            }
                            if (customViewCallback != null) {
                                try { customViewCallback.onCustomViewHidden(); } catch (Throwable ignored) {}
                                customViewCallback = null;
                            }
                            sendUnity("OnFullscreenInternal", "0");
                            requestFrame();
                        }
                    });

                    // Downloads: a WebView never downloads on its own — without a listener the click
                    // is silently dropped. Surface it as an event (url, mime, size, suggested filename,
                    // UA) so the app can fetch it however it wants (it has everything DownloadManager
                    // needs). We don't fetch here: blob:/data: URLs aren't re-fetchable by URL, and
                    // authenticated downloads need cookies (a later Tier-2 item).
                    webView.setDownloadListener(new DownloadListener() {
                        @Override public void onDownloadStart(String url, String userAgent,
                                String contentDisposition, String mimetype, long contentLength) {
                            String name;
                            try { name = URLUtil.guessFileName(url, contentDisposition, mimetype); }
                            catch (Throwable t) { name = ""; }
                            Log.i(TAG, "onDownloadStart " + name + " (" + mimetype + ", " + contentLength + "B) " + url);
                            sendUnity("OnDownloadInternal",
                                    (url == null ? "" : url) + SEP
                                    + (mimetype == null ? "" : mimetype) + SEP
                                    + contentLength + SEP
                                    + (name == null ? "" : name) + SEP
                                    + (userAgent == null ? "" : userAgent));
                        }
                    });

                    // Find-in-page: report match counts as findAllAsync/findNext settle. isDoneCounting
                    // marks the final tally (intermediate callbacks during counting are skipped).
                    webView.setFindListener(new WebView.FindListener() {
                        @Override public void onFindResultReceived(int activeMatchOrdinal, int numberOfMatches, boolean isDoneCounting) {
                            if (!isDoneCounting) return;
                            requestFrame(); // capture the highlighted match
                            sendUnity("OnFindResultInternal", activeMatchOrdinal + String.valueOf(SEP) + numberOfMatches);
                        }
                    });

                    // Long-press a link/image -> surface a hit-test context-menu event (the app renders an
                    // in-VR menu: open in new tab / copy link / save image). On plain text we return false
                    // so the default long-press (text selection) still works. The native context menu /
                    // ActionMode that would otherwise pop up is invisible in VR, so consuming the press for
                    // links/images is also what keeps it from freezing.
                    webView.setOnLongClickListener(new View.OnLongClickListener() {
                        @Override public boolean onLongClick(View v) {
                            if (webView == null) return false;
                            WebView.HitTestResult ht = webView.getHitTestResult();
                            if (ht == null) return false;
                            String extra = ht.getExtra() == null ? "" : ht.getExtra();
                            switch (ht.getType()) {
                                case WebView.HitTestResult.SRC_ANCHOR_TYPE:
                                    surfaceContextMenu("link", extra, ""); return true;
                                case WebView.HitTestResult.IMAGE_TYPE:
                                    surfaceContextMenu("image", "", extra); return true;
                                case WebView.HitTestResult.SRC_IMAGE_ANCHOR_TYPE:
                                    requestImageLinkHref(extra); return true; // extra = image src; href fetched async
                                case WebView.HitTestResult.EMAIL_TYPE:
                                    surfaceContextMenu("email", extra, ""); return true;
                                case WebView.HitTestResult.PHONE_TYPE:
                                    surfaceContextMenu("phone", extra, ""); return true;
                                case WebView.HitTestResult.GEO_TYPE:
                                    surfaceContextMenu("geo", extra, ""); return true;
                                default:
                                    return false; // plain/editable text -> let native selection happen
                            }
                        }
                    });

                    webView.addJavascriptInterface(new JsBridge(), "OpenWebViewNative");

                    FrameLayout root = new FrameLayout(ctx);
                    root.addView(webView, new FrameLayout.LayoutParams(w, h));
                    presentation.setContentView(root);
                    presentation.show();
                    contentRoot = root; // fullscreen <video> views get added here so they're captured

                    layoutWebView(w, h);

                    capturing = true;
                    if (gpuCompositing) {
                        requestFrame(); // Tier B: grab the first frame; steady state is frame-driven (onHwFrame)
                    } else {
                        ui.postDelayed(captureLoop, intervalMs); // Tier A: periodic software draw
                    }
                    Log.i(TAG, "create complete: capture=" + (gpuCompositing ? "GPU/composited" : "software/draw")
                            + " display=" + virtualDisplay.getDisplay().getDisplayId() + " size=" + w + "x" + h);
                    registerDumpReceiver();
                } catch (Throwable t) {
                    Log.e(TAG, "create failed", t);
                }
            }
        });
    }

    // Register the debug frame-dump receiver (idempotent). Triggered by:
    //   adb shell am broadcast -a com.reidpersson.openwebview.DUMP
    private void registerDumpReceiver() {
        if (dumpRegistered) return;
        // Debug/dev tool only: it registers an EXPORTED receiver that dumps the page to a PNG, so any
        // app could trigger a screenshot of the page. Only register in a debuggable (dev) build —
        // release builds (non-debuggable app) skip it entirely.
        if ((activity.getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE) == 0) {
            return;
        }
        try {
            IntentFilter filter = new IntentFilter(DUMP_ACTION);
            if (Build.VERSION.SDK_INT >= 33) {
                activity.registerReceiver(dumpReceiver, filter, Context.RECEIVER_EXPORTED);
            } else {
                activity.registerReceiver(dumpReceiver, filter);
            }
            dumpRegistered = true;
        } catch (Throwable t) {
            Log.e(TAG, "register dump receiver failed", t);
        }
    }

    public void destroy() {
        runOnUi(new Runnable() {
            @Override public void run() {
                capturing = false;
                ui.removeCallbacks(captureLoop);
                if (pendingDialog != null) { try { pendingDialog.cancel(); } catch (Throwable ignored) {} pendingDialog = null; }
                if (pendingSsl != null) { try { pendingSsl.cancel(); } catch (Throwable ignored) {} pendingSsl = null; }
                if (pendingAuth != null) { try { pendingAuth.cancel(); } catch (Throwable ignored) {} pendingAuth = null; }
                if (pendingFileChooser != null) { try { pendingFileChooser.onReceiveValue(null); } catch (Throwable ignored) {} pendingFileChooser = null; }
                clearPendingPermission();
                if (dumpRegistered) {
                    try { activity.unregisterReceiver(dumpReceiver); } catch (Throwable ignored) {}
                    dumpRegistered = false;
                }
                try {
                    if (webView != null) {
                        webView.loadUrl("about:blank");
                        webView.destroy();
                        webView = null;
                    }
                    customView = null;
                    customViewCallback = null;
                    if (contentRoot != null) {
                        try {
                            android.view.ViewGroup parent = (android.view.ViewGroup) contentRoot.getParent();
                            if (parent != null) parent.removeView(contentRoot);
                        } catch (Throwable ignored) {}
                        contentRoot = null;
                    }
                    if (hwSurface != null) { hwSurface.release(); hwSurface = null; }
                    if (hwReader != null) { hwReader.setOnImageAvailableListener(null, null); hwReader.close(); hwReader = null; }
                    // Free this panel's native import instance (releases its VkImages/memory/AHB refs,
                    // then frees the slot). No-op for a Tier A panel (handle 0).
                    if (nativeHandle != 0) {
                        try { nativeDestroyInstance(nativeHandle); } catch (Throwable t) { Log.e(TAG, "nativeDestroyInstance failed", t); }
                        nativeHandle = 0;
                    }
                    if (presentation != null) { presentation.dismiss(); presentation = null; }
                    if (virtualDisplay != null) { virtualDisplay.release(); virtualDisplay = null; }
                    if (imageReader != null) { imageReader.close(); imageReader = null; }
                    if (bitmap != null) { bitmap.recycle(); bitmap = null; }
                } catch (Throwable t) {
                    Log.e(TAG, "destroy failed", t);
                }
            }
        });
    }

    public void pause() {
        runOnUi(new Runnable() {
            @Override public void run() {
                Log.i(TAG, "pause");
                capturing = false;
                touchScrolling = false; // drop any in-progress scroll session (no dangling DOWN)
                ui.removeCallbacks(captureLoop);
                if (webView != null) webView.onPause();
            }
        });
    }

    public void resume() {
        runOnUi(new Runnable() {
            @Override public void run() {
                Log.i(TAG, "resume: gpu=" + gpuCompositing + " vd=" + (virtualDisplay != null)
                        + " hwReader=" + (hwReader != null) + " hwSurface=" + (hwSurface != null));
                if (webView != null) webView.onResume();
                // On a survived doff/don (app NOT killed) the VirtualDisplay's output surface + ImageReader
                // are still valid — device logs show "BufferQueue has been abandoned" / "Virtual display
                // device released" only when the app PROCESS dies, never on a plain pause/resume. So do NOT
                // tear down/rebuild the capture chain here (that swaps in an empty reader that a static page
                // never refills -> one frame then blank, and the heavy synchronous rebuild on the UI thread
                // stalls the resume/focus handshake -> the app stays half-foregrounded). Instead just wake
                // the WebView and force it to recomposite so the still-valid surface gets a fresh frame.
                if (!capturing) {
                    capturing = true;
                    if (!gpuCompositing) ui.postDelayed(captureLoop, intervalMs); // Tier A loop; Tier B is frame-driven
                }
                // A static page produces no new composite on its own; nudge a redraw so Tier B's frame-driven
                // capture (onHwFrame) fires and re-imports a fresh AHB->VkImage over the surface that's still live.
                if (webView != null) {
                    webView.invalidate();
                    webView.postInvalidateDelayed(120);
                    webView.postInvalidateDelayed(400);
                    webView.postInvalidateDelayed(900);
                }
                requestFrame(); // Tier A: refresh immediately rather than waiting a full interval
            }
        });
    }

    public void setSize(final int w, final int h, final int dpiOverride) {
        this.width = w;
        this.height = h;
        if (!gpuCompositing) allocateBuffers(w, h); // Tier A software buffers; unused in activity/HW mode
        runOnUi(new Runnable() {
            @Override public void run() {
                try {
                    if (gpuCompositing) {
                        // Tier B: the WebView, its container, and the AHB-backed ImageReader/Surface
                        // are all fixed-size, so a resize must rebuild the capture surface or capture
                        // stays locked at the old dimensions. ImageReader can't be resized in place.
                        // Tier B: rebuild the GPU/AHB reader at the new size and repoint the virtual
                        // display's output at it, then resize the display so it recomposites at w x h.
                        if (hwSurface != null) { hwSurface.release(); hwSurface = null; }
                        if (hwReader != null) { hwReader.close(); hwReader = null; }
                        hwReader = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 3,
                                HardwareBuffer.USAGE_GPU_COLOR_OUTPUT | HardwareBuffer.USAGE_GPU_SAMPLED_IMAGE);
                        hwReader.setOnImageAvailableListener(onHwFrame, ui); // frame-driven capture
                        hwSurface = hwReader.getSurface();
                        if (virtualDisplay != null) {
                            virtualDisplay.resize(w, h, resolveDpi(dpiOverride));
                            virtualDisplay.setSurface(hwSurface);
                        }
                        if (webView != null) { ViewGroupResize(w, h); layoutWebView(w, h); }
                        // RETIRE (don't free) the old-size imported VkImages: their AHBs are gone with
                        // the old reader, but Unity's render thread may still reference the images, so
                        // freeing them here would race it (-> SIGSEGV in vkUpdateDescriptorSetWithTemplate).
                        // C# pumps the render-thread free event for a few frames after the resize.
                        // GetCurrentImagePtr returns null until the next import, so C# skips a frame safely.
                        try { nativeRetireImages(nativeHandle); } catch (Throwable t) { Log.e(TAG, "nativeRetireImages (resize) failed", t); }
                        Log.i(TAG, "setSize (GPU/composited): rebuilt display output " + w + "x" + h);
                    } else {
                        if (virtualDisplay != null) {
                            int dpi = resolveDpi(dpiOverride);
                            virtualDisplay.resize(w, h, dpi);
                            if (imageReader != null) virtualDisplay.setSurface(imageReader.getSurface());
                        }
                        if (webView != null) {
                            ViewGroupResize(w, h);
                            layoutWebView(w, h);
                        }
                    }
                } catch (Throwable t) {
                    Log.e(TAG, "setSize failed", t);
                }
            }
        });
    }

    // ------------------------------------------------------------------ navigation

    public void loadUrl(final String url) {
        runOnUi(new Runnable() {
            @Override public void run() { if (webView != null) webView.loadUrl(url); }
        });
    }

    public void goBack() {
        runOnUi(new Runnable() {
            @Override public void run() { if (webView != null && webView.canGoBack()) webView.goBack(); }
        });
    }

    public void goForward() {
        runOnUi(new Runnable() {
            @Override public void run() { if (webView != null && webView.canGoForward()) webView.goForward(); }
        });
    }

    public void reload() {
        runOnUi(new Runnable() {
            @Override public void run() { if (webView != null) webView.reload(); }
        });
    }

    // Push current back/forward availability to Unity. Must run on the UI thread (WebView access);
    // callers are WebViewClient callbacks, which already are. Payload is two chars: canGoBack,
    // canGoForward (e.g. "10" = back yes, forward no). Lets the app enable/disable nav buttons.
    private void pushNavState() {
        if (webView == null) return;
        sendUnity("OnNavStateInternal", (webView.canGoBack() ? "1" : "0") + (webView.canGoForward() ? "1" : "0"));
    }

    // Hold a JS dialog's result and surface it to Unity (payload: kind SEP message SEP defaultValue).
    // Runs on the UI thread (WebChromeClient callback). Returns true so WebView shows no native dialog.
    private boolean holdDialog(String kind, String message, String defaultValue, android.webkit.JsResult result) {
        if (pendingDialog != null) { try { pendingDialog.cancel(); } catch (Throwable ignored) {} } // shouldn't happen (JS blocks)
        pendingDialog = result;
        sendUnity("OnJsDialogInternal", kind + SEP + (message == null ? "" : message) + SEP + defaultValue);
        return true;
    }

    // App's response to the pending JS dialog: confirmed=OK (with prompt text), else Cancel. Unblocks JS.
    public void respondJsDialog(final boolean confirmed, final String text) {
        runOnUi(new Runnable() {
            @Override public void run() {
                android.webkit.JsResult r = pendingDialog;
                pendingDialog = null;
                if (r == null) return;
                try {
                    if (confirmed) {
                        if (r instanceof android.webkit.JsPromptResult) ((android.webkit.JsPromptResult) r).confirm(text == null ? "" : text);
                        else r.confirm();
                    } else {
                        r.cancel();
                    }
                } catch (Throwable t) { Log.e(TAG, "respondJsDialog failed", t); }
            }
        });
    }

    // Hold a camera/mic permission request and surface it (payload: kinds SEP origin; kinds is a
    // comma list of camera/microphone). Runs on the UI thread (WebChromeClient callback).
    private void holdPermission(android.webkit.PermissionRequest request) {
        clearPendingPermission();
        pendingPermission = request;
        String kinds = "";
        for (String r : request.getResources()) {
            String k = android.webkit.PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(r) ? "camera"
                     : android.webkit.PermissionRequest.RESOURCE_AUDIO_CAPTURE.equals(r) ? "microphone"
                     : null;
            if (k != null) kinds = kinds.isEmpty() ? k : kinds + "," + k;
        }
        String origin = request.getOrigin() != null ? request.getOrigin().toString() : "";
        Log.i(TAG, "onPermissionRequest " + kinds + " from " + origin);
        sendUnity("OnPermissionInternal", kinds + SEP + origin);
    }

    // Hold a geolocation permission prompt and surface it (kind "geolocation").
    private void holdGeoPermission(String origin, android.webkit.GeolocationPermissions.Callback callback) {
        clearPendingPermission();
        pendingGeo = callback;
        pendingGeoOrigin = origin;
        Log.i(TAG, "onGeolocationPermissionsShowPrompt from " + origin);
        sendUnity("OnPermissionInternal", "geolocation" + SEP + (origin == null ? "" : origin));
    }

    // Deny any in-flight permission before we replace it (a new prompt arriving shouldn't strand the old).
    private void clearPendingPermission() {
        if (pendingPermission != null) { try { pendingPermission.deny(); } catch (Throwable ignored) {} pendingPermission = null; }
        if (pendingGeo != null) { try { pendingGeo.invoke(pendingGeoOrigin, false, false); } catch (Throwable ignored) {} pendingGeo = null; pendingGeoOrigin = null; }
    }

    // App's response to the pending permission prompt. grant=true allows exactly what the page asked
    // for; the page's getUserMedia/geolocation call proceeds (or fails) accordingly.
    public void respondPermission(final boolean grant) {
        runOnUi(new Runnable() {
            @Override public void run() {
                try {
                    if (pendingPermission != null) {
                        android.webkit.PermissionRequest r = pendingPermission;
                        pendingPermission = null;
                        if (grant) r.grant(r.getResources()); else r.deny();
                    } else if (pendingGeo != null) {
                        android.webkit.GeolocationPermissions.Callback cb = pendingGeo;
                        String origin = pendingGeoOrigin;
                        pendingGeo = null; pendingGeoOrigin = null;
                        cb.invoke(origin, grant, false); // retain=false: ask again next time
                    }
                } catch (Throwable t) { Log.e(TAG, "respondPermission failed", t); }
            }
        });
    }

    // Hold an SSL cert error and surface it (payload: primaryErrorCode SEP url). primaryErrorCode is
    // SslError.getPrimaryError() (0=notyetvalid,1=expired,2=idmismatch,3=untrusted,4=dateinvalid,5=invalid).
    private void holdSslError(android.webkit.SslErrorHandler handler, android.net.http.SslError error) {
        if (pendingSsl != null) { try { pendingSsl.cancel(); } catch (Throwable ignored) {} } // shouldn't happen
        pendingSsl = handler;
        int code = error != null ? error.getPrimaryError() : -1;
        String url = error != null && error.getUrl() != null ? error.getUrl() : "";
        Log.w(TAG, "onReceivedSslError primary=" + code + " " + url);
        // NB: code is an int and SEP a char — `code + SEP` would do integer ADDITION, not string
        // concatenation. String.valueOf(SEP) forces a string join (same as evaluateJavascript()).
        sendUnity("OnSslErrorInternal", code + String.valueOf(SEP) + url);
    }

    // App's decision on the pending SSL error. proceed=true ignores the cert error and continues the
    // load (use sparingly — the cert is untrusted). Otherwise the load is cancelled.
    public void respondSslError(final boolean proceed) {
        runOnUi(new Runnable() {
            @Override public void run() {
                android.webkit.SslErrorHandler h = pendingSsl;
                pendingSsl = null;
                if (h == null) return;
                try { if (proceed) h.proceed(); else h.cancel(); }
                catch (Throwable t) { Log.e(TAG, "respondSslError failed", t); }
            }
        });
    }

    // Hold an HTTP auth challenge and surface it (payload: host SEP realm).
    private void holdHttpAuth(android.webkit.HttpAuthHandler handler, String host, String realm) {
        if (pendingAuth != null) { try { pendingAuth.cancel(); } catch (Throwable ignored) {} } // shouldn't happen
        pendingAuth = handler;
        Log.i(TAG, "onReceivedHttpAuthRequest host=" + host + " realm=" + realm);
        sendUnity("OnHttpAuthInternal", (host == null ? "" : host) + SEP + (realm == null ? "" : realm));
    }

    // App's response to the pending HTTP auth challenge: proceed with username/password, else cancel
    // (the request fails). Resolves the paused load.
    public void respondHttpAuth(final boolean proceed, final String user, final String pass) {
        runOnUi(new Runnable() {
            @Override public void run() {
                android.webkit.HttpAuthHandler h = pendingAuth;
                pendingAuth = null;
                if (h == null) return;
                try { if (proceed) h.proceed(user == null ? "" : user, pass == null ? "" : pass); else h.cancel(); }
                catch (Throwable t) { Log.e(TAG, "respondHttpAuth failed", t); }
            }
        });
    }

    // Hold a file-chooser request and surface it (payload: acceptTypes(comma) SEP multiple(1/0) SEP title).
    // Runs on the UI thread (WebChromeClient callback). Returns true so the WebView shows no native UI.
    private boolean holdFileChooser(android.webkit.ValueCallback<android.net.Uri[]> cb, WebChromeClient.FileChooserParams params) {
        if (pendingFileChooser != null) { try { pendingFileChooser.onReceiveValue(null); } catch (Throwable ignored) {} } // unblock the old input
        pendingFileChooser = cb;
        String accept = "";
        boolean multiple = false;
        String title = "";
        if (params != null) {
            String[] at = params.getAcceptTypes();
            if (at != null) for (String a : at) { if (a == null || a.isEmpty()) continue; accept = accept.isEmpty() ? a : accept + "," + a; }
            multiple = params.getMode() == WebChromeClient.FileChooserParams.MODE_OPEN_MULTIPLE;
            CharSequence t = params.getTitle();
            title = t != null ? t.toString() : "";
        }
        Log.i(TAG, "onShowFileChooser accept=" + accept + " multiple=" + multiple);
        sendUnity("OnFileChooserInternal", accept + SEP + (multiple ? "1" : "0") + SEP + title);
        return true;
    }

    // App's response: a SEP-joined list of file URI strings (file:// or content://, readable by this
    // app) for the chosen files, or empty to cancel. Resolves the page's <input type=file>.
    public void respondFileChooser(final String uris) {
        runOnUi(new Runnable() {
            @Override public void run() {
                android.webkit.ValueCallback<android.net.Uri[]> cb = pendingFileChooser;
                pendingFileChooser = null;
                if (cb == null) return;
                try {
                    if (uris == null || uris.isEmpty()) { cb.onReceiveValue(null); return; }
                    String[] parts = uris.split(String.valueOf(SEP), -1);
                    java.util.ArrayList<android.net.Uri> list = new java.util.ArrayList<>();
                    for (String p : parts) { if (p != null && !p.isEmpty()) list.add(android.net.Uri.parse(p)); }
                    cb.onReceiveValue(list.isEmpty() ? null : list.toArray(new android.net.Uri[0]));
                } catch (Throwable t) {
                    Log.e(TAG, "respondFileChooser failed", t);
                    try { cb.onReceiveValue(null); } catch (Throwable ignored) {}
                }
            }
        });
    }

    // ------------------------------------------------------------------ user-agent / cookies / storage

    // The active User-Agent (cached; see currentUa). Empty until create() runs.
    public String getUserAgent() { return currentUa; }

    // Set the User-Agent (null/empty = reset to the WebView default). Applies on the next navigation.
    public void setUserAgent(final String ua) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                webView.getSettings().setUserAgentString(ua == null || ua.isEmpty() ? null : ua);
                currentUa = webView.getSettings().getUserAgentString(); // re-read (resolves the default)
            }
        });
    }

    // Cookies for a url as a "n=v; n2=v2" string ("" if none). CookieManager is thread-safe.
    public String getCookies(String url) {
        try { String c = android.webkit.CookieManager.getInstance().getCookie(url); return c == null ? "" : c; }
        catch (Throwable t) { Log.e(TAG, "getCookies failed", t); return ""; }
    }

    // Set a cookie for a url (standard Set-Cookie syntax, e.g. "name=value; path=/").
    public void setCookie(String url, String cookie) {
        try {
            android.webkit.CookieManager cm = android.webkit.CookieManager.getInstance();
            cm.setCookie(url, cookie);
            cm.flush();
        } catch (Throwable t) { Log.e(TAG, "setCookie failed", t); }
    }

    // Delete all cookies (all sites — Android's cookie store is process-wide).
    public void clearCookies() {
        try {
            android.webkit.CookieManager cm = android.webkit.CookieManager.getInstance();
            cm.removeAllCookies(null);
            cm.flush();
        } catch (Throwable t) { Log.e(TAG, "clearCookies failed", t); }
    }

    // Clear the HTTP cache (WebView method — must run on the UI thread).
    public void clearCache() {
        runOnUi(new Runnable() { @Override public void run() { if (webView != null) webView.clearCache(true); } });
    }

    // Clear this panel's back/forward history.
    public void clearHistory() {
        runOnUi(new Runnable() { @Override public void run() { if (webView != null) { webView.clearHistory(); pushNavState(); } } });
    }

    // Clear all browsing data: cookies + cache + history + web storage (localStorage/IndexedDB/...).
    // NB: cookies and web storage are process-wide in Android WebView, so this also affects other panels.
    public void clearBrowsingData() {
        clearCookies();
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView != null) { webView.clearCache(true); webView.clearHistory(); pushNavState(); }
                try { android.webkit.WebStorage.getInstance().deleteAllData(); } catch (Throwable ignored) {}
            }
        });
    }

    // Set the URL block-list: a SEP-joined list of substrings; any request URL containing one (case-
    // insensitive) is blocked in shouldInterceptRequest. Empty clears it. Lower-cased here so the
    // per-request match is a plain contains().
    public void setUrlBlockList(String joined) {
        if (joined == null || joined.isEmpty()) { blockSubstrings = new String[0]; Log.i(TAG, "setUrlBlockList: cleared"); return; }
        String[] parts = joined.split(String.valueOf(SEP), -1);
        java.util.ArrayList<String> list = new java.util.ArrayList<>();
        for (String p : parts) { if (p != null && !p.isEmpty()) list.add(p.toLowerCase()); }
        blockSubstrings = list.toArray(new String[0]);
        Log.i(TAG, "setUrlBlockList: " + blockSubstrings.length + " pattern(s)");
    }

    // Register a custom resource: any request URL containing `urlSubstring` (case-insensitive) is served
    // the given body (base64) with content-type `mime`, instead of hitting the network — local content,
    // mock APIs, or bodies for a custom URL scheme, with no server. Re-registering the same substring
    // replaces it. base64 so any content (text or binary) round-trips through JNI safely.
    public void setCustomResource(String urlSubstring, String mime, String base64Body) {
        if (urlSubstring == null || urlSubstring.isEmpty()) return;
        byte[] body;
        try { body = android.util.Base64.decode(base64Body == null ? "" : base64Body, android.util.Base64.DEFAULT); }
        catch (Throwable t) { body = new byte[0]; }
        CustomResource nr = new CustomResource(urlSubstring.toLowerCase(),
                (mime == null || mime.isEmpty()) ? "text/plain" : mime, body);
        java.util.ArrayList<CustomResource> list = new java.util.ArrayList<>();
        for (CustomResource r : customResources) if (!r.match.equals(nr.match)) list.add(r); // replace same key
        list.add(nr);
        customResources = list.toArray(new CustomResource[0]);
        Log.i(TAG, "setCustomResource: '" + urlSubstring + "' (" + nr.mime + ", " + body.length + "B), total=" + customResources.length);
    }

    // Remove all registered custom resources.
    public void clearCustomResources() {
        customResources = new CustomResource[0];
        Log.i(TAG, "clearCustomResources");
    }

    // Stop the current page load (the "X" while loading).
    public void stopLoading() {
        runOnUi(new Runnable() { @Override public void run() { if (webView != null) webView.stopLoading(); } });
    }

    // Text zoom as a percent (100 = default; e.g. 150 = larger text). Clamped to >= 1.
    public void setTextZoom(final int percent) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView != null) { webView.getSettings().setTextZoom(percent < 1 ? 100 : percent); requestFrame(); }
            }
        });
    }

    // Allow media (e.g. TTS audio) to play without a user gesture. Off by default (the WebView requires a
    // gesture, per Chromium's autoplay policy) so ordinary browsing can't autoplay ads; a host can enable it
    // per-instance for a trusted surface (e.g. a local result page it fully controls).
    public void setMediaAutoplay(final boolean allow) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView != null) webView.getSettings().setMediaPlaybackRequiresUserGesture(!allow);
            }
        });
    }

    // Highlight all matches of text (empty clears). Results arrive via the find listener.
    public void findInPage(final String text) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                if (text == null || text.isEmpty()) { webView.clearMatches(); requestFrame(); }
                else webView.findAllAsync(text);
            }
        });
    }

    // Advance to the next (forward=true) / previous match of the current find.
    public void findNext(final boolean forward) {
        runOnUi(new Runnable() { @Override public void run() { if (webView != null) { webView.findNext(forward); requestFrame(); } } });
    }

    // Clear find highlights.
    public void clearFindMatches() {
        runOnUi(new Runnable() { @Override public void run() { if (webView != null) { webView.clearMatches(); requestFrame(); } } });
    }

    // ------------------------------------------------------------------ text input
    // Insert text into the focused element via JS (no system IME — that can't show on a virtual
    // display). Handles input/textarea (at the caret) and contenteditable.
    public void sendText(final String text) {
        if (text == null) return;
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                String js =
                    "(function(t){var e=document.activeElement;if(!e)return;var g=e.tagName;" +
                    "if(g==='INPUT'||g==='TEXTAREA'){var s=e.selectionStart,n=e.selectionEnd;" +
                    "if(s==null){e.value=(e.value||'')+t;}else{var v=e.value||'';" +
                    "e.value=v.slice(0,s)+t+v.slice(n);var p=s+t.length;" +
                    "try{e.selectionStart=e.selectionEnd=p;}catch(_){}}" +
                    "e.dispatchEvent(new Event('input',{bubbles:true}));" +
                    "}else if(e.isContentEditable){document.execCommand('insertText',false,t);}})(" +
                    org.json.JSONObject.quote(text) + ");";
                webView.evaluateJavascript(js, null);
                requestFrame();
            }
        });
    }

    // Dispatch a control key (e.g. Enter to submit, Backspace/Del to edit). Real KeyEvents work
    // for control keys; arbitrary character input should go through sendText() instead.
    public void sendKey(final int keyCode) {
        runOnUi(new Runnable() {
            @Override public void run() {
                View t = inputTarget();
                if (t == null) return;
                long now = SystemClock.uptimeMillis();
                t.dispatchKeyEvent(new KeyEvent(now, now, KeyEvent.ACTION_DOWN, keyCode, 0));
                t.dispatchKeyEvent(new KeyEvent(now, now, KeyEvent.ACTION_UP, keyCode, 0));
                requestFrame();
            }
        });
    }

    // ------------------------------------------------------------------ input
    // nx, ny are normalized 0..1 with origin at the BOTTOM-LEFT (UV space).
    //
    // We inject two pointer kinds:
    //  - PRESS / DRAG -> TOUCH events (dispatchTouchEvent). This is the only injection path Android
    //    lets an app use that Chromium turns into real web input: a tap is a click; a drag drags the
    //    element under it (sliders, video scrubbers, selection handles) and, on non-interactive
    //    content, scrolls — same as a phone. The page's own scroll coexists with our wheel path.
    //  - HOVER -> a MOUSE move (dispatchGenericMotionEvent) so :hover / link highlights work.
    // We tried full mouse injection (SOURCE_MOUSE + BUTTON_PRIMARY) so a drag would never scroll, but
    // Android won't let an app synthesize the ACTION_BUTTON_PRESS that Chromium needs to register a
    // mouse button — mouse clicks/selection produced NO web events (verified on device). Touch it is.

    public void pointerDown(final float nx, final float ny) {
        downTime = SystemClock.uptimeMillis();
        dispatchTouch(MotionEvent.ACTION_DOWN, nx, ny);
        requestFrame();
    }

    public void pointerMove(final float nx, final float ny) {
        dispatchTouch(MotionEvent.ACTION_MOVE, nx, ny);
        requestFrame();
    }

    public void pointerUp(final float nx, final float ny) {
        dispatchTouch(MotionEvent.ACTION_UP, nx, ny);
        requestFrame();
    }

    // Mouse hover (no button) so :hover / link-highlight / hover-menus work. Called while the ray
    // points at the panel without the trigger held.
    public void pointerHover(final float nx, final float ny) {
        dispatchHover(MotionEvent.ACTION_HOVER_MOVE, nx, ny);
        requestFrame();
    }

    // The pointer left the panel — clear :hover (mouse exited the view) and the reported hover kind.
    public void pointerHoverExit(final float nx, final float ny) {
        // Clear the page-side hover kind FIRST: dispatchHover silently drops the event when there's no
        // input target or the point lands on the fullscreen bars, and Unity must never be left holding
        // a stale kind (a stuck reticle / buzzing hand) just because the exit event went missing.
        clearHoverKind();
        dispatchHover(MotionEvent.ACTION_HOVER_EXIT, nx, ny);
        requestFrame();
    }

    // Ask the hover hook to report None, cancelling any report queued for the next animation frame.
    private void clearHoverKind() {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView != null)
                    webView.evaluateJavascript("window.__owvHoverClear&&window.__owvHoverClear()", null);
            }
        });
    }

    public void scrollBy(final float dx, final float dy) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                // Clamp to the real page bounds [0, scrollRange - viewport]: lower bound stops
                // scrolling above the top (blank above); upper bound stops over-scroll past the
                // bottom into empty space. computeVerticalScrollRange() (via CaptureWebView) is the
                // WebView's own content size in getScrollY()'s units — accurate, unlike getContentHeight().
                int targetX = Math.max(0, webView.getScrollX() + Math.round(dx));
                int targetY = Math.max(0, webView.getScrollY() + Math.round(dy));
                if (webView instanceof CaptureWebView) {
                    CaptureWebView cwv = (CaptureWebView) webView;
                    int maxY = Math.max(0, cwv.verticalScrollRangePx() - webView.getHeight());
                    int maxX = Math.max(0, cwv.horizontalScrollRangePx() - webView.getWidth());
                    if (targetY > maxY) targetY = maxY;
                    if (targetX > maxX) targetX = maxX;
                }
                webView.scrollTo(targetX, targetY);
                requestFrame();
            }
        });
    }

    // Scroll like a real mouse wheel AT the pointer's hit point, so the browser scrolls whatever
    // scrollable element is under it (the page, a nested overflow div, a scrollable iframe, the video
    // controls' playback-speed menu, ...) — not just the page. nx/ny are normalized 0..1, bottom-left
    // origin. dyPixels is our page-pixel delta; AXIS_VSCROLL wants wheel detents, and the browser
    // applies its own clamping/scroll factor. Sign: positive detent scrolls content toward the top.
    public void scrollWheel(final float nx, final float ny, final float dyPixels) {
        final int px = Math.round(clamp01(nx) * width);
        final int py = Math.round((1f - clamp01(ny)) * height);
        runOnUi(new Runnable() {
            @Override public void run() {
                View t = inputTarget();
                if (t == null || !toTargetLocal(t, px, py)) return; // dropped if on the fullscreen bars
                long now = SystemClock.uptimeMillis();
                MotionEvent.PointerProperties pp = new MotionEvent.PointerProperties();
                pp.id = 0; pp.toolType = MotionEvent.TOOL_TYPE_MOUSE;
                MotionEvent.PointerCoords pc = new MotionEvent.PointerCoords();
                pc.x = fsTmp.x; pc.y = fsTmp.y;
                pc.setAxisValue(MotionEvent.AXIS_VSCROLL, -dyPixels / 60f); // ~60px page-delta per detent
                MotionEvent ev = MotionEvent.obtain(now, now, MotionEvent.ACTION_SCROLL, 1,
                        new MotionEvent.PointerProperties[]{pp}, new MotionEvent.PointerCoords[]{pc},
                        0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_MOUSE, 0);
                t.dispatchGenericMotionEvent(ev);
                ev.recycle();
                requestFrame();
            }
        });
    }

    // Engine-native scrolling: drive a synthetic finger pan so Chromium does the real kinetic scroll
    // AND fling itself (native deceleration curve, nested scrollers/iframes, overscroll) — no momentum
    // simulation, no magic scroll factor. A session is ACTION_DOWN .. ACTION_MOVE.. ; the velocity of
    // the recent moves is what Chromium flings on the final ACTION_UP (scrollTouchEnd). nx/ny is the
    // ray's hit point on the FIRST call (so the element under the pointer captures the scroll);
    // dxPixels/dyPixels is the content scroll delta this frame (dy>0 scrolls content down) — the finger
    // moves opposite to the content. The finger is allowed to travel past the panel bounds: once a view
    // owns a gesture, Android keeps delivering it out-of-bounds MOVEs (like dragging off a phone's edge),
    // so a long scroll needs no "re-grab" — which would re-arm the touch-slop dead-zone (stutter) and
    // drop a stray DOWN on page content (phantom taps).
    public void scrollTouch(final float nx, final float ny, final float dxPixels, final float dyPixels) {
        final int ax = Math.round(clamp01(nx) * width);
        final int ay = Math.round((1f - clamp01(ny)) * height);
        runOnUi(new Runnable() {
            @Override public void run() {
                View t = inputTarget();
                if (t == null) return;
                long now = SystemClock.uptimeMillis();
                if (!touchScrolling) {
                    if (!toTargetLocal(t, ax, ay)) return; // anchor off the fullscreen bars -> skip
                    scrollFingerX = fsTmp.x; scrollFingerY = fsTmp.y;
                    scrollStartX = scrollFingerX; scrollStartY = scrollFingerY;
                    scrollDownTime = now;
                    nestedScrollActive = false;
                    sendTouch(t, MotionEvent.ACTION_DOWN, scrollFingerX, scrollFingerY, now);
                    touchScrolling = true;
                    // Async: if the hit point is over an overflow:hidden/clip nested scroller, this flips
                    // nestedScrollActive on and CANCELs the native touch (a frame or two later).
                    probeNestedScroller(nx, ny);
                }
                if (nestedScrollActive) {
                    jsScrollNested(dyPixels); // JS scrollTop on the captured container (native can't scroll it)
                } else {
                    // Finger moves opposite to the content (drag up -> content scrolls down); may go
                    // out of bounds, which is fine for an owned gesture.
                    scrollFingerX -= dxPixels;
                    scrollFingerY -= dyPixels;
                    sendTouch(t, MotionEvent.ACTION_MOVE, scrollFingerX, scrollFingerY, now);
                }
                requestFrame();
            }
        });
    }

    // End the touch-scroll session. If the current segment actually moved (> tap slop) we send
    // ACTION_UP, which Chromium turns into a scroll-end + fling from the gesture velocity. If it barely
    // moved, ACTION_UP would be read as a TAP (click) on whatever's under the finger — the synthetic
    // re-grab DOWN sits on page content (a video thumbnail etc.) — so we send ACTION_CANCEL instead:
    // no phantom click, and a sub-slop gesture has no meaningful fling to lose anyway.
    public void scrollTouchEnd() {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (!touchScrolling) return;
                touchScrolling = false;
                if (nestedScrollActive) {
                    // JS-scroll gesture: the native touch was already CANCELed when we diverted, so there's
                    // no finger to lift — just drop the captured container reference.
                    nestedScrollActive = false;
                    if (webView != null) webView.evaluateJavascript("window.__owvScr=null;", null);
                    requestFrame();
                    return;
                }
                View t = inputTarget();
                if (t != null) {
                    // NET displacement from the down point — if the finger is still within slop, it never
                    // scrolled (or wobbled and returned), so an ACTION_UP would read as a tap: CANCEL it.
                    float net = Math.abs(scrollFingerX - scrollStartX) + Math.abs(scrollFingerY - scrollStartY);
                    int action = net >= SCROLL_TAP_SLOP ? MotionEvent.ACTION_UP : MotionEvent.ACTION_CANCEL;
                    sendTouch(t, action, scrollFingerX, scrollFingerY, SystemClock.uptimeMillis());
                }
                requestFrame();
            }
        });
    }

    private void sendTouch(View t, int action, float x, float y, long eventTime) {
        MotionEvent ev = MotionEvent.obtain(scrollDownTime, eventTime, action, x, y, 0);
        t.dispatchTouchEvent(ev);
        ev.recycle();
    }

    // At the scroll point, find the nearest ancestor that overflows its box (scrollHeight > clientHeight)
    // but is overflow:hidden/clip — a container the browser will NOT touch-scroll (e.g. m.youtube.com's
    // engagement-panel-container, scrolled by YouTube's own JS). If found, stash it as window.__owvScr and
    // (on the UI thread) flip nestedScrollActive on + CANCEL the native touch so the rest of the gesture is
    // driven by jsScrollNested. A real auto/scroll container or the page itself returns "native" — those
    // keep the native finger-pan (kinetic fling). nx/ny are bottom-left UV, resolved via visualViewport.
    private void probeNestedScroller(final float nx, final float ny) {
        if (webView == null) return;
        String js =
            "(function(){try{var vv=window.visualViewport;var ox=vv?vv.offsetLeft:0,oy=vv?vv.offsetTop:0," +
            "vw=vv?vv.width:innerWidth,vh=vv?vv.height:innerHeight;" +
            "var x=Math.round(ox+" + clamp01(nx) + "*vw),y=Math.round(oy+" + (1f - clamp01(ny)) + "*vh);" +
            "var el=document.elementFromPoint(x,y);if(!el)return 'native';" +
            "var n=el;while(n&&n!==document.body&&n!==document.documentElement){" +
            "if(n.scrollHeight>n.clientHeight+2){var oy2=getComputedStyle(n).overflowY;" +
            "if(oy2==='hidden'||oy2==='clip'){window.__owvScr=n;return 'js sh='+n.scrollHeight+'/ch='+n.clientHeight;}" +
            "return 'native';}n=n.parentElement;}return 'native';" +
            "}catch(e){return 'native:'+e}})()";
        webView.evaluateJavascript(js, new android.webkit.ValueCallback<String>() {
            @Override public void onReceiveValue(String s) {
                String r = unquoteJs(s);
                if (r != null && r.startsWith("js") && touchScrolling) {
                    nestedScrollActive = true;
                    View t = inputTarget();
                    if (t != null) // drop the native finger so it doesn't also drag/click the panel
                        sendTouch(t, MotionEvent.ACTION_CANCEL, scrollFingerX, scrollFingerY, SystemClock.uptimeMillis());
                }
            }
        });
    }

    // Scroll the captured nested overflow:hidden container by dyPixels via JS scrollTop (matches the native
    // path's sign: the finger moves opposite the content, so scrollTop advances by the page-pixel delta).
    private void jsScrollNested(final float dyPixels) {
        if (webView == null) return;
        webView.evaluateJavascript(
            "(function(){var e=window.__owvScr;if(e)e.scrollTop+=(" + dyPixels + ");})()", null);
    }

    // Zoom toward the aim point (nx/ny, the ray hit point). Uses the WebView's programmatic page-zoom
    // (zoomBy) rather than a synthesized two-finger pinch: a real pinch puts fingers on page content,
    // so interactive elements (video players, scroll containers) capture the gesture and zoom never
    // engages — exactly like a phone, where you can't pinch-zoom over a video. zoomBy zooms the whole
    // page directly, so it works uniformly everywhere. factor is the per-call multiplier (>1 in, <1
    // out). FORCE_ZOOM_JS has lifted per-page user-scalable caps so this isn't clamped to 1x.
    // Focal correctness: zoomBy alone keeps the viewport CENTRE fixed, so we then scrollTo the offset
    // that pins the page-point under the aim point — content point (scroll+focal) lands back under the
    // focal after scaling: newScroll = (scroll + focal) * f - focal.
    public void zoomBy(final float nx, final float ny, final float factor) {
        final int fx = Math.round(clamp01(nx) * width);
        final int fy = Math.round((1f - clamp01(ny)) * height);
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                float f = factor < 0.5f ? 0.5f : (factor > 2f ? 2f : factor); // sane per-call clamp
                // Settled page scale (reflects prior frames' zoom). If a same-direction zoom request
                // isn't moving it, we're pinned at a zoom limit and zoomBy is a no-op this frame — so we
                // must NOT scroll-compensate (doing so with f<1 would march the scroll to the top, and
                // f>1 toward the bottom). getScale() across frames avoids relying on zoomBy being sync.
                float scale = webView.getScale();
                boolean atLimit = zoomPrevScale > 0f
                        && ((f < 1f && scale >= zoomPrevScale - 0.002f)   // asked to zoom out, didn't shrink
                         || (f > 1f && scale <= zoomPrevScale + 0.002f));  // asked to zoom in, didn't grow
                zoomPrevScale = scale;

                int sx = webView.getScrollX(), sy = webView.getScrollY();
                webView.zoomBy(f);
                if (!atLimit) {
                    int nsx = Math.round((sx + fx) * f - fx);
                    int nsy = Math.round((sy + fy) * f - fy);
                    webView.scrollTo(Math.max(0, nsx), Math.max(0, nsy)); // pin the aim point
                }
                requestFrame();
            }
        });
    }

    // Push the current page-zoom factor (relative to the page's natural 100%) to the app.
    private void reportZoom() {
        float z = baseScale > 0f ? lastScale / baseScale : 1f;
        sendUnity("OnZoomChangedInternal", String.valueOf(z));
    }

    // Set an ABSOLUTE page zoom: z = 1.0 is the page's natural fit (100%), 1.5 = 150%, etc. Computed
    // relative to the live scale via the WebView's only zoom lever (zoomBy), clamped to the page limits;
    // onScaleChanged then reports the achieved factor. Centered (no aim point) — it's a UI-control zoom.
    public void setPageZoom(final float z) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                float bs = baseScale > 0f ? baseScale : webView.getScale();
                float cs = lastScale > 0f ? lastScale : webView.getScale();
                if (bs <= 0f || cs <= 0f) return;
                float target = z * bs;
                float f = target / cs;
                if (f < 0.02f) f = 0.02f; else if (f > 50f) f = 50f;
                webView.zoomBy(f);
                requestFrame();
            }
        });
    }

    // Reset page zoom to the page's natural 100%.
    public void resetPageZoom() { setPageZoom(1f); }

    // Current page-zoom factor (1.0 = 100%), for a synchronous read if the app prefers polling to the event.
    public float getPageZoom() { return baseScale > 0f ? lastScale / baseScale : 1f; }

    // The view that should receive pointer/key input: the HTML5-fullscreen view while one is up (its
    // controls live there, not in the now-hidden webView), otherwise the webView. The fullscreen view
    // is letterboxed to a centered sub-rectangle, so pointer coords are translated via toTargetLocal().
    private View inputTarget() { return customView != null ? customView : webView; }

    // Translate panel pixel coords (top-left origin, panel width x height) into the input target's
    // local coords, written to fsTmp. Identity for the webView (fills the panel). For a letterboxed
    // fullscreen view, subtracts the centering offset; returns false if the point lands on the black
    // bars (outside the video), so the caller drops the event. UI thread only (reads fs* + fsTmp).
    private boolean toTargetLocal(View t, int px, int py) {
        if (t == customView && fsViewW > 0 && fsViewH > 0) {
            int lx = px - fsViewLeft, ly = py - fsViewTop;
            if (lx < 0 || ly < 0 || lx > fsViewW || ly > fsViewH) return false;
            fsTmp.set(lx, ly);
            return true;
        }
        fsTmp.set(px, py);
        return true;
    }

    // Dispatch a touchscreen pointer event (down/move/up) — the supported path Chromium turns into web
    // input (tap=click, drag=touch-drag). downTime ties move/up to the originating down.
    private void dispatchTouch(final int action, final float nx, final float ny) {
        final int px = Math.round(clamp01(nx) * width);
        final int py = Math.round((1f - clamp01(ny)) * height);
        runOnUi(new Runnable() {
            @Override public void run() {
                View t = inputTarget();
                if (t == null || !toTargetLocal(t, px, py)) return; // dropped if on the fullscreen bars
                long now = SystemClock.uptimeMillis();
                MotionEvent ev = MotionEvent.obtain(downTime, now, action, fsTmp.x, fsTmp.y, 0);
                t.dispatchTouchEvent(ev);
                ev.recycle();
            }
        });
    }

    // Dispatch a mouse hover event (no button) — ACTION_HOVER_MOVE/ENTER/EXIT. Goes through the
    // generic-motion path (onHoverEvent), so the page sees a moving cursor and updates :hover.
    private void dispatchHover(final int action, final float nx, final float ny) {
        final int px = Math.round(clamp01(nx) * width);
        final int py = Math.round((1f - clamp01(ny)) * height);
        runOnUi(new Runnable() {
            @Override public void run() {
                View t = inputTarget();
                if (t == null || !toTargetLocal(t, px, py)) return; // dropped if on the fullscreen bars
                long now = SystemClock.uptimeMillis();
                MotionEvent.PointerProperties pp = new MotionEvent.PointerProperties();
                pp.id = 0; pp.toolType = MotionEvent.TOOL_TYPE_MOUSE;
                MotionEvent.PointerCoords pc = new MotionEvent.PointerCoords();
                pc.x = fsTmp.x; pc.y = fsTmp.y;
                MotionEvent ev = MotionEvent.obtain(now, now, action, 1,
                        new MotionEvent.PointerProperties[]{pp}, new MotionEvent.PointerCoords[]{pc},
                        0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_MOUSE, 0);
                t.dispatchGenericMotionEvent(ev);
                ev.recycle();
            }
        });
    }

    // ------------------------------------------------------------------ JavaScript

    public void evaluateJavascript(final int id, final String js) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) { sendUnity("OnJsResultInternal", id + String.valueOf(SEP) + "null"); return; }
                webView.evaluateJavascript(js, value ->
                        sendUnity("OnJsResultInternal", id + String.valueOf(SEP) + (value == null ? "null" : value)));
            }
        });
    }

    private class JsBridge {
        @JavascriptInterface
        public void postMessage(String message) {
            sendUnity("OnMessageInternal", message == null ? "" : message);
        }
        @JavascriptInterface
        public void onFocusChanged(boolean focused) {
            sendUnity("OnInputFocusChangedInternal", focused ? "1" : "0");
        }
        @JavascriptInterface
        public void onHoverChanged(String kind, String url) {
            sendUnity("OnHoverChangedInternal",
                    (kind == null ? "None" : kind) + String.valueOf(SEP) + (url == null ? "" : url));
        }
    }

    // Installed after each page load: reports when an editable element gains/loses focus, so the
    // consumer knows when to show/hide a keyboard. Calls into the OpenWebViewNative JS interface.
    private static final String FOCUS_HOOK_JS =
        "(function(){if(window.__owvFocus)return;window.__owvFocus=1;" +
        "function ed(t){if(!t)return false;var n=t.tagName;if(n==='TEXTAREA')return true;" +
        "if(t.isContentEditable)return true;if(n==='INPUT'){var ty=(t.type||'text').toLowerCase();" +
        "return ['button','submit','reset','checkbox','radio','file','range','color','image','hidden'].indexOf(ty)<0;}" +
        "return false;}" +
        "document.addEventListener('focusin',function(e){if(ed(e.target))OpenWebViewNative.onFocusChanged(true);},true);" +
        "document.addEventListener('focusout',function(e){if(ed(e.target))OpenWebViewNative.onFocusChanged(false);},true);})();";

    // Installed after each page load: reports the KIND of element under the pointer, so XR code can
    // drive haptics, reticle shape and link previews. Fully event-driven (mouseover/mouseout) — no
    // per-frame polling and no DOM mutation, so it never forces a repaint on hover.
    //
    // Classification is tiered: (1) semantic — element or ARIA role; (2) attributes (onclick, tabindex,
    // draggable, aria-haspopup); (3) a pointer cursor as a LAST RESORT, with html/body never supplying
    // it. A link is reported with its resolved absolute href. `disabled`/`aria-disabled` yields None,
    // so dead controls don't buzz. Reports are coalesced to one per animation frame and sent only when
    // (kind, url) actually changes. __owvHoverClear() lets the native side force None on exit.
    private static final String HOVER_HOOK_JS =
        "(function(){if(window.__owvHover)return;window.__owvHover=1;" +
        "var lastK='',lastU='',pending=null,raf=0;" +
        "function has(t,a){return !!(t.hasAttribute&&t.hasAttribute(a));}" +
        "function role(t){var r=t.getAttribute&&t.getAttribute('role');return r?r.toLowerCase():'';}" +
        // An INPUT is editable only for text-like types; checkbox/radio/range/etc. are controls.
        "function textInput(t){var ty=(t.type||'text').toLowerCase();" +
        "return ['button','submit','reset','checkbox','radio','file','range','color','image','hidden'," +
        "'date','time','datetime-local','month','week'].indexOf(ty)<0;}" +
        "function editable(t){var n=t.tagName;if(n==='TEXTAREA')return true;" +
        "if(t.isContentEditable)return true;if(n==='INPUT')return textInput(t);" +
        "var r=role(t);return r==='textbox'||r==='searchbox'||r==='combobox';}" +
        "function frame(t){var n=t.tagName;return n==='IFRAME'||n==='FRAME'||n==='OBJECT'||n==='EMBED';}" +
        "var CROLES=['button','link','tab','menuitem','checkbox','radio','option','switch'];" +
        "function control(t){var n=t.tagName;if(n==='BUTTON'||n==='SELECT'||n==='SUMMARY')return true;" +
        "if(n==='LABEL'&&has(t,'for'))return true;if(n==='VIDEO'&&has(t,'controls'))return true;" +
        "if(n==='INPUT')return !textInput(t);return CROLES.indexOf(role(t))>=0;}" +
        "function attrControl(t){return has(t,'onclick')||has(t,'tabindex')||has(t,'draggable')||has(t,'aria-haspopup');}" +
        "function dead(t){return t.disabled===true||(t.getAttribute&&t.getAttribute('aria-disabled')==='true');}" +
        // `cursor` inherits, so a pointer cursor on body/html would make EVERY descendant look like a
        // control. When the page does that the tier can't tell an element from decoration — so drop the
        // tier entirely rather than guess.
        "function cursorTier(){try{return getComputedStyle(document.body).cursor!=='pointer'&&" +
        "getComputedStyle(document.documentElement).cursor!=='pointer';}catch(e){return false;}}" +
        // Walk up from the target: nearest semantic wins; a pointer cursor is only consulted when nothing
        // semantic or attribute-based was found anywhere in the chain (so a Link inside a div that merely
        // has a click handler still reports as Link).
        "function classify(t){if(!t||t.nodeType!==1)return null;var n=t,sem=null,cand=null,cur=null;" +
        "while(n&&n.nodeType===1&&n.tagName!=='HTML'){" +
        "if(dead(n))return {k:'None',u:''};" +
        "if(n.tagName==='A'&&has(n,'href')){if(!sem)sem={k:'Link',u:n.href||''};}" +
        "else if(editable(n)){if(!sem)sem={k:'Editable',u:''};}" +
        "else if(frame(n)){if(!sem)sem={k:'Frame',u:''};}" +
        "else if(control(n)){if(!sem)sem={k:'Control',u:''};}" +
        "else if(!cand&&attrControl(n))cand={k:'Control',u:''};" +
        "if(!sem&&!cand&&!cur&&n.tagName!=='BODY'){try{if(getComputedStyle(n).cursor==='pointer')cur={k:'Control',u:''};}catch(e){}}" +
        "n=n.parentElement;}" +
        "if(sem)return sem;if(cand)return cand;if(cur&&cursorTier())return cur;return {k:'None',u:''};}" +
        "function send(k,u){if(k===lastK&&u===lastU)return;lastK=k;lastU=u;" +
        "try{OpenWebViewNative.onHoverChanged(k,u||'');}catch(e){}}" +
        "function flush(){raf=0;if(pending){var p=pending;pending=null;send(p.k,p.u);}}" +
        "function queue(k,u){pending={k:k,u:u};if(!raf)raf=requestAnimationFrame(flush);}" +
        "document.addEventListener('mouseover',function(e){var c=classify(e.target);if(c)queue(c.k,c.u);},true);" +
        // Chromium emits a null-relatedTarget mouseout on our own synthetic hover re-dispatches, at a point
        // still inside the viewport — treating that as an exit causes a Link/None flicker one frame apart
        // (and a double haptic). Panel exits are already cleared natively via __owvHoverClear, so only a
        // point genuinely outside the viewport counts here.
        "function outside(e){var w=window.innerWidth||document.documentElement.clientWidth," +
        "h=window.innerHeight||document.documentElement.clientHeight;" +
        "return e.clientX<0||e.clientY<0||e.clientX>=w||e.clientY>=h;}" +
        "document.addEventListener('mouseout',function(e){if(e.relatedTarget||!outside(e))return;" +
        "pending=null;queue('None','');},true);" +
        "window.__owvHoverClear=function(){pending=null;send('None','');};" +
        "})();";

    // Link-agnostic text selection driven entirely in JS (no synthetic touch — so dragging across a
    // hyperlink selects its text instead of the <a> swallowing the gesture). __owvSelect(nx0,ny0,nx1,ny1)
    // takes two panel-normalized points (ny from the TOP), resolves them to caret ranges via
    // caretRangeFromPoint, and sets window.getSelection() to the range between them (ordered). Uses
    // visualViewport so the mapping is correct while the page is pinch-zoomed (offset+size in CSS px).
    private static final String SELECT_RANGE_JS =
        "(function(){if(window.__owvSelect)return;" +
        "function pt(nx,ny){var vv=window.visualViewport;" +
        "var ox=vv?vv.offsetLeft:0,oy=vv?vv.offsetTop:0,vw=vv?vv.width:innerWidth,vh=vv?vv.height:innerHeight;" +
        "return document.caretRangeFromPoint(ox+nx*vw,oy+ny*vh);}" +
        "window.__owvSelect=function(nx0,ny0,nx1,ny1){try{" +
        "var r0=pt(nx0,ny0),r1=pt(nx1,ny1);if(!r0||!r1)return;" +
        "var range=document.createRange();" +
        "if(r0.compareBoundaryPoints(Range.START_TO_START,r1)<=0){" +
        "range.setStart(r0.startContainer,r0.startOffset);range.setEnd(r1.startContainer,r1.startOffset);}" +
        "else{range.setStart(r1.startContainer,r1.startOffset);range.setEnd(r0.startContainer,r0.startOffset);}" +
        "var s=window.getSelection();s.removeAllRanges();s.addRange(range);}catch(e){}};" +
        "window.__owvClearSel=function(){try{window.getSelection().removeAllRanges();}catch(e){}};})();";

    // Intrinsic size of the fullscreen video, as "vw,vh" (or "" if none/unknown). Prefers the video
    // inside the fullscreen element (YouTube fullscreens a DIV containing the <video>); falls back to
    // the first video. Used to letterbox the fullscreen custom view to the right aspect ratio.
    private static final String FS_ASPECT_JS =
        "(function(){try{var fe=document.fullscreenElement||document.webkitFullscreenElement;" +
        "var v=fe?(fe.matches&&fe.matches('video')?fe:fe.querySelector('video')):document.querySelector('video');" +
        "return v&&v.videoWidth>0?(v.videoWidth+','+v.videoHeight):'';}catch(e){return '';}})();";

    // Force-enable pinch-zoom on every page (like Chrome's "Force enable zoom" accessibility setting):
    // rewrite the viewport meta's user-scalable=no / maximum-scale cap so the page can't suppress zoom.
    // A light MutationObserver on <head> re-applies it if the page (re)sets a restrictive viewport (SPAs).
    // The `if(nc!==c)` guard means it only writes when something is restrictive, so it can't self-loop.
    private static final String FORCE_ZOOM_JS =
        "(function(){if(window.__owvZoom)return;window.__owvZoom=1;" +
        "function fix(){var m=document.querySelector('meta[name=\"viewport\"]');" +
        "if(!m){m=document.createElement('meta');m.setAttribute('name','viewport');" +
        "(document.head||document.documentElement).appendChild(m);}" +
        "var c=m.getAttribute('content')||'width=device-width, initial-scale=1';" +
        "var nc=c.replace(/user-scalable\\s*=\\s*(no|0)/gi,'user-scalable=yes')" +
        ".replace(/maximum-scale\\s*=\\s*[0-9.]+/gi,'maximum-scale=10');" +
        "if(!/user-scalable/i.test(nc))nc+=',user-scalable=yes';" +
        "if(!/maximum-scale/i.test(nc))nc+=',maximum-scale=10';" +
        "if(nc!==c)m.setAttribute('content',nc);}" +
        "fix();try{var mo=new MutationObserver(fix);" +
        "mo.observe(document.head||document.documentElement," +
        "{childList:true,subtree:true,attributes:true,attributeFilter:['content']});}catch(e){}})();";

    // A native <select> dropdown opens a popup window anchored to the (invisible, flat) activity
    // window, which steals input focus and freezes the panel in VR. This shim suppresses that native
    // popup (preventDefault on a <select> press) and instead renders an in-page option list that is
    // captured into the texture and driven by the existing pointer. The list is position:ABSOLUTE in
    // DOCUMENT coords (left+pageXOffset / top+pageYOffset) — not fixed — because capture draws the
    // whole document and translates by -scrollY, so document-space coords land in the right viewport
    // slice and match how touches are hit-tested. Single-select: tap an option sets selectedIndex and
    // closes. Multi-select (<select multiple>): tap toggles option.selected and stays open; close by
    // tapping outside / scrolling. Both fire input+change. (date/color pickers are separate — TBD.)
    private static final String SELECT_SHIM_JS =
        "(function(){if(window.__owvSel)return;window.__owvSel=1;" +
        "var ov=null,cur=null;" +
        "function close(){if(ov&&ov.parentNode)ov.parentNode.removeChild(ov);ov=null;cur=null;}" +
        "function build(sel){" +
        "var r=sel.getBoundingClientRect(),sx=window.pageXOffset,sy=window.pageYOffset;" +
        "var d=document.createElement('div'),s=d.style;" +
        "s.position='absolute';s.left=(r.left+sx)+'px';s.top=(r.bottom+sy)+'px';" +
        "s.minWidth=r.width+'px';s.maxWidth='90vw';s.maxHeight=Math.round(innerHeight*0.6)+'px';" +
        "s.overflowY='auto';s.background='#fff';s.color='#111';s.border='1px solid #999';" +
        "s.borderRadius='4px';s.boxShadow='0 4px 16px rgba(0,0,0,.35)';s.zIndex='2147483647';" +
        "s.font='16px/1.25 sans-serif';" +
        "var o=sel.options;for(var i=0;i<o.length;i++){(function(op,idx){" +
        "var it=document.createElement('div'),t=it.style;it.textContent=(op.label||op.text||'');" +
        "t.padding='12px 16px';t.whiteSpace='nowrap';t.borderBottom='1px solid #eee';" +
        "if(op.disabled){t.color='#aaa';}else{t.cursor='pointer';}" +
        "if(sel.multiple?op.selected:(idx===sel.selectedIndex)){t.background='#d8e6ff';t.fontWeight='600';}" +
        "if(!op.disabled){it.addEventListener('click',function(e){e.preventDefault();e.stopPropagation();" +
        "if(sel.multiple){op.selected=!op.selected;t.background=op.selected?'#d8e6ff':'';t.fontWeight=op.selected?'600':'';" +
        "sel.dispatchEvent(new Event('input',{bubbles:true}));sel.dispatchEvent(new Event('change',{bubbles:true}));}" +
        "else{if(sel.selectedIndex!==idx){sel.selectedIndex=idx;" +
        "sel.dispatchEvent(new Event('input',{bubbles:true}));" +
        "sel.dispatchEvent(new Event('change',{bubbles:true}));}close();}},true);}" +
        "d.appendChild(it);})(o[i],i);}" +
        "document.body.appendChild(d);" +
        "var c=d.children[sel.selectedIndex];if(c){d.scrollTop=Math.max(0,c.offsetTop-d.clientHeight/2);}" +
        "var dr=d.getBoundingClientRect();" +
        "if(dr.bottom>innerHeight&&r.top>dr.height){d.style.top=(r.top+sy-dr.height)+'px';}" +
        "return d;}" +
        "function onDown(e){var x=e.target;" +
        "var sel=(x&&x.tagName==='SELECT'&&!x.disabled)?x:null;" +
        "if(sel){e.preventDefault();e.stopPropagation();" +
        "if(cur===sel){close();return;}close();cur=sel;ov=build(sel);return;}" +
        "if(ov&&!ov.contains(x)){close();}}" +
        "document.addEventListener('pointerdown',onDown,true);" +
        "function blk(e){var x=e.target;if(x&&x.tagName==='SELECT'&&!x.disabled)e.preventDefault();}" +
        "document.addEventListener('mousedown',blk,true);" +
        "document.addEventListener('touchstart',blk,true);" +
        "window.addEventListener('scroll',function(e){if(ov&&ov.contains(e.target))return;close();},true);" +
        "window.addEventListener('resize',close,true);})();";

    // ------------------------------------------------------------------ frame delivery

    /**
     * Returns the index of the buffer holding the latest complete frame (and hands ownership of it
     * to the consumer), or -1 if no new frame since the last call. The consumer reads the buffer's
     * bytes via its direct address; the producer will not write this index until the next call.
     */
    public int acquireReadIndex() {
        synchronized (frameLock) {
            if (readyIndex == -1) return -1;
            readIndex = readyIndex;
            readyIndex = -1;
            return readIndex;
        }
    }

    /** The direct ByteBuffer for an index; Unity reads its address once via GetDirectBufferAddress. */
    public ByteBuffer getBuffer(int index) {
        return (buffers != null && index >= 0 && index < buffers.length) ? buffers[index] : null;
    }

    public int getBufferCount() { return BUFFER_COUNT; }

    public int getFrameBytes() { return frameBytes; }

    // The per-panel native import-instance handle (Tier B), for C# to pass to get_current_image_ptr.
    public long getNativeHandle() { return nativeHandle; }

    // Tier A only: periodic software draw at intervalMs (~_captureHz). Tier B is frame-driven via
    // onHwFrame and never posts this loop.
    private final Runnable captureLoop = new Runnable() {
        @Override public void run() {
            captureOnce();
            if (capturing) ui.postDelayed(this, intervalMs);
        }
    };

    /** Force one capture on the next loop tick (after input or page load). */
    private void requestFrame() {
        ui.post(new Runnable() { @Override public void run() { captureOnce(); } });
    }

    private void captureOnce() {
        try {
            if (gpuCompositing) {
                // Tier B: import the latest composited frame. This is a manual single-shot (first
                // frame / requestFrame after input); the steady-state driver is the frame-driven
                // OnImageAvailableListener (onHwFrame).
                importLatestHwFrame();
            } else {
                // Tier A software capture: draw to a software canvas and publish RGBA bytes for Unity
                // to upload.
                if (webView == null || bitmap == null || canvas == null || buffers == null) return;

                // Drain any composited frames so the virtual display's surface doesn't back up
                // (we capture via software draw below, not from the ImageReader).
                if (imageReader != null) {
                    Image img = imageReader.acquireLatestImage();
                    if (img != null) img.close();
                }

                int w;
                synchronized (frameLock) { w = writeIndex; }

                // Pixel copy happens OUTSIDE the lock; buffers[w] is guaranteed not to be the consumer's.
                bitmap.eraseColor(Color.WHITE);
                webView.draw(canvas);
                ByteBuffer dst = buffers[w];
                dst.rewind();
                bitmap.copyPixelsToBuffer(dst); // RGBA byte order for ARGB_8888

                synchronized (frameLock) {
                    readyIndex = w;
                    writeIndex = freeIndex(readyIndex, readIndex);
                }
            }
        } catch (Throwable t) {
            Log.e(TAG, "capture failed", t);
        }
        pollScroll();
    }

    // Tier B: the virtual display has already composited the live page into the AHB-backed reader
    // (no draw() — that's what captures WebGL/<video> and properly-rasterized scroll). Import the
    // latest composited buffer as a VkImage for zero-copy display. acquireLatestImage returns null
    // when no new frame is ready, so we keep showing the last imported one. Called both per-frame
    // from onHwFrame and as a manual single-shot from captureOnce()/requestFrame().
    private void importLatestHwFrame() {
        if (hwReader == null) return;
        Image im = hwReader.acquireLatestImage();
        if (im == null) return;
        try {
            HardwareBuffer hb = im.getHardwareBuffer();
            if (hb != null) {
                // B3b: import this frame's buffer into a VkImage for Unity to sample.
                long ok = nativeImportAhb(nativeHandle, hb);
                if (!hwLogged || (hwFrameCount % 120 == 0)) {
                    Log.i(TAG, "B3b AHB->VkImage import ok=" + ok + " (" + hb.getWidth() + "x"
                            + hb.getHeight() + " fmt=" + hb.getFormat() + ") frame#" + hwFrameCount);
                    hwLogged = true;
                }
                hb.close();
            }
            hwFrameCount++;
        } finally { im.close(); }
    }

    // Letterbox the HTML5-fullscreen custom view to the video's aspect ratio. Chromium fullscreens a
    // DIV and renders the <video> stretched to fill the custom view (CSS object-fit on the video is
    // unreliable — see FS_ASPECT_JS), so we size the VIEW itself to contain the video's aspect within
    // the panel, centered, leaving black bars (contentRoot's background). 's' is FS_ASPECT_JS's result:
    // a JSON-encoded "vw,vh" string, or "" when the aspect is unknown (then we leave it MATCH_PARENT).
    private void applyFullscreenAspect(String s) {
        if (customView == null || contentRoot == null) return;
        try {
            String t = (s == null) ? "" : s.trim();
            if (t.length() >= 2 && t.charAt(0) == '"' && t.charAt(t.length() - 1) == '"') {
                t = t.substring(1, t.length() - 1); // unwrap evaluateJavascript's JSON quoting
            }
            int comma = t.indexOf(',');
            if (comma <= 0) return; // "" / no video -> leave MATCH_PARENT (e.g. fullscreen canvas/game)
            int vw = Integer.parseInt(t.substring(0, comma).trim());
            int vh = Integer.parseInt(t.substring(comma + 1).trim());
            if (vw <= 0 || vh <= 0) return;

            int W = width, H = height, fw, fh;
            // contain: fit the video's aspect within the panel.
            if ((long) W * vh > (long) H * vw) { // panel is wider than the video -> bound by height
                fh = H; fw = Math.round(H * (vw / (float) vh));
            } else {                              // panel is taller/narrower -> bound by width
                fw = W; fh = Math.round(W * (vh / (float) vw));
            }
            FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(fw, fh);
            lp.gravity = android.view.Gravity.CENTER;
            customView.setLayoutParams(lp);
            customView.requestLayout();
            // Record the centered box so pointer input maps into the view's local space (Gravity.CENTER
            // offset). Without this, taps land off the controls / on the bars and nothing responds.
            fsViewW = fw; fsViewH = fh;
            fsViewLeft = (W - fw) / 2; fsViewTop = (H - fh) / 2;
            Log.i(TAG, "fullscreen letterbox: panel=" + W + "x" + H + " vid=" + vw + "x" + vh
                    + " -> view=" + fw + "x" + fh + " @" + fsViewLeft + "," + fsViewTop);
            requestFrame();
        } catch (Throwable th) {
            Log.e(TAG, "applyFullscreenAspect failed (" + s + ")", th);
        }
    }

    // Poll scroll position/extent once per capture tick and push it on change. Cheaper and less chatty
    // than overriding onScrollChanged (which fires per pixel during a fling). maxScrollY is the furthest
    // the page can scroll (content range minus the viewport), for a scrollbar.
    private void pollScroll() {
        if (!(webView instanceof CaptureWebView)) return;
        try {
            int sy = webView.getScrollY();
            int range = ((CaptureWebView) webView).verticalScrollRangePx();
            int maxv = Math.max(0, range - height);
            if (sy != lastScrollY || maxv != lastScrollMax) {
                lastScrollY = sy;
                lastScrollMax = maxv;
                sendUnity("OnScrollInternal", sy + String.valueOf(SEP) + maxv);
            }
        } catch (Throwable ignored) {}
    }

    // The buffer index that is neither just-published (a) nor held by the consumer (b).
    private static int freeIndex(int a, int b) {
        for (int i = 0; i < BUFFER_COUNT; i++) if (i != a && i != b) return i;
        return 0; // unreachable: 3 buffers, at most 2 excluded
    }

    // ------------------------------------------------------------------ helpers

    private void allocateBuffers(int w, int h) {
        synchronized (frameLock) {
            if (imageReader != null) { imageReader.close(); imageReader = null; }
            if (bitmap != null) bitmap.recycle();
            imageReader = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 2);
            bitmap = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
            canvas = new Canvas(bitmap);
            frameBytes = w * h * 4;
            buffers = new ByteBuffer[BUFFER_COUNT];
            for (int i = 0; i < BUFFER_COUNT; i++) buffers[i] = ByteBuffer.allocateDirect(frameBytes);
            writeIndex = 0;
            readyIndex = -1;
            readIndex = -1;
        }
    }

    // A positive override sets the virtual display's density deliberately (so dpr/CSS width are
    // deterministic). Non-positive falls back to the device's own density.
    private int resolveDpi(int override) {
        if (override > 0) return override;
        DisplayMetrics metrics = activity.getResources().getDisplayMetrics();
        return metrics.densityDpi > 0 ? metrics.densityDpi : 160;
    }

    // WebView subclass that exposes the (protected) computed scroll ranges, so we can clamp
    // programmatic scrolling to the real page bounds. computeVerticalScrollRange() is in the same
    // device-px units as getScrollY() and is accurate (unlike getContentHeight(), which under-reports).
    // Non-static so it can notify the bridge when the selection action bar starts.
    private class CaptureWebView extends WebView {
        CaptureWebView(Context context) { super(context); }
        int verticalScrollRangePx() { return computeVerticalScrollRange(); }
        int horizontalScrollRangePx() { return computeHorizontalScrollRange(); }

        // The text-selection toolbar (copy/share/web-search) is a native floating ActionMode — it
        // composites into the captured texture but taps can't reach it, so it's a dead bar in VR.
        // Surface the selection (the app draws its OWN in-VR toolbar) AND suppress the native bar by
        // wrapping the callback so its menu is empty (no items -> nothing renders). We delegate to the
        // real callback first so the selection's own lifecycle/highlight is untouched (vs. returning
        // null, which can clear the selection).
        @Override public android.view.ActionMode startActionMode(android.view.ActionMode.Callback cb) {
            onSelectionActionMode();
            return super.startActionMode(noToolbar(cb));
        }
        @Override public android.view.ActionMode startActionMode(android.view.ActionMode.Callback cb, int type) {
            onSelectionActionMode();
            return super.startActionMode(noToolbar(cb), type);
        }
        private android.view.ActionMode.Callback noToolbar(final android.view.ActionMode.Callback inner) {
            return new android.view.ActionMode.Callback() {
                @Override public boolean onCreateActionMode(android.view.ActionMode mode, android.view.Menu menu) {
                    if (inner != null) inner.onCreateActionMode(mode, menu);
                    menu.clear();
                    return true; // create the mode (keeps selection alive) but with no items
                }
                @Override public boolean onPrepareActionMode(android.view.ActionMode mode, android.view.Menu menu) {
                    if (inner != null) inner.onPrepareActionMode(mode, menu);
                    menu.clear(); // strip every item -> the floating toolbar has nothing to draw
                    return true;
                }
                @Override public boolean onActionItemClicked(android.view.ActionMode mode, android.view.MenuItem item) {
                    return inner != null && inner.onActionItemClicked(mode, item);
                }
                @Override public void onDestroyActionMode(android.view.ActionMode mode) {
                    if (inner != null) inner.onDestroyActionMode(mode);
                }
            };
        }
    }

    // A selection action bar is starting. Fetch the selected text and surface it (empty selection —
    // e.g. a bare insertion cursor — is ignored). Runs on the UI thread (called from startActionMode).
    private void onSelectionActionMode() {
        if (webView == null) return;
        webView.evaluateJavascript("(window.getSelection&&''+window.getSelection())||''",
            new android.webkit.ValueCallback<String>() {
                @Override public void onReceiveValue(String value) {
                    String text = unquoteJs(value);
                    if (!text.isEmpty()) sendUnity("OnTextSelectedInternal", text);
                }
            });
    }

    // Link-agnostic JS selection: select the text between two panel-normalized points (bottom-left UV).
    // Drives the page's Selection API directly (no synthetic touch), so a drag across a hyperlink selects
    // its text rather than the <a> swallowing the gesture. Call live during a select-drag; the browser
    // renders the highlight into the captured texture. Coords are flipped to from-top for __owvSelect.
    public void selectBetween(final float nx0, final float ny0, final float nx1, final float ny1) {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView == null) return;
                webView.evaluateJavascript("window.__owvSelect&&window.__owvSelect("
                        + clamp01(nx0) + "," + (1f - clamp01(ny0)) + ","
                        + clamp01(nx1) + "," + (1f - clamp01(ny1)) + ")", null);
                requestFrame();
            }
        });
    }

    // Clear the current text selection.
    public void clearSelection() {
        runOnUi(new Runnable() {
            @Override public void run() {
                if (webView != null) webView.evaluateJavascript("window.__owvClearSel&&window.__owvClearSel()", null);
                requestFrame();
            }
        });
    }

    // Read the current selection and surface it via OnTextSelected (e.g. on select-drag release).
    public void reportSelection() {
        runOnUi(new Runnable() { @Override public void run() { onSelectionActionMode(); } });
    }

    // Surface a long-press hit-test target so the app can render an in-VR context menu. Payload:
    // kind SEP linkUrl SEP imageUrl (kind = link/image/image_link/email/phone/geo).
    private void surfaceContextMenu(String kind, String linkUrl, String imageUrl) {
        sendUnity("OnContextMenuInternal",
                kind + SEP + (linkUrl == null ? "" : linkUrl) + SEP + (imageUrl == null ? "" : imageUrl));
    }

    // For an image wrapped in a link, getHitTestResult only gives the image src; the anchor href comes
    // back asynchronously via requestFocusNodeHref (delivered into a Message's data bundle).
    private void requestImageLinkHref(final String imageSrc) {
        if (webView == null) return;
        Handler h = new Handler(Looper.getMainLooper()) {
            @Override public void handleMessage(Message msg) {
                String href = (msg.getData() != null) ? msg.getData().getString("url") : null;
                surfaceContextMenu("image_link", href, imageSrc);
            }
        };
        try { webView.requestFocusNodeHref(h.obtainMessage()); }
        catch (Throwable t) { surfaceContextMenu("image_link", "", imageSrc); }
    }

    // Parse a JS string result ("\"hi\"" -> hi; "null" / non-strings -> "").
    private static String unquoteJs(String v) {
        if (v == null) return "";
        try { Object o = new org.json.JSONTokener(v).nextValue(); return o instanceof String ? (String) o : ""; }
        catch (Throwable t) { return ""; }
    }

    // Put text on the system clipboard (so an in-VR "Copy" action actually copies).
    public void copyToClipboard(final String text) {
        runOnUi(new Runnable() {
            @Override public void run() {
                try {
                    android.content.ClipboardManager cm =
                            (android.content.ClipboardManager) activity.getSystemService(Context.CLIPBOARD_SERVICE);
                    cm.setPrimaryClip(android.content.ClipData.newPlainText("OpenWebView", text == null ? "" : text));
                } catch (Throwable t) { Log.e(TAG, "copyToClipboard failed", t); }
            }
        });
    }

    private void layoutWebView(int w, int h) {
        if (webView == null) return;
        webView.measure(
                View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY));
        webView.layout(0, 0, w, h);
    }

    private void ViewGroupResize(int w, int h) {
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(w, h);
        webView.setLayoutParams(lp);
    }

    private void runOnUi(Runnable r) {
        if (Looper.myLooper() == Looper.getMainLooper()) r.run();
        else activity.runOnUiThread(r);
    }

    private static float clamp01(float v) {
        return v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    private void sendUnity(String method, String message) {
        try {
            Class<?> up = Class.forName("com.unity3d.player.UnityPlayer");
            Method m = up.getMethod("UnitySendMessage", String.class, String.class, String.class);
            m.invoke(null, unityObject, method, message);
        } catch (Throwable t) {
            Log.e(TAG, "UnitySendMessage failed", t);
        }
    }
}
