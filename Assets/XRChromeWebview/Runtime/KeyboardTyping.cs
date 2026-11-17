namespace XRChromeWebview
{
    /// <summary>Keyboard text change as page input: delete <see cref="Backspaces"/> characters, then type <see cref="Insert"/>.</summary>
    public readonly struct TextEdit
    {
        public readonly int Backspaces;
        public readonly string Insert;

        public TextEdit(int backspaces, string insert)
        {
            Backspaces = backspaces;
            Insert = insert;
        }
    }

    /// <summary>Sends every keyboard text change to the focused page field at once, instead of the whole text on submit.</summary>
    public static class KeyboardTyping
    {
        public static TextEdit Diff(string sent, string now)
        {
            sent = sent ?? string.Empty;
            now = now ?? string.Empty;
            int common = 0;
            while (common < sent.Length && common < now.Length && sent[common] == now[common]) common++;
            return new TextEdit(sent.Length - common, PanelInputMapping.FilterText(now.Substring(common)));
        }

        public static void Send(IBrowserBackend backend, string sent, string now)
        {
            var edit = Diff(sent, now);
            for (int i = 0; i < edit.Backspaces; i++) backend.Key(BrowserKey.Backspace);
            if (edit.Insert.Length > 0) backend.InsertText(edit.Insert);
        }
    }
}
