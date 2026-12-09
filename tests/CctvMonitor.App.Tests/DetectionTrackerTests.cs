using System.Drawing;
using CctvMonitor.App;
using Xunit;

namespace CctvMonitor.App.Tests;

public sealed class DetectionTrackerTests
{
    private static readonly TimeSpan RearmTimeout = TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);
    private static readonly ObjectDetection ParkedCar = new("Car", 0.9f, new Rectangle(100, 100, 180, 110));

    [Fact]
    public void ContinuouslyDetectedParkedCarDoesNotTriggerAgain()
    {
        var tracker = new DetectionTracker(RearmTimeout);
        var firstDetection = tracker.Update("Camera 1", [ParkedCar], Start);
        tracker.MarkSaved(firstDetection);

        for (var scan = 1; scan <= 180; scan++)
        {
            var detections = tracker.Update(
                "Camera 1",
                [ParkedCar],
                Start.AddSeconds(scan * 5));

            Assert.Empty(detections);
        }
    }

    [Fact]
    public void DifferentNearbyCarCanTriggerImmediately()
    {
        var tracker = new DetectionTracker(RearmTimeout);
        var firstDetection = tracker.Update("Camera 1", [ParkedCar], Start);
        tracker.MarkSaved(firstDetection);

        var differentCar = new ObjectDetection("Car", 0.87f, new Rectangle(400, 100, 180, 110));
        var newDetections = tracker.Update("Camera 1", [ParkedCar, differentCar], Start.AddSeconds(5));

        Assert.Collection(newDetections, detection => Assert.Equal(differentCar, detection.Detection));
    }

    [Fact]
    public void CarCanTriggerAgainAfterFiveMinutesAbsent()
    {
        var tracker = new DetectionTracker(RearmTimeout);
        var firstDetection = tracker.Update("Camera 1", [ParkedCar], Start);
        tracker.MarkSaved(firstDetection);

        var returnedAt = Start.Add(RearmTimeout);
        var returnedDetections = tracker.Update("Camera 1", [ParkedCar], returnedAt);

        Assert.Collection(returnedDetections, detection => Assert.Equal(ParkedCar, detection.Detection));
    }
}
