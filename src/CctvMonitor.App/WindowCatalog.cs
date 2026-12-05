using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CctvMonitor.App;

internal static class WindowCatalog
{
    public static IReadOnlyList<WindowTarget> GetVisibleWindows()
    {
        var windows = new List<WindowTarget>();
        var currentProcessId = GetCurrentProcessId();
        if (!EnumWindows((handle, _) =>
            {
                if (!IsWindowVisible(handle))
                {
                    return true;
                }

                var titleLength = GetWindowTextLength(handle);
                if (titleLength == 0)
                {
                    return true;
                }

                var title = new StringBuilder(titleLength + 1);
                if (GetWindowText(handle, title, title.Capacity) == 0)
                {
                    return true;
                }

                GetWindowThreadProcessId(handle, out var processId);
                if (processId != currentProcessId)
                {
                    windows.Add(new WindowTarget(handle, processId, title.ToString()));
                }

                return true;
            }, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate visible windows.");
        }

        return windows
            .OrderBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW", ExactSpelling = true)]
    private static extern int GetWindowTextLength(IntPtr handle);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maximumCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentProcessId();

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);
}
