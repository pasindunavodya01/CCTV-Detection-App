using System.Drawing;

namespace CctvMonitor.App;

internal sealed record ObjectDetection(string Label, float Confidence, Rectangle Bounds);
