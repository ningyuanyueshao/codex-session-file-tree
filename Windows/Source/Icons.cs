using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SessionTree
{
    static class Palette
    {
        public static Brush Get(string name) { return (Brush)Application.Current.Resources[name]; }

        public static void Set(bool dark)
        {
            var resources = Application.Current.Resources;
            Action<string, string, string> add = (key, light, night) => {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + (dark ? night : light)));
                brush.Freeze();
                resources[key] = brush;
            };
            add("Page", "FFFFFF", "1E1F22");
            add("Panel", "F7F7F8", "26272B");
            add("Side", "E8E9EC", "2B2D32");
            add("Divider", "DFE0E3", "414348");
            add("Field", "F5F5F5", "303237");
            add("Ink", "26272A", "F1F2F4");
            add("Muted", "74767A", "ACAFB6");
            add("Hover", "10000000", "17FFFFFF");
            add("Soft", "E9E9EA", "3D3F45");
            add("Scroll", "BEBFC1", "575B63");
            add("Accent", "1B70E3", "62AAFF");
            add("Primary", "1B70E3", "1769D0");
            add("Pick", "E8F0FD", "273C56");
            add("Selection", "D2DCEC", "364C67");
            add("Outline", "BCD5FF", "335A8C");
            add("Badge", "1E1C70E1", "28559AFF");
            add("Teal", "009B88", "28C6AF");
            add("Orange", "ED8800", "FFAD47");
            add("Amber", "FFF1DF", "473725");
            add("Red", "D73B3C", "FF7476");
            add("Cyan", "53BFF1", "66CDF8");
            add("Indigo", "5555DF", "8B8AFF");
            add("Purple", "AA4BD1", "C989E7");
            add("Pink", "E64D83", "FA80A6");
            add("Blue", "0881F8", "569FFF");
            add("White", "FFFFFF", "FFFFFF");
            Icons.Clear();
        }
    }

    // 24-unit vector artwork. A leading '!' fills the path. All icons can be
    // recoloured and scaled without depending on platform-specific symbol fonts.
    static class Icons
    {
        static readonly Dictionary<string, string> Shapes = new Dictionary<string, string> {
            {"tree", "M2 8V6Q2 4 4 4H9L12 6H20Q22 6 22 8V18Q22 20 20 20H4Q2 20 2 18Z M2 9H22"},
            {"automation", "M3 10A9 9 0 1 1 4 17 M3 4V10H9 M12 7V12L16 14"},
            {"recent", "M12 2A10 10 0 1 0 12.01 2 M12 5V12H6"},
            {"outputs", "M2 11L6 5Q6.4 4 8 4H16Q17.6 4 18 5L22 11V18Q22 20 20 20H4Q2 20 2 18Z M2 11H9L10.5 14H13.5L15 11H22 M8 8H16"},
            {"outside", "M13 5H5Q3 5 3 7V19Q3 21 5 21H17Q19 21 19 19V11 M9 15L21 3 M14 3H21V10"},
            {"starred", "M12 2L15 9H22L16.5 13.6L18.6 21L12 17L5.4 21L7.5 13.6L2 9H9Z"},
            {"deleted", "M3 6H21 M9 6V3H15V6 M6 6L7 20Q7 21 9 21H15Q17 21 17 20L18 6 M10 9V18 M14 9V18"},
            {"code", "M7 6L1.5 12L7 18 M17 6L22.5 12L17 18 M14 3L10 21"},
            {"docs", "M5 3Q5 2 7 2H14L20 8V20Q20 22 18 22H7Q5 22 5 20Z M14 2V8H20 M8 12H16 M8 16H16"},
            {"pictures", "M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M3 17L9 11L14 16L17 13L22 18 M16 8A1 1 0 1 0 16.01 8"},
            {"tables", "M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M2 9H22 M2 14H22 M9 4V20 M15 4V20"},
            {"media", "M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M10 9V15L15 12Z"},
            {"archives", "M5 3Q5 2 7 2H14L20 8V20Q20 22 18 22H7Q5 22 5 20Z M14 2V8H20 M9 3V5 M11 6V8 M9 9V11 M11 12V14 M9 16H11V19H9Z"},
            {"others", "M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z"},
            {"session", "!M6 3H18Q22 3 22 7V15Q22 19 18 19H11L7 22.5Q6 23 6 22V19Q2 19 2 15V7Q2 3 6 3Z"},
            {"folder", "!M2 8V5Q2 3 4 3H9L11.5 5H20Q22 5 22 7V8Z M2 9.3H22V18Q22 21 19 21H5Q2 21 2 18Z"},
            {"tray", "!M2 11L6 5Q6.4 4 8 4H16Q17.6 4 18 5L22 11V18Q22 20 20 20H4Q2 20 2 18Z M4 10H10L11 13H13L14 10H20L17 5.8H7Z"},
            {"document", "!M5 4Q5 2 7 2H13V8Q13 10 15 10H20V20Q20 22 18 22H7Q5 22 5 20Z M14.5 2L20 8.5H14.5Z M8 13H17V14.5H8Z M8 17H15V18.5H8Z"},
            {"data", "!M2 10V7Q2 5 4 5H11V10Z M13 5H20Q22 5 22 7V10H13Z M2 12H11V15H2Z M13 12H22V15H13Z M2 17H11V20H4Q2 20 2 18Z M13 17H22V18Q22 20 20 20H13Z"},
            {"image", "!M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M4 16L9 11L14 16L17 13L20 16V6H4Z M16 7A1.7 1.7 0 1 0 16.01 7"},
            {"other", "!M5 4Q5 2 7 2H13V8Q13 10 15 10H20V20Q20 22 18 22H7Q5 22 5 20Z M14.5 2L20 8.5H14.5Z"},
            {"visualization", "M2 20H22 M6 16V10 M12 16V3 M18 16V7"},
            {"search", "M10 2.5A7.5 7.5 0 1 0 10.01 2.5 M15.5 15.5L22 22"},
            {"clear", "M12 2A10 10 0 1 0 12.01 2 M8 8L16 16 M16 8L8 16"},
            {"refresh", "M12 5A8.5 8.5 0 1 0 20.5 13.5 M10 1L14 5L10 9"},
            {"settings", "M2 5H13 M17 5H22 M15 3A2 2 0 1 0 15.01 3 M2 12H6 M10 12H22 M8 10A2 2 0 1 0 8.01 10 M2 19H12 M16 19H22 M14 17A2 2 0 1 0 14.01 17"},
            {"panel", "M4 4H20Q22 4 22 6V18Q22 20 20 20H4Q2 20 2 18V6Q2 4 4 4Z M14.5 4V20 M17.5 8H19 M17.5 11H19 M17.5 14H19"},
            {"more", "M12 2A10 10 0 1 0 12.01 2 M7 12H7.7 M11.6 12H12.3 M16.3 12H17"},
            {"info", "M12 2A10 10 0 1 0 12.01 2 M11 11H12V17 M10 17H14 M12 7V7.4"},
            {"arrow", "M5 19L19 5 M7 5H19V17"},
            {"copy", "M9 9H20V22H9Z M5 16H3V2H14V5"},
            {"link", "M10 14A5 5 0 0 1 10 7L13 4A5 5 0 0 1 20 11L18 13 M14 10A5 5 0 0 1 14 17L11 20A5 5 0 0 1 4 13L6 11"},
            {"right", "M9 6L15 12L9 18"},
            {"down", "M6 9L12 15L18 9"},
            {"collapse", "M3 21L10 14 M3 14H10V21 M21 3L14 10 M21 10H14V3"},
            {"zoom", "M3 21L10 14 M3 14V21H10 M21 3L14 10 M21 10V3H14"}
        };
        static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>();
        public static void Clear() { Cache.Clear(); }
        public static ImageSource Get(string symbol, string color)
        {
            string key = symbol + color;
            if (Cache.ContainsKey(key)) return Cache[key];
            string path;
            if (symbol == "star") path = "!" + Shapes["starred"];
            else if (!Shapes.TryGetValue(symbol, out path)) path = Shapes["other"];
            bool fill = path.StartsWith("!");
            var ink = Palette.Get(color);
            var pen = new Pen(ink, symbol == "code" || symbol == "right" || symbol == "down" ? 2.55 : 1.78) {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0,0,24,24))));
            group.Children.Add(new GeometryDrawing(fill ? ink : null, fill ? null : pen, Geometry.Parse(path.TrimStart('!'))));
            var result = new DrawingImage(group);
            result.Freeze();
            return Cache[key] = result;
        }
        public static Image View(string symbol, string color, double size)
        {
            return new Image { Width = size, Height = size, Source = Get(symbol, color), VerticalAlignment = VerticalAlignment.Center };
        }
        public static ImageSource For(Entry e)
        {
            if (e.Missing || e.Unreadable) return Get("tree", "Orange");
            if (e.Alias) return Get("arrow", "Muted");
            if (e.Root) return Get("session", "Accent");
            if (e.Parent.Root && e.Area == "outputs") return Get("tray", "Teal");
            if (e.Parent.Root && e.Area == "image") return Get("pictures", "Purple");
            if (e.Parent.Root && e.Area == "visualization") return Get("visualization", "Cyan");
            if (e.Folder) return Get("folder", e.Lazy ? "Muted" : "Cyan");
            if (e.Ext == "pdf") return Get("document", "Red");
            switch (e.Kind)
            {
                case "code": return Get("code", "Indigo");
                case "document": return Get("document", "Blue");
                case "data": return Get("data", "Teal");
                case "image": return Get("image", "Purple");
                case "media": return Get("media", "Pink");
                case "archive": return Get("archives", "Orange");
                default: return Get("other", "Muted");
            }
        }
    }
}
