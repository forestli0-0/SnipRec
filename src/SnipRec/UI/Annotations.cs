using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipRec.Capture;
using SnipRec.Native;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Color = System.Windows.Media.Color;

namespace SnipRec.UI;

internal enum AnnotationTool { None, Rect, Arrow, Pen, Mosaic }

// Drawings use absolute desktop pixels, including negative monitor coordinates.
internal sealed class Annotations
{
    internal DrawingGroup Drawing { get; } = new();
    private DrawingGroup? _stroke;
    private Point _start, _last;
    private AnnotationTool _tool;
    private Pen _pen = null!;
    private PhysicalRect _bounds;
    private readonly HashSet<(int, int)> _tiles = [];
    private int _block;

    internal void Begin(AnnotationTool tool, Point p, PhysicalRect bounds, Color color, int width, ScreenSnapshotBuffer snapshot)
    {
        _tool = tool;
        _start = _last = p;
        _bounds = bounds;
        _pen = new Pen(new SolidColorBrush(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        _pen.Freeze();
        _block = Math.Max(4, width * 2);
        _tiles.Clear();
        _stroke = new DrawingGroup { ClipGeometry = new RectangleGeometry(Box(bounds)) };
        Drawing.Children.Add(_stroke);
        Extend(p, snapshot);
    }

    private static Rect Box(PhysicalRect r) => new(r.X, r.Y, r.Width, r.Height);

    internal void Extend(Point point, ScreenSnapshotBuffer snapshot)
    {
        if (_stroke is null) return;
        var p = new Point(Math.Clamp(point.X, _bounds.X, _bounds.Right - 1), Math.Clamp(point.Y, _bounds.Y, _bounds.Bottom - 1));
        if (_tool == AnnotationTool.Rect || _tool == AnnotationTool.Arrow)
        {
            using var dc = _stroke.Open();
            if (_tool == AnnotationTool.Rect) dc.DrawRectangle(null, _pen, new Rect(_start, p));
            else
            {
                dc.DrawLine(_pen, _start, p);
                var direction = p - _start;
                if (direction.Length > 0)
                {
                    double length = Math.Min(direction.Length, 4 + _pen.Thickness * 3);
                    direction.Normalize();
                    var basePoint = p - direction * length;
                    var wing = new Vector(-direction.Y, direction.X) * (length * 0.45);
                    dc.DrawLine(_pen, p, basePoint + wing);
                    dc.DrawLine(_pen, p, basePoint - wing);
                }
            }
        }
        else
        {
            using var dc = _stroke.Append();
            if (_tool == AnnotationTool.Pen)
            {
                if (p == _start && _last == p)
                    dc.DrawEllipse(_pen.Brush, null, p, _pen.Thickness / 2, _pen.Thickness / 2);
                else if (p != _last) dc.DrawLine(_pen, _last, p);
            }
            else
            {
                var delta = p - _last;
                int steps = Math.Max(1, (int)Math.Ceiling(delta.Length / (_block * 0.5)));
                for (int i = 0; i <= steps; i++)
                {
                    var sample = _last + delta * ((double)i / steps);
                    int x = _bounds.X + ((int)sample.X - _bounds.X) / _block * _block;
                    int y = _bounds.Y + ((int)sample.Y - _bounds.Y) / _block * _block;
                    if (!_tiles.Add((x, y))) continue;
                    var tile = new PhysicalRect(x, y, _block, _block).ClampTo(_bounds);
                    dc.DrawRectangle(new SolidColorBrush(snapshot.Average(tile)), null, Box(tile));
                }
            }
        }
        _last = p;
    }

    internal void Finish() { _stroke?.Freeze(); _stroke = null; }
    internal void Undo()
    {
        _stroke = null;
        if (Drawing.Children.Count > 0) Drawing.Children.RemoveAt(Drawing.Children.Count - 1);
    }
    internal void Clear() { _stroke = null; Drawing.Children.Clear(); _tiles.Clear(); }

    internal BitmapSource Composite(ScreenSnapshotBuffer snapshot, PhysicalRect selection)
    {
        var crop = snapshot.CopyRegion(selection);
        if (Drawing.Children.Count == 0) return crop;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(crop, new Rect(0, 0, selection.Width, selection.Height));
            dc.PushTransform(new TranslateTransform(-selection.X, -selection.Y));
            dc.DrawDrawing(Drawing);
            dc.Pop();
        }
        var image = new RenderTargetBitmap(selection.Width, selection.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }
}
