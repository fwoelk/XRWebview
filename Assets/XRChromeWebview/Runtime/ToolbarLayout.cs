using UnityEngine;

namespace XRChromeWebview
{
    public enum ToolbarItem { None, Back, Forward, Reload, Address }

    /// <summary>Geometry of the Toolbar above the Panel. Points are meters from the Panel center, y up.</summary>
    public readonly struct ToolbarLayout
    {
        const float Gap = 0.02f, BarHeight = 0.07f, ButtonWidth = 0.07f, Spacing = 0.01f;
        readonly float panelWidth, panelHeight;

        public ToolbarLayout(float panelWidth, float panelHeight)
        {
            this.panelWidth = panelWidth;
            this.panelHeight = panelHeight;
        }

        public Vector2 Size(ToolbarItem item) => item == ToolbarItem.Address
            ? new Vector2(panelWidth - 3 * (ButtonWidth + Spacing), BarHeight)
            : new Vector2(ButtonWidth, BarHeight);

        public Vector2 Center(ToolbarItem item)
        {
            float left = -panelWidth / 2f;
            int slot = (int)item - 1; // Back 0 .. Address 3
            float x = left + slot * (ButtonWidth + Spacing) + Size(item).x / 2f;
            return new Vector2(x, panelHeight / 2f + Gap + BarHeight / 2f);
        }

        public ToolbarItem HitTest(Vector2 point)
        {
            for (var item = ToolbarItem.Back; item <= ToolbarItem.Address; item++)
            {
                var d = point - Center(item);
                var half = Size(item) / 2f;
                if (Mathf.Abs(d.x) <= half.x && Mathf.Abs(d.y) <= half.y) return item;
            }
            return ToolbarItem.None;
        }
    }
}
