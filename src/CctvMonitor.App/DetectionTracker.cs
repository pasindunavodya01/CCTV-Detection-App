using System.Drawing;

namespace CctvMonitor.App;

internal sealed class DetectionTracker(TimeSpan absenceTimeout, float minimumIntersectionOverUnion = 0.3f)
{
    private readonly Dictionary<string, List<TrackedObject>> _objectsByRegion = new(StringComparer.Ordinal);
    private long _nextId;

    public IReadOnlyList<TrackedDetection> Update(
        string regionName,
        IReadOnlyList<ObjectDetection> detections,
        DateTimeOffset observedAt)
    {
        if (!_objectsByRegion.TryGetValue(regionName, out var trackedObjects))
        {
            trackedObjects = [];
            _objectsByRegion.Add(regionName, trackedObjects);
        }

        trackedObjects.RemoveAll(trackedObject => observedAt - trackedObject.LastSeenAt > absenceTimeout * 4);
        var matchedIds = new HashSet<long>();
        var candidates = new List<TrackedDetection>();

        foreach (var detection in detections)
        {
            var bestMatch = trackedObjects
                .Where(trackedObject =>
                    !matchedIds.Contains(trackedObject.Id) &&
                    trackedObject.Category == detection.Label)
                .Select(trackedObject => new
                {
                    TrackedObject = trackedObject,
                    Overlap = IntersectionOverUnion(trackedObject.Bounds, detection.Bounds)
                })
                .Where(match => match.Overlap >= minimumIntersectionOverUnion)
                .MaxBy(match => match.Overlap);

            TrackedObject current;
            if (bestMatch is null)
            {
                current = new TrackedObject(++_nextId, detection, observedAt);
                trackedObjects.Add(current);
            }
            else
            {
                current = bestMatch.TrackedObject;
                if (observedAt - current.LastSeenAt >= absenceTimeout)
                {
                    current.NeedsSnapshot = true;
                }

                current.Bounds = detection.Bounds;
                current.LastSeenAt = observedAt;
            }

            matchedIds.Add(current.Id);
            if (current.NeedsSnapshot)
            {
                candidates.Add(new TrackedDetection(current.Id, detection));
            }
        }

        return candidates;
    }

    public void MarkSaved(IEnumerable<TrackedDetection> detections)
    {
        var savedIds = detections.Select(detection => detection.TrackId).ToHashSet();
        foreach (var trackedObject in _objectsByRegion.Values.SelectMany(objects => objects))
        {
            if (savedIds.Contains(trackedObject.Id))
            {
                trackedObject.NeedsSnapshot = false;
            }
        }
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

    private sealed class TrackedObject(long id, ObjectDetection detection, DateTimeOffset observedAt)
    {
        public long Id { get; } = id;
        public string Category { get; } = detection.Label;
        public Rectangle Bounds { get; set; } = detection.Bounds;
        public DateTimeOffset LastSeenAt { get; set; } = observedAt;
        public bool NeedsSnapshot { get; set; } = true;
    }
}

internal sealed record TrackedDetection(long TrackId, ObjectDetection Detection);
