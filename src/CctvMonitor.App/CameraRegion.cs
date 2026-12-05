namespace CctvMonitor.App;

internal sealed record CameraRegion(string Name, double X, double Y, double Width, double Height)
{
    public static CameraRegion FromPixels(string name, Rectangle rectangle, Size imageSize) =>
        new(
            name,
            (double)rectangle.X / imageSize.Width,
            (double)rectangle.Y / imageSize.Height,
            (double)rectangle.Width / imageSize.Width,
            (double)rectangle.Height / imageSize.Height);

    public string DisplayName => Name;

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Name) &&
        double.IsFinite(X) && double.IsFinite(Y) &&
        double.IsFinite(Width) && double.IsFinite(Height) &&
        X >= 0 && Y >= 0 && Width > 0 && Height > 0 &&
        X + Width <= 1.000000001 && Y + Height <= 1.000000001;

    public Rectangle ToPixels(Size imageSize)
    {
        if (!IsValid)
        {
            throw new InvalidOperationException($"The saved region \"{Name}\" is invalid. Select it again.");
        }

        var left = Math.Clamp((int)Math.Floor(X * imageSize.Width), 0, imageSize.Width);
        var top = Math.Clamp((int)Math.Floor(Y * imageSize.Height), 0, imageSize.Height);
        var right = Math.Clamp((int)Math.Ceiling((X + Width) * imageSize.Width), 0, imageSize.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((Y + Height) * imageSize.Height), 0, imageSize.Height);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    public Bitmap Crop(Bitmap image)
    {
        var rectangle = ToPixels(image.Size);
        if (rectangle.Width <= 0 || rectangle.Height <= 0 ||
            rectangle.Right > image.Width || rectangle.Bottom > image.Height)
        {
            throw new InvalidOperationException("The selected camera region does not fit this capture. Select the region again.");
        }

        return image.Clone(rectangle, image.PixelFormat);
    }
}
