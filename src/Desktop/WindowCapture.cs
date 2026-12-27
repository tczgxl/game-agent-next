using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using GameAgent.Session;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace GameAgent.Desktop;

internal sealed record GameWindow(nint Handle, uint Pid, string Title)
{
    public string AppName { get; init; } = "";
    public bool IsOuterWilds => AppName.Equals("OuterWilds", StringComparison.OrdinalIgnoreCase);
    public string Name => IsOuterWilds ? "星际拓荒  ·  Outer Wilds" : Title;
    public bool Minimized => Native.IsIconic(Handle);
    public bool Available => Alive && !Minimized && Native.IsWindowVisible(Handle) && !Native.Cloaked(Handle);
    public string Label => $"{Name}    ·    {AppName}    /    {Pid}" + (Minimized ? "    ·    已最小化，切回后连接" : "");
    public override string ToString() => Title;
    public bool Alive => Native.IsWindow(Handle) &&
        Native.GetWindowThreadProcessId(Handle, out var pid) != 0 && pid == Pid;
    public bool Focused => Alive && Native.GetForegroundWindow() == Handle && !Native.IsIconic(Handle);

    public bool Matches(string term) => Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        Name.Contains(term, StringComparison.OrdinalIgnoreCase) || Pid.ToString() == term;

    internal static GameWindow? Inspect(nint window)
    {
        if (!Native.IsWindowVisible(window) || Native.Cloaked(window)) return null;
        Native.GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || Native.GetShellWindow() == window) return null;
        bool minimized = Native.IsIconic(window);
        if (!minimized && (!Native.Bounds(window, out var rect) || rect.Width <= 160 || rect.Height <= 100)) return null;
        var title = new StringBuilder(300);
        Native.GetWindowText(window, title, title.Capacity);
        var name = title.ToString().Trim();
        if (name == "Program Manager") return null;
        string app = "进程";
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            app = proc.ProcessName;
            if (name.Length == 0 && proc.MainWindowHandle != window) return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            if (name.Length == 0) return null;
        }
        return new(window, pid, name.Length == 0 ? "无标题窗口" : name) { AppName = app };
    }

    public static List<GameWindow> Visible()
    {
        var items = new List<GameWindow>();
        Native.EnumWindows((window, _) =>
        {
            Native.GetWindowThreadProcessId(window, out var pid);
            if (pid != Environment.ProcessId && Inspect(window) is { } item && item.Pid == pid)
                items.Add(item);
            return true;
        }, 0);
        return items.OrderBy(i => i.Minimized).ToList();
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    internal delegate bool EnumCallback(nint hwnd, nint arg);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumCallback callback, nint lParam);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int ReadCloaked(nint window, int attribute, out int cloaked, int size);
    internal static bool Cloaked(nint window) => ReadCloaked(window, 14, out int value, sizeof(int)) == 0 && value != 0;
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetShellWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(nint hwnd, StringBuilder title, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attr, out Rect rect, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    internal static bool Bounds(nint hwnd, out Rect rect) =>
        DwmGetWindowAttribute(hwnd, 9, out rect, 16) == 0 || GetWindowRect(hwnd, out rect);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern nint GetStyle(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern nint SetStyle(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string value, int length, out nint hstr);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint hstr);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint pointer);
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint mod, uint flags,
        nint levels, uint count, uint sdk, out nint device, nint level, nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint result);

    // IGraphicsCaptureItemInterop uses slot 3 for HWND and slot 4 for HMONITOR.
    internal static unsafe GraphicsCaptureItem CaptureItem(nint handle, bool monitor)
    {
        if (handle == 0) throw new ArgumentException("没有可用的采集来源。");
        const string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var name));
        nint factory = 0, raw = 0;
        try
        {
            Guid interop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
            Guid item = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, in interop, out factory));
            var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[monitor ? 4 : 3];
            Marshal.ThrowExceptionForHR(create(factory, handle, &item, &raw));
            return GraphicsCaptureItem.FromAbi(raw);
        }
        finally
        {
            if (raw != 0) Marshal.Release(raw);
            if (factory != 0) Marshal.Release(factory);
            WindowsDeleteString(name);
        }
    }

    internal static IDirect3DDevice Device()
    {
        nint device = 0, dxgi = 0, inspectable = 0;
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out device, 0, 0));
            var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            if (inspectable != 0) Marshal.Release(inspectable);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (device != 0) Marshal.Release(device);
        }
    }
}

internal sealed class WindowCapture : IFrameSource
{
    private readonly GameWindow? window;
    private readonly nint monitor;
    internal WindowCapture(GameWindow window) => this.window = window;
    private WindowCapture(nint monitor) => this.monitor = monitor;
    internal static WindowCapture ForDisplay(nint handle) => new(handle);
    public event Action<Frame>? Captured;
    public event Action<string>? Lost;
    private GraphicsCaptureItem? item;
    private Direct3D11CaptureFramePool? pool;
    private GraphicsCaptureSession? session;
    private IDirect3DDevice? device;
    private Windows.Graphics.SizeInt32 size;
    private volatile bool closed;
    private readonly PeriodicTimer timer = new(TimeSpan.FromMilliseconds(1000.0 / 15));
    private byte[] pixels = [];

    public void Start()
    {
        if (window?.Available == false || !GraphicsCaptureSession.IsSupported())
            throw new InvalidOperationException("无法采集画面。请使用窗口化或无边框模式。");
        item = Native.CaptureItem(window?.Handle ?? monitor, window == null);
        item.Closed += OnClosed;
        size = item.Size;
        device = Native.Device();
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        session.StartCapture();
        _ = Task.Run(Pump);
    }

    private void OnClosed(GraphicsCaptureItem sender, object args)
    {
        if (!closed) Lost?.Invoke(window == null ? "显示器不可用。已停止全屏采集。" : "选中的窗口已关闭。已清除画面。");
    }

    private async Task Pump()
    {
        try
        {
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false) && !closed)
                await Latest(pool!).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            if (!closed) Lost?.Invoke($"画面采集已暂停。请检查窗口权限或重新选择。({e.HResult:X8})");
        }
    }

    private async Task Latest(Direct3D11CaptureFramePool sender)
    {
        // Keep the most recent surface. A final frame is still consumed if presentation stops.
        var now = Environment.TickCount64;
        using var first = sender.TryGetNextFrame();
        if (first == null || closed || window?.Minimized == true) return;
        using var second = sender.TryGetNextFrame();
        var frame = second ?? first;
        if (window?.Alive == false) { Lost?.Invoke("窗口已不可用，请重新选择。"); return; }
        var next = frame.ContentSize;
        if (next.Width < 2 || next.Height < 2 || (long)next.Width * next.Height > 33554432) return;
        if (next.Width != size.Width || next.Height != size.Height)
        {
            size = next;
            second?.Dispose();
            first.Dispose();
            sender.Recreate(device!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, next);
            return;
        }
        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
        if (closed || bitmap.PixelWidth != size.Width || bitmap.PixelHeight != size.Height) return;
        int count = checked(size.Width * size.Height * 4);
        if (pixels.Length != count) pixels = new byte[count];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        var image = Scale(pixels, size.Width, size.Height, now);
        if (!closed) Captured?.Invoke(image);
    }

    public static Frame Scale(byte[] bgra, int w, int h, long timestamp)
    {
        double k = Math.Min(1, Math.Min(960.0 / w, 540.0 / h));
        int width = Math.Max(2, (int)Math.Round(k * w)), height = Math.Max(2, (int)Math.Round(k * h));
        var data = GC.AllocateUninitializedArray<byte>(width * height * 4);
        var source = MemoryMarshal.Cast<byte, int>(bgra);
        var dest = MemoryMarshal.Cast<byte, int>(data.AsSpan());
        for (int y = 0; y < height; y++)
        {
            int row = y * h / height * w;
            for (int x = 0; x < width; x++) dest[y * width + x] = source[row + x * w / width] | unchecked((int)0xff000000);
        }
        return new(data, width, height, timestamp);
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        if (item != null) item.Closed -= OnClosed;
        timer.Dispose();
        session?.Dispose();
        pool?.Dispose();
        device?.Dispose();
        pixels = [];
    }
}
