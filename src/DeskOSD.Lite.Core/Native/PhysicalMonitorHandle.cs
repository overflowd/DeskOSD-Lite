namespace DeskOSD.Lite.Core.Native;

public sealed class PhysicalMonitorHandle : IDisposable
{
    private readonly IDdcBackend _backend;
    private int _disposed;

    public IntPtr Handle { get; }

    public PhysicalMonitorHandle(IntPtr handle, IDdcBackend backend)
    {
        Handle = handle;
        _backend = backend;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && Handle != IntPtr.Zero)
        {
            _backend.DestroyMonitorHandle(Handle);
        }
    }
}
