using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CctvMonitor.App;

internal sealed class YoloOnnxDetector : IDisposable
{
    private const int InputSize = 640;
    private const int FeatureCount = 84;
    private const int ClassCount = 80;
    private const int MaximumCandidates = 300;
    private const float NmsThreshold = 0.45f;
    private static readonly IReadOnlyDictionary<int, string> SupportedClasses = new Dictionary<int, string>
    {
        [0] = "Person",
        [2] = "Car",
        [3] = "Motorcycle",
        [5] = "Bus",
        [7] = "Truck"
    };

    private readonly object _gate = new();
    private InferenceSession? _session;
    private string? _inputName;
    private string? _modelPath;

    public bool IsLoaded
    {
        get
        {
            lock (_gate)
            {
                return _session is not null;
            }
        }
    }

    public string? ModelPath
    {
        get
        {
            lock (_gate)
            {
                return _modelPath;
            }
        }
    }

    public void LoadModel(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The selected ONNX model file could not be found.", path);
        }

        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 2,
            InterOpNumThreads = 1
        };
        var replacement = new InferenceSession(path, options);
        try
        {
            var input = replacement.InputMetadata.Single();
            var dimensions = input.Value.Dimensions;
            if (dimensions.Length != 4 ||
                dimensions[0] is not (-1 or 1) ||
                dimensions[1] is not (-1 or 3) ||
                dimensions[2] is not (-1 or InputSize) ||
                dimensions[3] is not (-1 or InputSize))
            {
                throw new InvalidDataException("Expected a YOLO ONNX model with a single [1, 3, 640, 640] image input.");
            }

            if (replacement.OutputMetadata.Count != 1)
            {
                throw new InvalidDataException("Expected a YOLO detection model with exactly one output.");
            }

            lock (_gate)
            {
                var previous = _session;
                _session = replacement;
                _inputName = input.Key;
                _modelPath = Path.GetFullPath(path);
                previous?.Dispose();
            }
        }
        catch
        {
            replacement.Dispose();
            throw;
        }
    }

    public IReadOnlyList<ObjectDetection> Detect(Bitmap image, float confidenceThreshold)
    {
        if (confidenceThreshold is < 0.01f or > 0.99f)
        {
            throw new ArgumentOutOfRangeException(nameof(confidenceThreshold));
        }

        lock (_gate)
        {
            if (_session is null || _inputName is null)
            {
                throw new InvalidOperationException("Choose a compatible YOLO ONNX model before running detection.");
            }

            var input = Preprocess(image);
            var tensor = new DenseTensor<float>(input.Data, [1, 3, InputSize, InputSize]);
            var inputValue = NamedOnnxValue.CreateFromTensor(_inputName, tensor);
            using var results = _session.Run([inputValue]);
            var output = results.Single().AsTensor<float>();
            var dimensions = output.Dimensions.ToArray();
            if (dimensions.Length != 3 || dimensions[0] != 1)
            {
                throw new InvalidDataException("Unsupported model output. Expected one batched YOLO detection tensor.");
            }

            var channelFirst = dimensions[1] == FeatureCount;
            var channelLast = dimensions[2] == FeatureCount;
            if (!channelFirst && !channelLast)
            {
                throw new InvalidDataException(
                    $"Unsupported YOLO output shape [{string.Join(", ", dimensions)}]. Expected 84 features (4 box values and 80 COCO classes).");
            }

            var anchorCount = channelFirst ? dimensions[2] : dimensions[1];
            var values = output.ToArray();
            var candidates = new List<ObjectDetection>();

            for (var anchor = 0; anchor < anchorCount; anchor++)
            {
                var classId = -1;
                var confidence = 0f;
                for (var candidateClassId = 0; candidateClassId < ClassCount; candidateClassId++)
                {
                    var score = GetValue(values, channelFirst, anchorCount, anchor, candidateClassId + 4);
                    if (float.IsFinite(score) && score > confidence)
                    {
                        confidence = score;
                        classId = candidateClassId;
                    }
                }

                if (confidence < confidenceThreshold || !SupportedClasses.TryGetValue(classId, out var label))
                {
                    continue;
                }

                var centerX = GetValue(values, channelFirst, anchorCount, anchor, 0);
                var centerY = GetValue(values, channelFirst, anchorCount, anchor, 1);
                var width = GetValue(values, channelFirst, anchorCount, anchor, 2);
                var height = GetValue(values, channelFirst, anchorCount, anchor, 3);
                if (!float.IsFinite(centerX) || !float.IsFinite(centerY) ||
                    !float.IsFinite(width) || !float.IsFinite(height) ||
                    width <= 0 || height <= 0)
                {
                    continue;
                }

                var left = (centerX - width / 2 - input.PadX) / input.ScaleX;
                var top = (centerY - height / 2 - input.PadY) / input.ScaleY;
                var right = (centerX + width / 2 - input.PadX) / input.ScaleX;
                var bottom = (centerY + height / 2 - input.PadY) / input.ScaleY;
                var bounds = Rectangle.FromLTRB(
                    Math.Clamp((int)Math.Floor(left), 0, image.Width),
                    Math.Clamp((int)Math.Floor(top), 0, image.Height),
                    Math.Clamp((int)Math.Ceiling(right), 0, image.Width),
                    Math.Clamp((int)Math.Ceiling(bottom), 0, image.Height));
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    candidates.Add(new ObjectDetection(label, confidence, bounds));
                }
            }

            return SuppressOverlaps(candidates);
        }
    }

    public static Bitmap DrawDetections(Bitmap source, IReadOnlyList<ObjectDetection> detections)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(result))
        {
            graphics.DrawImageUnscaled(source, 0, 0);
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var scale = Math.Max(1f, Math.Min(source.Width, source.Height) / 400f);
            using var font = new Font(SystemFonts.DefaultFont.FontFamily, Math.Clamp(10f * scale, 10f, 20f), FontStyle.Bold);
            using var background = new SolidBrush(Color.FromArgb(220, 0, 200, 80));
            using var foreground = new SolidBrush(Color.White);
            using var pen = new Pen(Color.Lime, Math.Clamp(2f * scale, 2f, 5f));

            foreach (var detection in detections)
            {
                graphics.DrawRectangle(pen, detection.Bounds);
                var label = $"{detection.Label} {detection.Confidence:P0}";
                var labelSize = graphics.MeasureString(label, font);
                var labelTop = Math.Max(0, detection.Bounds.Top - labelSize.Height);
                var labelBounds = new RectangleF(detection.Bounds.Left, labelTop, labelSize.Width + 6, labelSize.Height);
                graphics.FillRectangle(background, labelBounds);
                graphics.DrawString(label, font, foreground, detection.Bounds.Left + 3, labelTop);
            }
        }

        return result;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _session?.Dispose();
            _session = null;
            _inputName = null;
            _modelPath = null;
        }
    }

    private static float GetValue(float[] values, bool channelFirst, int anchorCount, int anchor, int feature) =>
        channelFirst ? values[feature * anchorCount + anchor] : values[anchor * FeatureCount + feature];

    private static IReadOnlyList<ObjectDetection> SuppressOverlaps(List<ObjectDetection> candidates)
    {
        var retained = new List<ObjectDetection>();
        foreach (var group in candidates
            .OrderByDescending(candidate => candidate.Confidence)
            .Take(MaximumCandidates)
            .GroupBy(candidate => candidate.Label))
        {
            var acceptedForClass = new List<ObjectDetection>();
            foreach (var candidate in group)
            {
                if (acceptedForClass.All(accepted => IntersectionOverUnion(accepted.Bounds, candidate.Bounds) <= NmsThreshold))
                {
                    acceptedForClass.Add(candidate);
                }
            }

            retained.AddRange(acceptedForClass);
        }

        return retained.OrderByDescending(detection => detection.Confidence).ToArray();
    }

    private static float IntersectionOverUnion(Rectangle first, Rectangle second)
    {
        var intersection = Rectangle.Intersect(first, second);
        if (intersection.Width <= 0 || intersection.Height <= 0)
        {
            return 0;
        }

        var intersectionArea = (float)intersection.Width * intersection.Height;
        var unionArea = (float)first.Width * first.Height + (float)second.Width * second.Height - intersectionArea;
        return unionArea <= 0 ? 0 : intersectionArea / unionArea;
    }

    private static PreparedImage Preprocess(Bitmap source)
    {
        if (source.Width <= 0 || source.Height <= 0)
        {
            throw new ArgumentException("Cannot detect objects in an empty image.", nameof(source));
        }

        var scale = Math.Min((double)InputSize / source.Width, (double)InputSize / source.Height);
        var resizedWidth = Math.Clamp((int)Math.Round(source.Width * scale), 1, InputSize);
        var resizedHeight = Math.Clamp((int)Math.Round(source.Height * scale), 1, InputSize);
        var padX = (InputSize - resizedWidth) / 2;
        var padY = (InputSize - resizedHeight) / 2;
        using var canvas = new Bitmap(InputSize, InputSize, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.Clear(Color.FromArgb(114, 114, 114));
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle(padX, padY, resizedWidth, resizedHeight));
        }

        var bitmapData = canvas.LockBits(
            new Rectangle(0, 0, InputSize, InputSize),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[InputSize * 4];
            var data = new float[3 * InputSize * InputSize];
            for (var y = 0; y < InputSize; y++)
            {
                Marshal.Copy(IntPtr.Add(bitmapData.Scan0, y * bitmapData.Stride), row, 0, row.Length);
                for (var x = 0; x < InputSize; x++)
                {
                    var pixel = x * 4;
                    var offset = y * InputSize + x;
                    data[offset] = row[pixel + 2] / 255f;
                    data[InputSize * InputSize + offset] = row[pixel + 1] / 255f;
                    data[2 * InputSize * InputSize + offset] = row[pixel] / 255f;
                }
            }

            return new PreparedImage(data, padX, padY, (double)resizedWidth / source.Width, (double)resizedHeight / source.Height);
        }
        finally
        {
            canvas.UnlockBits(bitmapData);
        }
    }

    private sealed record PreparedImage(float[] Data, int PadX, int PadY, double ScaleX, double ScaleY);
}
