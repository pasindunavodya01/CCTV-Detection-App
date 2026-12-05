namespace CctvMonitor.App;

internal sealed class DetectionCooldown(TimeSpan cooldown)
{
    private readonly Dictionary<(string RegionName, string Category), DateTimeOffset> _lastSaved = [];

    public IReadOnlyList<string> GetEligibleCategories(
        string regionName,
        IEnumerable<ObjectDetection> detections,
        DateTimeOffset capturedAt)
    {
        return detections
            .Select(detection => detection.Label)
            .Distinct(StringComparer.Ordinal)
            .Where(category =>
                !_lastSaved.TryGetValue((regionName, category), out var lastSaved) ||
                capturedAt - lastSaved >= cooldown)
            .ToArray();
    }

    public void MarkSaved(string regionName, IEnumerable<string> categories, DateTimeOffset capturedAt)
    {
        foreach (var category in categories)
        {
            _lastSaved[(regionName, category)] = capturedAt;
        }
    }
}
