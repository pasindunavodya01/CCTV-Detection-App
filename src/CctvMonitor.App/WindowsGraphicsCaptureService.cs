using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace CctvMonitor.App;

internal sealed class WindowsGraphicsCaptureService
{
    private static readonly Guid GraphicsCaptureItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid DxgiDeviceId = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");

    public async Task<Bitmap> CaptureWindowAsync(WindowTarget target, CancellationToken cancellationToken)
    {
        if (!GraphicsCaptureSession.IsSupported())
        {
            throw new NotSupportedException("Windows Graphics Capture is not supported on this PC.");
        }

        if (!IsWindow(target.Handle) ||
            GetWindowThreadProcessId(target.Handle, out var processId) == 0 ||
            processId != target.ProcessId)
        {
            throw new InvalidOperationException("The selected window has closed or changed. Refresh the window list and try again.");
        }

        var item = CreateCaptureItem(target.Handle);
        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new InvalidOperationException("The selected window has no capturable content.");
        }

        using var device = CreateDirect3DDevice();
        using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            size);
        using var session = framePool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        session.StartCapture();

        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            using var frame = framePool.TryGetNextFrame();
            if (frame is not null)
            {
                if (frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height)
                {
                    throw new InvalidOperationException("The selected window changed size during capture. Please try again.");
                }

                using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
                return ConvertToBitmap(bitmap);
            }

            await Task.Delay(20, timeout.Token);
        }
    }

    private static GraphicsCaptureItem CreateCaptureItem(IntPtr windowHandle)
    {
        const string runtimeClassName = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(runtimeClassName, runtimeClassName.Length, out var className));
        IntPtr factoryPointer = IntPtr.Zero;
        IntPtr itemPointer = IntPtr.Zero;
        try
        {
            var interopId = typeof(IGraphicsCaptureItemInterop).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(className, ref interopId, out factoryPointer));
            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPointer);
            try
            {
                var itemId = GraphicsCaptureItemId;
                Marshal.ThrowExceptionForHR(interop.CreateForWindow(windowHandle, ref itemId, out itemPointer));
                return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPointer);
            }
            finally
            {
                Marshal.ReleaseComObject(interop);
            }
        }
        finally
        {
            if (itemPointer != IntPtr.Zero)
            {
                Marshal.Release(itemPointer);
            }

            if (factoryPointer != IntPtr.Zero)
            {
                Marshal.Release(factoryPointer);
            }

            WindowsDeleteString(className);
        }
    }

    private static IDirect3DDevice CreateDirect3DDevice()
    {
        IntPtr nativeDevice = IntPtr.Zero;
        IntPtr context = IntPtr.Zero;
        IntPtr dxgiDevice = IntPtr.Zero;
        IntPtr graphicsDevice = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(
                IntPtr.Zero,
                DriverTypeHardware,
                IntPtr.Zero,
                DeviceCreationBgraSupport,
                IntPtr.Zero,
                0,
                D3D11SdkVersion,
                out nativeDevice,
                out _,
                out context));

            var dxgiDeviceId = DxgiDeviceId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(nativeDevice, in dxgiDeviceId, out dxgiDevice));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out graphicsDevice));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(graphicsDevice);
        }
        finally
        {
            if (graphicsDevice != IntPtr.Zero)
            {
                Marshal.Release(graphicsDevice);
            }

            if (dxgiDevice != IntPtr.Zero)
            {
                Marshal.Release(dxgiDevice);
            }

            if (context != IntPtr.Zero)
            {
                Marshal.Release(context);
            }

            if (nativeDevice != IntPtr.Zero)
            {
                Marshal.Release(nativeDevice);
            }
        }
    }

    private static Bitmap ConvertToBitmap(SoftwareBitmap source)
    {
        using var converted = SoftwareBitmap.Convert(source, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var rowLength = checked(width * 4);
        var buffer = new Windows.Storage.Streams.Buffer(checked((uint)(rowLength * height)));
        converted.CopyToBuffer(buffer);

        using var reader = DataReader.FromBuffer(buffer);
        var pixels = new byte[checked(rowLength * height)];
        reader.ReadBytes(pixels);

        var result = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        try
        {
            var bitmapData = result.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppPArgb);
            try
            {
                for (var row = 0; row < height; row++)
                {
                    Marshal.Copy(pixels, row * rowLength, IntPtr.Add(bitmapData.Scan0, row * bitmapData.Stride), rowLength);
                }
            }
            finally
            {
                result.UnlockBits(bitmapData);
            }
        }
        catch
        {
            result.Dispose();
            throw;
        }

        return result;
    }

    private const int DriverTypeHardware = 1;
    private const uint DeviceCreationBgraSupport = 0x20;
    private const uint D3D11SdkVersion = 7;

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig]
        int CreateForWindow(IntPtr window, ref Guid interfaceId, out IntPtr item);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsCreateString(
        [MarshalAs(UnmanagedType.LPWStr)] string source,
        int length,
        out IntPtr value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr className, ref Guid interfaceId, out IntPtr factory);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelsCount,
        uint sdkVersion,
        out IntPtr device,
        out int featureLevel,
        out IntPtr immediateContext);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}
