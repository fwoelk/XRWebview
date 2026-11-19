using System.Runtime.CompilerServices;

// The public surface for a Host app is on BrowserPanel; the rest is shared with the package's own assemblies only.
[assembly: InternalsVisibleTo("XRWebview.Editor")]
[assembly: InternalsVisibleTo("XRWebview.Keyboard")]
[assembly: InternalsVisibleTo("XRWebview.Tests.Editor")]
[assembly: InternalsVisibleTo("XRWebview.Tests.PlayMode")]
