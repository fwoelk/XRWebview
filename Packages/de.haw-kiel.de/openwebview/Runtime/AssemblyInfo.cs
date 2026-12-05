using System.Runtime.CompilerServices;

// The package's internal seams stay internal so they don't become public API, but the EditMode tests
// assembly has to reach them:
//
//   HoverPayload / HoverState             hover payload parsing and change suppression
//   OpenWebView.UploadFrame               the frame-upload seam; its capture path only exists on device
//
// One declaration per assembly — add to this list rather than adding another file.
[assembly: InternalsVisibleTo("OpenWebView.Editor.Tests")]
