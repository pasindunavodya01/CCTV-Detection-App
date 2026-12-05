using System.Text.Json;

namespace CctvMonitor.App;

internal static class CameraRegionStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CctvMonitor",
        "camera-regions.json");
    private static readonly string LegacySettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CctvMonitor",
        "camera-region.json");

    public static List<CameraRegion> Load()
    {
        if (File.Exists(SettingsPath))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("The saved camera regions file must contain a list.");
            }

            var regions = JsonSerializer.Deserialize<List<CameraRegion>>(document.RootElement.GetRawText())
                ?? throw new InvalidDataException("The saved camera regions file is empty or invalid.");
            Validate(regions);
            return regions;
        }

        if (!File.Exists(LegacySettingsPath))
        {
            return [];
        }

        using var legacyDocument = JsonDocument.Parse(File.ReadAllText(LegacySettingsPath));
        if (legacyDocument.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The saved camera region file is invalid.");
        }

        var legacy = JsonSerializer.Deserialize<LegacyCameraRegion>(legacyDocument.RootElement.GetRawText())
            ?? throw new InvalidDataException("The saved camera region file is empty or invalid.");
        var migrated = new List<CameraRegion>
        {
            new("Camera 1", legacy.X, legacy.Y, legacy.Width, legacy.Height)
        };
        Validate(migrated);
        Save(migrated);
        return migrated;
    }

    public static void Save(IReadOnlyCollection<CameraRegion> regions)
    {
        Validate(regions);
        if (regions.Count == 0)
        {
            if (File.Exists(SettingsPath))
            {
                File.Delete(SettingsPath);
            }

            if (File.Exists(LegacySettingsPath))
            {
                File.Delete(LegacySettingsPath);
            }

            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var json = JsonSerializer.Serialize(regions, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }

    private static void Validate(IEnumerable<CameraRegion> regions)
    {
        var regionList = regions.ToList();
        if (regionList.Any(region => region is null || !region.IsValid))
        {
            throw new InvalidDataException("One or more saved camera regions are invalid.");
        }

        if (regionList.Select(region => region.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != regionList.Count)
        {
            throw new InvalidDataException("Camera region names must be unique.");
        }
    }

    private sealed record LegacyCameraRegion(double X, double Y, double Width, double Height);
}
