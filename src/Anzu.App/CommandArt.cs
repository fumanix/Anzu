using System.Windows;
using System.Windows.Media;

namespace Anzu.App;

// Keep the prototype's 36×36 SVG coordinates. WPF rasterizes the same frozen
// drawings at the DPI of each window, including the smaller settings rows.
internal static class CommandArt
{
    private static readonly Dictionary<string, ImageSource> Icons =
        new[] { "cmd", "cmda", "psh", "psha", "touch", "shutdown", "reboot" }
            .ToDictionary(id => id, Draw);

    public static ImageSource? Get(string? id) => id == null ? null : Icons.GetValueOrDefault(id);

    private static ImageSource Draw(string id)
    {
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 36, 36)) };
        using (var g = group.Open())
        {
            static Brush Paint(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            void Line(string path, string color, double width) =>
                g.DrawGeometry(null, new Pen(Paint(color), width)
                {
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
                }, Geometry.Parse(path));
            void Fill(string path, string color, string? edge = null, double width = 1) =>
                g.DrawGeometry(Paint(color), edge == null ? null : new Pen(Paint(edge), width), Geometry.Parse(path));
            g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 36, 36));
            switch (id)
            {
                case "cmd" or "cmda":
                    g.DrawRoundedRectangle(Paint("#101218"), new Pen(Paint("#dde5f5"), 1.4), new Rect(1.5, 5, 33, 26), 3.5, 3.5);
                    Fill("M2 10V8Q2 5 5 5H31Q34 5 34 8V10", "#dce2ee");
                    g.DrawLine(new Pen(Paint("#505661"), 1.4), new Point(5, 7.6), new Point(7, 7.6));
                    Line("M7 15L12 19L7 23M14 23H20", "#fff", 1.8);
                    break;
                case "psh" or "psha":
                    Fill("M7 5h26a2 2 0 0 1 2 2L29 31H2L0 29Z", "#2075db", "#9fd3ff", 1.5);
                    Line("M13 11l6 7-10 6m9 0h6", "#fff", 2.6);
                    break;
                case "touch":
                    Fill("M6 2h16l8 8v24H6Z", "#f1f6ff", "#abb8d1");
                    Fill("M22 2v9h8", "#a4bde3");
                    Line("M11 16H24M11 20H20", "#839ec8", 2);
                    g.DrawEllipse(Paint("#159661"), new Pen(Paint("#b3ffd2"), 1), new Point(27, 27), 8, 8);
                    Line("M27 23v8m-4-4h8", "#fff", 2);
                    break;
                case "shutdown":
                    Line("M18 3v14M11 7a13 13 0 1 0 14 0", "#ff9098", 3);
                    break;
                case "reboot":
                    Line("M30 14A13 13 0 1 0 30 23 M30 5v9h-9", "#ffbf62", 3);
                    break;
            }
            if (id is "cmda" or "psha")
            {
                Fill("M26 17l9 3v5q0 6-9 10-9-4-9-10v-5z", "#ffcc53", "#fff", 1.2);
                Fill("M26 18v8h8v-5zM26 26h-8q1 5 8 8z", "#2266d4");
            }
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
