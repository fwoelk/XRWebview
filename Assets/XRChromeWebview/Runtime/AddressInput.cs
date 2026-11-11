using System;
using System.Text.RegularExpressions;

namespace XRChromeWebview
{
    /// <summary>Decides what text typed into the Toolbar URL field means: an address to load, or a search on a fixed search engine.</summary>
    public static class AddressInput
    {
        const string SearchUrl = "https://duckduckgo.com/?q=";

        static readonly Regex Scheme = new Regex(@"^(https?|file|data|about|chrome):", RegexOptions.IgnoreCase);
        static readonly Regex HostPort = new Regex(@"^(localhost|\d{1,3}(\.\d{1,3}){3})(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase);
        static readonly Regex Domain = new Regex(@"^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase);

        /// <summary>The URL to navigate to, or null when nothing was typed.</summary>
        public static string Resolve(string typed)
        {
            var text = (typed ?? string.Empty).Trim();
            if (text.Length == 0) return null;
            if (Scheme.IsMatch(text)) return text;
            if (HostPort.IsMatch(text)) return "http://" + text;
            if (Domain.IsMatch(text)) return "https://" + text;
            return SearchUrl + Uri.EscapeDataString(text);
        }
    }
}
