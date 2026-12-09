# CCTV Monitor

A standalone Windows desktop application for locally monitoring an existing
iVMS-4200 session. The current prototype can capture a window and calibrate
multiple camera regions, and run on-demand object detection on one selected
region. Optional automatic monitoring checks saved regions while the app is
open. It does not connect to an NVR.

## Requirements

- Windows 10 version 2004 or later (Windows Graphics Capture support)
- .NET 10 SDK

## Run

From the repository root:

```powershell
dotnet run --project .\src\CctvMonitor.App\CctvMonitor.App.csproj
```

Choose the visible iVMS-4200 window and select **Capture full window**. Click
**Add camera region** and drag around a camera tile. Repeat for each tile; each
region is saved locally, listed by camera number, and outlined in the full-window
preview. Select a region in the list and choose **Capture selected region** to
preview its crop. **Capture all regions** saves one timestamped PNG per camera
to a folder you choose. **Remove selected** and **Clear all regions** update
the saved region configuration.

Regions are stored as normalized coordinates in your local application data,
so they scale with the captured window. Existing single-region settings migrate
automatically. Re-select regions if you change the iVMS camera layout.

## On-demand AI detection

Choose **Choose ONNX model** and select a YOLO11n detection model exported for
640 x 640 input and the standard 80-class COCO dataset. The app remembers the
model path on this PC and runs inference locally with ONNX Runtime on the CPU.
Choose a camera region, set the confidence threshold, and select **Detect
selected region**. The preview shows boxes for people, cars, motorcycles, buses,
and trucks. The status bar reports counts and elapsed time. Save the annotated
preview with **Save preview PNG**.

The app does not download model weights. If Ultralytics is installed, an ONNX
model can be exported from a command prompt with:

```powershell
yolo export model=yolo11n.pt format=onnx imgsz=640
```

Use model weights in accordance with their license. The detector currently
expects the standard YOLO detection output with 80 COCO classes; segmentation,
pose, and end-to-end NMS exports are not supported. Detection is on demand and
processes one region per click.

## Automatic detection monitoring

After selecting a compatible ONNX model and saving one or more camera regions,
choose **Start monitoring**. The app captures the selected iVMS window once per
scan and runs CPU inference on each saved region. The scan interval is
configurable from 2 to 60 seconds (default 5 seconds). If processing takes
longer than the chosen interval, the next scan starts immediately after the
current scan finishes.

When a supported person or vehicle category is detected above the confidence
threshold, the app saves an annotated PNG and adds an event to a local SQLite
database. Repeat snapshots for the same region and category are suppressed for
the same detected object while it remains visible. Objects are matched between
scans by category and bounding-box overlap in each camera region. A new snapshot
can be saved if that object has not been detected for at least 5 minutes.
Tracking is in memory and resets when the app restarts, so a car still parked
after a restart can trigger one new snapshot. Monitoring runs only while enabled
in the open app and stops with **Stop monitoring** or when the app closes. Keep
the iVMS window open and visible.

By default, evidence is stored locally under
`%LOCALAPPDATA%\CctvMonitor\captures\YYYY-MM-DD\HH`, using the PC's local date
and 24-hour time (for example `captures\2026-12-09\08`). Each hour gets its own
folder. Event metadata (UTC timestamp, camera region, detected categories, and
snapshot path) is stored in
`%LOCALAPPDATA%\CctvMonitor\detection-events.db`. Select **Open evidence
folder** in the app to view saved images. There is no cloud upload.