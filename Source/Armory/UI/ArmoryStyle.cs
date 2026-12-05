using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Shared look of the Armory window: one palette with fixed meanings, pixel-exact
    /// rules, section bars, cards and banners. Every tab draws through these so colours
    /// and spacing stay consistent.
    /// </summary>
    internal static class ArmoryStyle
    {
        // Text
        public static readonly Color Body = new Color(0.92f, 0.92f, 0.92f);
        public static readonly Color Muted = new Color(0.64f, 0.64f, 0.64f);
        public static readonly Color Dim = new Color(0.50f, 0.50f, 0.50f);
        public static readonly Color ColumnHeader = new Color(0.60f, 0.62f, 0.66f);

        // Meanings: equipped / fine, a planned action, waiting or blocked, cannot.
        public static readonly Color Ok = new Color(0.56f, 0.86f, 0.56f);
        public static readonly Color Action = new Color(0.52f, 0.78f, 1f);
        public static readonly Color Warn = new Color(1f, 0.78f, 0.40f);
        public static readonly Color Bad = new Color(1f, 0.50f, 0.45f);

        // Surfaces
        public static readonly Color Panel = new Color(0.12f, 0.12f, 0.12f);
        public static readonly Color Card = new Color(0.165f, 0.17f, 0.18f);
        public static readonly Color Bar = new Color(0.20f, 0.23f, 0.28f);
        public static readonly Color BarText = new Color(0.88f, 0.92f, 1f);
        public static readonly Color Rule = new Color(1f, 1f, 1f, 0.16f);
        public static readonly Color Selected = new Color(1f, 1f, 1f, 0.11f);
        public static readonly Color Stripe = new Color(1f, 1f, 1f, 0.025f);

        // Readiness bars: one neutral fill, so a short bar never reads as an error.
        public static readonly Color ReadyFill = new Color(0.66f, 0.74f, 0.84f);
        public static readonly Color ReadyHatch = new Color(0.44f, 0.52f, 0.64f);
        public static readonly Color ReadyAbove = new Color(0.89f, 0.75f, 0.39f);
        public static readonly Color ReadyMelee = new Color(0.84f, 0.60f, 0.55f);

        public const float RowHeight = 24f;
        public const float BarHeight = 24f;

        /// <summary>One physical pixel in UI units.</summary>
        public static float Pixel
        {
            get { return 1f / Mathf.Max(0.5f, Prefs.UIScale); }
        }

        /// <summary>
        /// Moves a GUI-space coordinate onto the nearest physical pixel row. At UI
        /// scales like 1.25 a 1-unit line otherwise lands on fractional pixels and is
        /// drawn one or two pixels thick depending on where it falls.
        /// </summary>
        private static float SnapY(float x, float y)
        {
            float scale = Mathf.Max(0.5f, Prefs.UIScale);
            Vector2 screen = GUIUtility.GUIToScreenPoint(new Vector2(x, y));
            float pixels = screen.y * scale;
            return y + (Mathf.Round(pixels) - pixels) / scale;
        }

        private static float SnapX(float x, float y)
        {
            float scale = Mathf.Max(0.5f, Prefs.UIScale);
            Vector2 screen = GUIUtility.GUIToScreenPoint(new Vector2(x, y));
            float pixels = screen.x * scale;
            return x + (Mathf.Round(pixels) - pixels) / scale;
        }

        /// <summary>A horizontal rule exactly one physical pixel thick.</summary>
        public static void HLine(float x, float y, float width, Color color)
        {
            Widgets.DrawBoxSolid(new Rect(x, SnapY(x, y), width, Pixel), color);
        }

        public static void HLine(float x, float y, float width)
        {
            HLine(x, y, width, Rule);
        }

        /// <summary>A vertical rule exactly one physical pixel wide.</summary>
        public static void VLine(float x, float y, float height, Color color)
        {
            Widgets.DrawBoxSolid(new Rect(SnapX(x, y), y, Pixel, height), color);
        }

        /// <summary>A one-pixel outline inside <paramref name="rect"/>.</summary>
        public static void Border(Rect rect, Color color)
        {
            float px = Pixel;
            HLine(rect.x, rect.y, rect.width, color);
            HLine(rect.x, rect.yMax - px, rect.width, color);
            VLine(rect.x, rect.y, rect.height, color);
            VLine(rect.xMax - px, rect.y, rect.height, color);
        }

        /// <summary>A tinted section bar with a title; the section starts below it.</summary>
        public static void SectionBar(Rect rect, string title, string tooltip)
        {
            Widgets.DrawBoxSolid(rect, Bar);
            Label(new Rect(rect.x + 8f, rect.y, rect.width - 16f, rect.height), title,
                TextAnchor.MiddleLeft, GameFont.Small, BarText);
            if (!string.IsNullOrEmpty(tooltip))
            {
                TooltipHandler.TipRegion(rect, tooltip);
            }
        }

        /// <summary>A card background with an accent stripe on the left.</summary>
        public static void Banner(Rect rect, Color accent)
        {
            Widgets.DrawBoxSolid(rect, Card);
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, 4f, rect.height), accent);
        }

        /// <summary>A small square status marker, vertically centred in <paramref name="row"/>.</summary>
        public static void Dot(Rect row, Color color)
        {
            float size = 8f;
            Widgets.DrawBoxSolid(new Rect(row.x, row.y + (row.height - size) / 2f, size, size), color);
        }

        /// <summary>
        /// Single-line label. Rich text (Quality Colors) is kept when it fits; otherwise
        /// the plain text is cut with an ellipsis.
        /// </summary>
        public static void Label(Rect rect, string text, TextAnchor anchor, GameFont font, Color color)
        {
            if (rect.width <= 2f)
            {
                return;
            }
            if (text == null)
            {
                text = string.Empty;
            }
            Color previousColor = GUI.color;
            bool previousWrap = Text.WordWrap;
            GUI.color = color;
            Text.Font = font;
            Text.Anchor = anchor;
            Text.WordWrap = false;

            string plain = TextUtil.StripTags(text);
            if (plain.Length > 0 && Text.CalcSize(plain).x <= rect.width - 2f)
            {
                Widgets.Label(rect, text);
            }
            else
            {
                Widgets.LabelEllipses(rect, plain);
            }

            Text.WordWrap = previousWrap;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            GUI.color = previousColor;
        }
    }
}
