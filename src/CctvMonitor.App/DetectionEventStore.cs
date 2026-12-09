using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CctvMonitor.App;

internal sealed class DetectionEventStore
{
    private readonly string _rootDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CctvMonitor");
    private readonly string _databasePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CctvMonitor",
        "detection-events.db");

    public string EvidenceDirectory => Path.Combine(_rootDirectory, "captures");

    public void Initialize()
    {
        Directory.CreateDirectory(_rootDirectory);
        Directory.CreateDirectory(EvidenceDirectory);

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS detection_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                captured_at_utc TEXT NOT NULL,
                region_name TEXT NOT NULL,
                categories_json TEXT NOT NULL,
                snapshot_path TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_detection_events_captured_at_utc
                ON detection_events(captured_at_utc);
            """;
        command.ExecuteNonQuery();
    }

    public string SaveEvent(
        DateTimeOffset capturedAt,
        string regionName,
        Bitmap annotatedImage,
        IReadOnlyList<ObjectDetection> detections)
    {
        var categories = detections
            .GroupBy(detection => detection.Label, StringComparer.Ordinal)
            .Select(group => new DetectionCategory(
                group.Key,
                group.Count(),
                group.Max(detection => detection.Confidence)))
            .ToArray();
        var localCaptureTime = capturedAt.ToLocalTime();
        var captureDirectory = Path.Combine(
            EvidenceDirectory,
            localCaptureTime.ToString("yyyy-MM-dd"),
            localCaptureTime.ToString("HH"));
        Directory.CreateDirectory(captureDirectory);
        var timestamp = localCaptureTime.ToString("yyyyMMdd-HHmmss-fffffff");
        var categoryNames = string.Join("+", categories.Select(category => MakeSafeFileName(category.Name)));
        var snapshotPath = Path.Combine(
            captureDirectory,
            $"{MakeSafeFileName(regionName)}-{categoryNames}-{timestamp}.png");

        using (var file = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            annotatedImage.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        }
        try
        {
            using var connection = OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO detection_events (captured_at_utc, region_name, categories_json, snapshot_path)
                VALUES ($captured_at_utc, $region_name, $categories_json, $snapshot_path);
                """;
            command.Parameters.AddWithValue("$captured_at_utc", capturedAt.ToUniversalTime().ToString("O"));
            command.Parameters.AddWithValue("$region_name", regionName);
            command.Parameters.AddWithValue("$categories_json", JsonSerializer.Serialize(categories));
            command.Parameters.AddWithValue("$snapshot_path", snapshotPath);
            command.ExecuteNonQuery();
            return snapshotPath;
        }
        catch
        {
            File.Delete(snapshotPath);
            throw;
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string MakeSafeFileName(string name)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safeName = new string(name.Select(character => invalidCharacters.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(safeName) ? "Camera" : safeName;
    }

    private sealed record DetectionCategory(string Name, int Count, float MaxConfidence);
}
