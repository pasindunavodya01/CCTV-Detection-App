namespace CctvMonitor.App;

internal sealed record WindowTarget(IntPtr Handle, uint ProcessId, string Title)
{
    public string DisplayName => $"{Title} (PID {ProcessId})";
}
