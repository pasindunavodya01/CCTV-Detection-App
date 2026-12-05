using System.ComponentModel;

namespace CctvMonitor.App;

internal sealed class RegionSelectionPictureBox : PictureBox
{
    private Point _selectionStart;
    private Point _selectionEnd;
    private bool _isDragging;
    private IReadOnlyList<(Rectangle Bounds, string Name)> _regions = [];
    private int _selectedRegionIndex = -1;

    internal event Action<Rectangle>? SelectionCompleted;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool SelectionMode { get; set; }

    internal void SetRegions(IReadOnlyList<CameraRegion> regions, Size imageSize, int selectedIndex)
    {
        _regions = regions.Select(region => (region.ToPixels(imageSize), region.Name)).ToArray();
        _selectedRegionIndex = selectedIndex;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!SelectionMode || e.Button != MouseButtons.Left || Image is null)
        {
            return;
        }

        var imageBounds = GetImageDisplayBounds();
        if (!imageBounds.Contains(e.Location))
        {
            return;
        }

        _selectionStart = ToImagePoint(e.Location, imageBounds);
        _selectionEnd = _selectionStart;
        _isDragging = true;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging || Image is null)
        {
            return;
        }

        _selectionEnd = ToImagePoint(e.Location, GetImageDisplayBounds());
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_isDragging || e.Button != MouseButtons.Left)
        {
            return;
        }

        _isDragging = false;
        Capture = false;
        if (Image is not null)
        {
            _selectionEnd = ToImagePoint(e.Location, GetImageDisplayBounds());
        }

        var rectangle = GetSelectionRectangle();
        if (rectangle.Width > 0 && rectangle.Height > 0)
        {
            SelectionCompleted?.Invoke(rectangle);
        }

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Image is null)
        {
            return;
        }

        var imageBounds = GetImageDisplayBounds();
        for (var index = 0; index < _regions.Count; index++)
        {
            DrawRegion(e.Graphics, _regions[index].Bounds, _regions[index].Name, imageBounds, index, index == _selectedRegionIndex);
        }

        if (_isDragging)
        {
            DrawRegion(e.Graphics, GetSelectionRectangle(), "New camera", imageBounds, _regions.Count, selected: true);
        }
    }

    private Rectangle GetSelectionRectangle() =>
        Rectangle.FromLTRB(
            Math.Min(_selectionStart.X, _selectionEnd.X),
            Math.Min(_selectionStart.Y, _selectionEnd.Y),
            Math.Max(_selectionStart.X, _selectionEnd.X),
            Math.Max(_selectionStart.Y, _selectionEnd.Y));

    private RectangleF GetImageDisplayBounds()
    {
        if (Image is null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return RectangleF.Empty;
        }

        var scale = Math.Min((float)ClientSize.Width / Image.Width, (float)ClientSize.Height / Image.Height);
        var width = Image.Width * scale;
        var height = Image.Height * scale;
        return new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
    }

    private Point ToImagePoint(Point point, RectangleF imageBounds)
    {
        if (Image is null || imageBounds.Width <= 0 || imageBounds.Height <= 0)
        {
            return Point.Empty;
        }

        var x = (int)Math.Floor((point.X - imageBounds.Left) * Image.Width / imageBounds.Width);
        var y = (int)Math.Floor((point.Y - imageBounds.Top) * Image.Height / imageBounds.Height);
        return new Point(Math.Clamp(x, 0, Image.Width), Math.Clamp(y, 0, Image.Height));
    }

    private static void DrawRegion(Graphics graphics, Rectangle region, string name, RectangleF imageBounds, int index, bool selected)
    {
        var displayRegion = new RectangleF(
            imageBounds.Left + region.X * imageBounds.Width,
            imageBounds.Top + region.Y * imageBounds.Height,
            region.Width * imageBounds.Width,
            region.Height * imageBounds.Height);
        var color = selected ? Color.Lime : RegionColors[index % RegionColors.Length];
        using var fill = new SolidBrush(Color.FromArgb(36, color));
        using var outline = new Pen(color, selected ? 3 : 2);
        graphics.FillRectangle(fill, displayRegion);
        graphics.DrawRectangle(outline, displayRegion.X, displayRegion.Y, displayRegion.Width, displayRegion.Height);
        using var labelBackground = new SolidBrush(color);
        using var labelText = new SolidBrush(Color.Black);
        var labelSize = graphics.MeasureString(name, SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont);
        var labelBounds = new RectangleF(displayRegion.X, displayRegion.Y, labelSize.Width + 10, labelSize.Height + 4);
        graphics.FillRectangle(labelBackground, labelBounds);
        graphics.DrawString(name, SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont, labelText, displayRegion.X + 5, displayRegion.Y + 2);
    }

    private static readonly Color[] RegionColors =
    [
        Color.Lime,
        Color.Cyan,
        Color.Orange,
        Color.Magenta,
        Color.Yellow,
        Color.DeepSkyBlue
    ];
}
