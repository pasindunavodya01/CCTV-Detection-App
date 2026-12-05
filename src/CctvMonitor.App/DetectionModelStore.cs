namespace CctvMonitor.App;

internal static class DetectionModelStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CctvMonitor",
        "onnx-model-path.txt");

    public static string? Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return null;
        }

        var path = File.ReadAllText(SettingsPath).Trim();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public static void Save(string path)
    {
        var directory = Path.GetDirectoryName(SettingsPath)
            ?? throw new InvalidOperationException("Could not resolve the application settings folder.");
        Directory.CreateDirectory(directory);
        File.WriteAllText(SettingsPath, path);
    }
}
