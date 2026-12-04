using System.Collections.Generic;
using SharedUI;
using UnityEngine;

namespace LetItGrow.UI
{
    // 0.5.2: text that fits its space in every language (9L trap 8, "translations are longer than English"). The 0.5.1
    // in-game screenshots showed Russian clipping the Silo link window's title and the Rectangle button, and long panel
    // lines running off the panel. Nothing here changes the shared GiltFrameTheme: a title or button that would not fit is
    // drawn with a smaller copy of its style, and status lines wrap.
    public static class LigGui
    {
        // GiltFrameTheme.DrawWindow centres the title between the corner ornaments: CornerExtent (74 px) is kept clear on
        // each side (libs-Tools/SharedUI/GiltFrameTheme.cs, DrawWindow), plus a little air.
        private const float TitleInset = 74f * 2f + 10f;
        private const int MinFont = 11;

        /// <summary>GiltFrameTheme.DrawWindow, with the title's font stepped down until it fits between the ornaments.</summary>
        public static void DrawWindow(Rect win, string title)
        {
            GUIStyle style = GiltFrameTheme.Title;
            int original = style.fontSize;
            try
            {
                Shrink(style, title, win.width - TitleInset);
                GiltFrameTheme.DrawWindow(win, title);
            }
            finally
            {
                style.fontSize = original;
            }
        }

        private static readonly Dictionary<string, GUIStyle> Fitted = new Dictionary<string, GUIStyle>();

        /// <summary>A copy of <paramref name="style"/> whose font is small enough for <paramref name="text"/> in
        /// <paramref name="width"/> pixels (the style itself when it already fits). Cached per style, text and width.</summary>
        public static GUIStyle Fit(GUIStyle style, string text, float width)
        {
            if (style == null || string.IsNullOrEmpty(text)) return style;
            float room = width - style.padding.horizontal - 2f;
            if (style.CalcSize(new GUIContent(text)).x - style.padding.horizontal <= room) return style;
            string key = style.name + "|" + style.fontSize + "|" + text + "|" + Mathf.RoundToInt(width);
            if (!Fitted.TryGetValue(key, out GUIStyle fitted))
            {
                fitted = new GUIStyle(style);
                Shrink(fitted, text, width - style.padding.horizontal - 2f);
                Fitted[key] = fitted;
            }
            return fitted;
        }

        private static void Shrink(GUIStyle style, string text, float room)
        {
            var content = new GUIContent(text);
            int size = style.fontSize > 0 ? style.fontSize : (style.font != null ? style.font.fontSize : 14);
            style.fontSize = size;
            while (size > MinFont && style.CalcSize(content).x - style.padding.horizontal > room)
            {
                size--;
                style.fontSize = size;
            }
        }

        private static GUIStyle _wrapValue;

        /// <summary>GiltFrameTheme.Value that word-wraps (rule 13: status lines wrap). Rebuilt if the theme was rebuilt.</summary>
        public static GUIStyle WrapValue
        {
            get
            {
                if (_wrapValue == null || _wrapValue.fontSize != GiltFrameTheme.Value.fontSize)
                    _wrapValue = new GUIStyle(GiltFrameTheme.Value) { wordWrap = true };
                return _wrapValue;
            }
        }
    }
}
