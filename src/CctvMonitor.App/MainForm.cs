using System.Diagnostics;

namespace CctvMonitor.App;

internal sealed class MainForm : Form
{
    private readonly ComboBox _windowSelector = new();
    private readonly Button _refreshButton = new();
    private readonly Button _captureFullButton = new();
    private readonly Button _addRegionButton = new();
    private readonly Button _captureRegionButton = new();
    private readonly Button _captureAllButton = new();
    private readonly Button _removeRegionButton = new();
    private readonly Button _clearRegionsButton = new();
    private readonly Button _saveButton = new();
    private readonly Button _modelButton = new();
    private readonly Button _detectButton = new();
    private readonly Button _monitorButton = new();
    private readonly Button _openEventsButton = new();
    private readonly NumericUpDown _confidenceThreshold = new();
    private readonly NumericUpDown _scanInterval = new();
    private readonly ListBox _regionList = new();
    private readonly RegionSelectionPictureBox _preview = new();
    private readonly Label _status = new();
    private readonly WindowsGraphicsCaptureService _captureService = new();
    private readonly YoloOnnxDetector _detector = new();
    private readonly DetectionEventStore _eventStore = new();
    private readonly DetectionTracker _detectionTracker = new(TimeSpan.FromMinutes(5));
    private readonly ToolTip _toolTip = new();
    private List<CameraRegion> _cameraRegions = [];
    private bool _previewShowsRegion;
    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private bool _isClosing;

    public MainForm()
    {
        Text = "CCTV Monitor - Automatic Detection";
        MinimumSize = new Size(900, 600);
        Size = new Size(1200, 800);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        Load += async (_, _) => await InitializeApplicationAsync();
        FormClosing += (_, _) =>
        {
            _isClosing = true;
            _monitorCancellation?.Cancel();
        };
        FormClosed += (_, _) =>
        {
            _preview.Image?.Dispose();
            _detector.Dispose();
            _toolTip.Dispose();
        };
    }

    private void BuildLayout()
    {
        var controls = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(12),
            BackColor = SystemColors.Control
        };

        controls.Controls.Add(new Label
        {
            Text = "Window:",
            AutoSize = true,
            Margin = new Padding(0, 8, 8, 0)
        });

        _windowSelector.DropDownStyle = ComboBoxStyle.DropDownList;
        _windowSelector.Width = 380;
        _windowSelector.Margin = new Padding(0, 3, 10, 0);
        _windowSelector.SelectedIndexChanged += (_, _) => UpdateControls();
        controls.Controls.Add(_windowSelector);

        ConfigureButton(_refreshButton, "Refresh windows", (_, _) => RefreshWindows());
        controls.Controls.Add(_refreshButton);

        ConfigureButton(_captureFullButton, "Capture full window", async (_, _) => await CaptureFullWindowAsync());
        controls.Controls.Add(_captureFullButton);

        ConfigureButton(_addRegionButton, "Add camera region", (_, _) => ToggleRegionSelection());
        controls.Controls.Add(_addRegionButton);

        ConfigureButton(_captureRegionButton, "Capture selected region", async (_, _) => await CaptureSelectedRegionAsync());
        controls.Controls.Add(_captureRegionButton);

        ConfigureButton(_captureAllButton, "Capture all regions", async (_, _) => await CaptureAllRegionsAsync());
        controls.Controls.Add(_captureAllButton);

        ConfigureButton(_modelButton, "Choose ONNX model", async (_, _) => await ChooseModelAsync());
        _modelButton.Width = 210;
        controls.Controls.Add(_modelButton);

        ConfigureButton(_detectButton, "Detect selected region", async (_, _) => await DetectSelectedRegionAsync());
        controls.Controls.Add(_detectButton);

        ConfigureButton(_monitorButton, "Start monitoring", async (_, _) => await ToggleMonitoringAsync());
        controls.Controls.Add(_monitorButton);

        controls.Controls.Add(new Label
        {
            Text = "Scan interval (seconds):",
            AutoSize = true,
            Margin = new Padding(6, 8, 4, 0)
        });
        _scanInterval.Minimum = 2;
        _scanInterval.Maximum = 60;
        _scanInterval.Value = 5;
        _scanInterval.Width = 55;
        controls.Controls.Add(_scanInterval);

        controls.Controls.Add(new Label
        {
            Text = "Confidence:",
            AutoSize = true,
            Margin = new Padding(6, 8, 4, 0)
        });
        _confidenceThreshold.DecimalPlaces = 2;
        _confidenceThreshold.Minimum = 0.05m;
        _confidenceThreshold.Maximum = 0.95m;
        _confidenceThreshold.Increment = 0.05m;
        _confidenceThreshold.Value = 0.35m;
        _confidenceThreshold.Width = 65;
        _confidenceThreshold.ValueChanged += (_, _) => UpdateControls();
        controls.Controls.Add(_confidenceThreshold);

        ConfigureButton(_saveButton, "Save preview PNG", (_, _) => SavePreview());
        controls.Controls.Add(_saveButton);

        ConfigureButton(_openEventsButton, "Open evidence folder", (_, _) => OpenEvidenceFolder());
        controls.Controls.Add(_openEventsButton);

        _regionList.Dock = DockStyle.Fill;
        _regionList.IntegralHeight = false;
        _regionList.SelectedIndexChanged += (_, _) =>
        {
            UpdateRegionOverlays();
            UpdateControls();
        };

        ConfigureButton(_removeRegionButton, "Remove selected", (_, _) => RemoveSelectedRegion());
        ConfigureButton(_clearRegionsButton, "Clear all regions", (_, _) => ClearCameraRegions());
        var regionButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(6)
        };
        regionButtons.Controls.Add(_removeRegionButton);
        regionButtons.Controls.Add(_clearRegionsButton);

        var regionPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        regionPanel.Controls.Add(_regionList);
        regionPanel.Controls.Add(regionButtons);
        regionPanel.Controls.Add(new Label
        {
            Text = "Camera regions",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(4, 4, 4, 8),
            Font = new Font(Font, FontStyle.Bold)
        });

        _preview.Dock = DockStyle.Fill;
        _preview.BackColor = Color.FromArgb(24, 28, 32);
        _preview.SizeMode = PictureBoxSizeMode.Zoom;
        _preview.SelectionCompleted += OnRegionSelectionCompleted;

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Size = new Size(1000, 600),
            FixedPanel = FixedPanel.Panel1,
            Panel1MinSize = 150,
            Panel2MinSize = 300,
            SplitterDistance = 205
        };
        split.Panel1.Controls.Add(regionPanel);
        split.Panel2.Controls.Add(_preview);

        _status.Dock = DockStyle.Bottom;
        _status.AutoSize = true;
        _status.Padding = new Padding(12, 8, 12, 8);
        _status.Text = "Select the iVMS-4200 window and capture it to configure camera regions.";

        Controls.Add(split);
        Controls.Add(_status);
        Controls.Add(controls);
        UpdateModelButton();
        UpdateControls();
    }

    private static void ConfigureButton(Button button, string text, EventHandler handler)
    {
        button.Text = text;
        button.AutoSize = true;
        button.Click += handler;
    }

    private async Task InitializeApplicationAsync()
    {
        try
        {
            _cameraRegions = CameraRegionStore.Load();
        }
        catch (Exception exception)
        {
            _cameraRegions = [];
            MessageBox.Show(
                this,
                $"Saved camera regions could not be loaded: {exception.Message}",
                "Camera region settings",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        RefreshRegionList();
        RefreshWindows();
        try
        {
            var modelPath = DetectionModelStore.Load();
            if (!string.IsNullOrWhiteSpace(modelPath))
            {
                if (!File.Exists(modelPath))
                {
                    _status.Text = $"Saved model not found: {modelPath}. Choose a YOLO11n ONNX model.";
                    return;
                }

                await Task.Run(() => _detector.LoadModel(modelPath));
                UpdateModelButton();
            }
        }
        catch (Exception exception)
        {
            _status.Text = $"Saved ONNX model could not be loaded: {exception.Message}";
        }

        if (!_detector.IsLoaded)
        {
            _status.Text = "Choose a YOLO11n ONNX model to enable CPU object detection.";
        }
        else
        {
            _status.Text = _cameraRegions.Count == 0
                ? "Capture the full window, then add a region for each camera tile."
                : $"Loaded {_cameraRegions.Count} camera region(s) and the ONNX model. Select a region to run detection.";
        }

        UpdateControls();
    }

    private void RefreshWindows()
    {
        var selectedHandle = (_windowSelector.SelectedItem as WindowTarget)?.Handle;
        var windows = WindowCatalog.GetVisibleWindows();
        _windowSelector.DataSource = windows.ToList();
        _windowSelector.DisplayMember = "DisplayName";

        if (selectedHandle != IntPtr.Zero)
        {
            _windowSelector.SelectedItem = windows.FirstOrDefault(window => window.Handle == selectedHandle);
        }

        _status.Text = windows.Count == 0
            ? "No other visible windows with titles were found."
            : $"Found {windows.Count} visible windows. Choose iVMS-4200.";
        UpdateControls();
    }

    private async Task CaptureFullWindowAsync()
    {
        if (_windowSelector.SelectedItem is not WindowTarget target)
        {
            _status.Text = "Select a window before capturing.";
            return;
        }

        SetCaptureControlsEnabled(false);
        _status.Text = $"Capturing the full window \"{target.Title}\"...";
        try
        {
            var image = await _captureService.CaptureWindowAsync(target, CancellationToken.None);
            SetPreviewImage(image, showsRegion: false);
            UpdateRegionOverlays();
            _status.Text = $"Captured {image.Width} x {image.Height}. Add or verify camera regions.";
        }
        catch (Exception exception)
        {
            ShowOperationError("Capture failed", exception);
        }
        finally
        {
            SetCaptureControlsEnabled(true);
        }
    }

    private async Task CaptureSelectedRegionAsync()
    {
        if (_regionList.SelectedItem is not CameraRegion region)
        {
            _status.Text = "Select a camera region first.";
            return;
        }

        if (_windowSelector.SelectedItem is not WindowTarget target)
        {
            _status.Text = "Select a window before capturing.";
            return;
        }

        SetCaptureControlsEnabled(false);
        _status.Text = $"Capturing {region.Name} from \"{target.Title}\"...";
        try
        {
            using var fullImage = await _captureService.CaptureWindowAsync(target, CancellationToken.None);
            var croppedImage = region.Crop(fullImage);
            SetPreviewImage(croppedImage, showsRegion: true);
            _status.Text = $"Captured {region.Name}: {croppedImage.Width} x {croppedImage.Height} pixels.";
        }
        catch (Exception exception)
        {
            ShowOperationError("Capture failed", exception);
        }
        finally
        {
            SetCaptureControlsEnabled(true);
        }
    }

    private async Task ChooseModelAsync()
    {
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Filter = "ONNX model (*.onnx)|*.onnx|All files (*.*)|*.*",
            Title = "Choose a YOLO11n 640px COCO detection model"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SetCaptureControlsEnabled(false);
        _status.Text = $"Loading ONNX model \"{Path.GetFileName(dialog.FileName)}\"...";
        try
        {
            await Task.Run(() => _detector.LoadModel(dialog.FileName));
            UpdateModelButton();
            try
            {
                DetectionModelStore.Save(dialog.FileName);
            }
            catch (Exception exception)
            {
                ShowOperationError("Model loaded, but its path could not be saved", exception);
                return;
            }

            _status.Text = $"Loaded {Path.GetFileName(dialog.FileName)}. Select a camera region and run detection.";
        }
        catch (Exception exception)
        {
            ShowOperationError("Could not load ONNX model", exception);
        }
        finally
        {
            SetCaptureControlsEnabled(true);
        }
    }

    private async Task DetectSelectedRegionAsync()
    {
        if (!_detector.IsLoaded)
        {
            _status.Text = "Choose a YOLO ONNX model before running detection.";
            return;
        }

        if (_regionList.SelectedItem is not CameraRegion region)
        {
            _status.Text = "Select a camera region before running detection.";
            return;
        }

        if (_windowSelector.SelectedItem is not WindowTarget target)
        {
            _status.Text = "Select a window before running detection.";
            return;
        }

        SetCaptureControlsEnabled(false);
        var stopwatch = Stopwatch.StartNew();
        _status.Text = $"Capturing {region.Name} and running CPU detection...";
        try
        {
            using var fullImage = await _captureService.CaptureWindowAsync(target, CancellationToken.None);
            using var crop = region.Crop(fullImage);
            var confidenceThreshold = (float)_confidenceThreshold.Value;
            var inferenceStopwatch = Stopwatch.StartNew();
            var detections = await Task.Run(() => _detector.Detect(crop, confidenceThreshold));
            inferenceStopwatch.Stop();
            var annotatedImage = YoloOnnxDetector.DrawDetections(crop, detections);
            SetPreviewImage(annotatedImage, showsRegion: true);
            stopwatch.Stop();
            var summary = detections.Count == 0
                ? "No supported objects above the confidence threshold."
                : string.Join(", ", detections
                    .GroupBy(detection => detection.Label)
                    .OrderBy(group => group.Key)
                    .Select(group => $"{group.Key}: {group.Count()}"));
            _status.Text =
                $"{region.Name}: {summary} ({inferenceStopwatch.Elapsed.TotalMilliseconds:F0} ms inference; " +
                $"{stopwatch.Elapsed.TotalMilliseconds:F0} ms total, CPU).";
        }
        catch (Exception exception)
        {
            ShowOperationError("AI detection failed", exception);
        }
        finally
        {
            SetCaptureControlsEnabled(true);
        }
    }

    private async Task ToggleMonitoringAsync()
    {
        if (_monitorTask is { IsCompleted: false })
        {
            _monitorCancellation?.Cancel();
            _status.Text = "Stopping automatic monitoring...";
            await _monitorTask;
            return;
        }

        if (!_detector.IsLoaded)
        {
            _status.Text = "Choose a YOLO ONNX model before starting monitoring.";
            return;
        }

        if (_cameraRegions.Count == 0)
        {
            _status.Text = "Add at least one camera region before starting monitoring.";
            return;
        }

        if (_windowSelector.SelectedItem is not WindowTarget target)
        {
            _status.Text = "Select the iVMS window before starting monitoring.";
            return;
        }

        try
        {
            _eventStore.Initialize();
        }
        catch (Exception exception)
        {
            ShowOperationError("Could not initialize local event storage", exception);
            return;
        }

        _monitorCancellation?.Dispose();
        _monitorCancellation = new CancellationTokenSource();
        var interval = TimeSpan.FromSeconds((double)_scanInterval.Value);
        var regions = _cameraRegions.ToArray();
        _monitorTask = MonitorLoopAsync(target, regions, interval, _monitorCancellation.Token);
        UpdateControls();
        _status.Text =
            $"Monitoring {regions.Length} camera region(s) every {interval.TotalSeconds:F0}s. " +
            $"Evidence folder: {_eventStore.EvidenceDirectory}";
        await _monitorTask;
    }

    private async Task MonitorLoopAsync(
        WindowTarget target,
        IReadOnlyList<CameraRegion> regions,
        TimeSpan interval,
        CancellationToken cancellationToken)
    {
        var savedEvents = 0;
        var lastError = string.Empty;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var scanStarted = Stopwatch.StartNew();
                lastError = string.Empty;
                try
                {
                    using var fullImage = await _captureService.CaptureWindowAsync(target, cancellationToken);
                    var capturedAt = DateTimeOffset.UtcNow;
                    foreach (var region in regions)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            using var crop = region.Crop(fullImage);
                            var confidenceThreshold = (float)_confidenceThreshold.Value;
                            var detections = await Task.Run(
                                () => _detector.Detect(crop, confidenceThreshold),
                                cancellationToken);
                            cancellationToken.ThrowIfCancellationRequested();
                            var newObjects = _detectionTracker.Update(
                                region.Name,
                                detections,
                                capturedAt);
                            if (newObjects.Count == 0)
                            {
                                continue;
                            }

                            using var annotated = YoloOnnxDetector.DrawDetections(crop, detections);
                            var snapshotPath = _eventStore.SaveEvent(
                                capturedAt,
                                region.Name,
                                annotated,
                                newObjects.Select(candidate => candidate.Detection).ToArray());
                            _detectionTracker.MarkSaved(newObjects);
                            savedEvents++;
                            Trace.TraceInformation(
                                "Saved detection event for {0} ({1}) to {2}",
                                region.Name,
                                string.Join(", ", newObjects.Select(candidate => candidate.Detection.Label).Distinct()),
                                snapshotPath);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            lastError = $"{region.Name}: {exception.Message}";
                            Trace.TraceError("Monitoring failed for {0}: {1}", region.Name, exception);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    lastError = exception.Message;
                    Trace.TraceError("Monitoring scan failed: {0}", exception);
                }

                scanStarted.Stop();
                if (!_isClosing && !IsDisposed && !Disposing)
                {
                    _status.Text = string.IsNullOrEmpty(lastError)
                        ? $"Monitoring {regions.Count} region(s). Scans take {scanStarted.Elapsed.TotalSeconds:F1}s; " +
                          $"{savedEvents} evidence event(s) saved. Same object repeats suppressed until absent 5 minutes."
                        : $"Monitoring; last error: {lastError}. Will retry next scan.";
                }

                var delay = interval - scanStarted.Elapsed;
                if (delay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(delay, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            if (!_isClosing && !IsDisposed && !Disposing)
            {
                _monitorTask = null;
                _monitorCancellation?.Dispose();
                _monitorCancellation = null;
                UpdateControls();
                _status.Text = $"Monitoring stopped. Saved {savedEvents} evidence event(s) this session.";
            }
        }
    }

    private void OpenEvidenceFolder()
    {
        try
        {
            _eventStore.Initialize();
            Process.Start(new ProcessStartInfo
            {
                FileName = _eventStore.EvidenceDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            ShowOperationError("Could not open the evidence folder", exception);
        }
    }

    private async Task CaptureAllRegionsAsync()
    {
        if (_cameraRegions.Count == 0)
        {
            _status.Text = "Add at least one camera region before capturing all.";
            return;
        }

        if (_windowSelector.SelectedItem is not WindowTarget target)
        {
            _status.Text = "Select a window before capturing.";
            return;
        }

        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where to save one PNG snapshot per camera region.",
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SetCaptureControlsEnabled(false);
        try
        {
            _status.Text = $"Capturing {_cameraRegions.Count} camera regions...";
            using var fullImage = await _captureService.CaptureWindowAsync(target, CancellationToken.None);
            var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            foreach (var region in _cameraRegions)
            {
                using var crop = region.Crop(fullImage);
                var fileName = $"{MakeSafeFileName(region.Name)}-{timestamp}.png";
                var path = Path.Combine(dialog.SelectedPath, fileName);
                crop.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }

            var selectedRegion = _regionList.SelectedItem as CameraRegion;
            if (selectedRegion is not null)
            {
                using var preview = selectedRegion.Crop(fullImage);
                SetPreviewImage((Bitmap)preview.Clone(), showsRegion: true);
            }

            _status.Text = $"Saved {_cameraRegions.Count} region snapshots to {dialog.SelectedPath}.";
        }
        catch (Exception exception)
        {
            ShowOperationError("Capture all failed", exception);
        }
        finally
        {
            SetCaptureControlsEnabled(true);
        }
    }

    private void ToggleRegionSelection()
    {
        if (_preview.Image is null || _previewShowsRegion)
        {
            _status.Text = "Capture the full window before adding camera regions.";
            return;
        }

        _preview.SelectionMode = !_preview.SelectionMode;
        _addRegionButton.Text = _preview.SelectionMode ? "Cancel region selection" : "Add camera region";
        _status.Text = _preview.SelectionMode
            ? "Drag around one camera tile. The new region will be named and saved automatically."
            : "Region selection canceled.";
    }

    private void OnRegionSelectionCompleted(Rectangle rectangle)
    {
        if (_preview.Image is null)
        {
            return;
        }

        if (rectangle.Width < 8 || rectangle.Height < 8)
        {
            _status.Text = "The selected area is too small. Drag a region at least 8 x 8 pixels.";
            return;
        }

        var name = GetNextRegionName();
        _cameraRegions.Add(CameraRegion.FromPixels(name, rectangle, _preview.Image.Size));
        try
        {
            SaveCameraRegions();
            _preview.SelectionMode = false;
            _addRegionButton.Text = "Add camera region";
            RefreshRegionList(name);
            UpdateRegionOverlays();
            _status.Text = $"{name} saved ({rectangle.Width} x {rectangle.Height} pixels). Add another camera tile or capture a region.";
        }
        catch (Exception exception)
        {
            _cameraRegions.RemoveAt(_cameraRegions.Count - 1);
            ShowOperationError("Camera region settings", exception);
        }

        UpdateControls();
    }

    private string GetNextRegionName()
    {
        var number = 1;
        while (_cameraRegions.Any(region => region.Name.Equals($"Camera {number}", StringComparison.OrdinalIgnoreCase)))
        {
            number++;
        }

        return $"Camera {number}";
    }

    private void RemoveSelectedRegion()
    {
        if (_regionList.SelectedItem is not CameraRegion region)
        {
            return;
        }

        var index = _regionList.SelectedIndex;
        _cameraRegions.Remove(region);
        try
        {
            SaveCameraRegions();
            RefreshRegionList();
            _regionList.SelectedIndex = _cameraRegions.Count == 0 ? -1 : Math.Min(index, _cameraRegions.Count - 1);
            UpdateRegionOverlays();
            _status.Text = $"{region.Name} removed.";
        }
        catch (Exception exception)
        {
            _cameraRegions.Insert(index, region);
            RefreshRegionList(region.Name);
            ShowOperationError("Camera region settings", exception);
        }

        UpdateControls();
    }

    private void ClearCameraRegions()
    {
        if (_cameraRegions.Count == 0)
        {
            return;
        }

        var previousRegions = _cameraRegions;
        _cameraRegions = [];
        try
        {
            SaveCameraRegions();
            RefreshRegionList();
            UpdateRegionOverlays();
            _status.Text = "All camera regions cleared.";
        }
        catch (Exception exception)
        {
            _cameraRegions = previousRegions;
            RefreshRegionList();
            UpdateRegionOverlays();
            ShowOperationError("Camera region settings", exception);
        }

        UpdateControls();
    }

    private void SaveCameraRegions() => CameraRegionStore.Save(_cameraRegions);

    private void RefreshRegionList(string? selectedName = null)
    {
        _regionList.DataSource = null;
        _regionList.DataSource = _cameraRegions.ToList();
        _regionList.DisplayMember = nameof(CameraRegion.DisplayName);
        if (selectedName is not null)
        {
            _regionList.SelectedItem = _cameraRegions.FirstOrDefault(region => region.Name == selectedName);
        }
    }

    private void UpdateRegionOverlays()
    {
        if (_preview.Image is null || _previewShowsRegion)
        {
            _preview.SetRegions([], Size.Empty, -1);
            return;
        }

        _preview.SetRegions(_cameraRegions, _preview.Image.Size, _regionList.SelectedIndex);
    }

    private void UpdateModelButton()
    {
        var modelPath = _detector.ModelPath;
        _modelButton.Text = modelPath is null
            ? "Choose ONNX model"
            : $"Model: {Path.GetFileName(modelPath)}";
        _toolTip.SetToolTip(_modelButton, modelPath ?? "Choose a YOLO11n 640px COCO ONNX model.");
    }

    private void SetPreviewImage(Bitmap image, bool showsRegion)
    {
        var previousImage = _preview.Image;
        _preview.Image = image;
        previousImage?.Dispose();
        _previewShowsRegion = showsRegion;
        _preview.SetRegions([], Size.Empty, -1);
        _preview.SelectionMode = false;
        _addRegionButton.Text = "Add camera region";
        UpdateControls();
    }

    private void SavePreview()
    {
        if (_preview.Image is null)
        {
            return;
        }

        using var dialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = "png",
            FileName = $"cctv-capture-{DateTime.Now:yyyyMMdd-HHmmss}.png",
            Filter = "PNG image (*.png)|*.png",
            Title = "Save captured image"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _preview.Image.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png);
            _status.Text = $"Saved captured image to {dialog.FileName}.";
        }
        catch (Exception exception)
        {
            ShowOperationError("Save failed", exception);
        }
    }

    private void ShowOperationError(string title, Exception exception)
    {
        _status.Text = $"{title}: {exception.Message}";
        MessageBox.Show(this, exception.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static string MakeSafeFileName(string name)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safeName = new string(name.Select(character => invalidCharacters.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(safeName) ? "Camera" : safeName;
    }

    private void SetCaptureControlsEnabled(bool enabled)
    {
        var hasWindow = _windowSelector.SelectedItem is WindowTarget;
        var hasRegions = _cameraRegions.Count > 0;
        var hasSelectedRegion = _regionList.SelectedItem is CameraRegion;
        var monitoring = _monitorTask is { IsCompleted: false };
        var canInteract = enabled && !monitoring;

        _windowSelector.Enabled = canInteract;
        _refreshButton.Enabled = canInteract;
        _captureFullButton.Enabled = canInteract && hasWindow;
        _addRegionButton.Enabled = canInteract && _preview.Image is not null && !_previewShowsRegion;
        _captureRegionButton.Enabled = canInteract && hasWindow && hasSelectedRegion;
        _captureAllButton.Enabled = canInteract && hasWindow && hasRegions;
        _modelButton.Enabled = canInteract;
        _detectButton.Enabled = canInteract && hasWindow && hasSelectedRegion && _detector.IsLoaded;
        _confidenceThreshold.Enabled = canInteract && _detector.IsLoaded;
        _scanInterval.Enabled = canInteract;
        _monitorButton.Text = monitoring ? "Stop monitoring" : "Start monitoring";
        _monitorButton.Enabled = enabled && (monitoring || (hasWindow && hasRegions && _detector.IsLoaded));
        _removeRegionButton.Enabled = canInteract && hasSelectedRegion;
        _clearRegionsButton.Enabled = canInteract && hasRegions;
        _saveButton.Enabled = canInteract && _preview.Image is not null;
        _openEventsButton.Enabled = enabled;
        _regionList.Enabled = canInteract;
        _preview.Enabled = canInteract;
    }

    private void UpdateControls() => SetCaptureControlsEnabled(true);
}
