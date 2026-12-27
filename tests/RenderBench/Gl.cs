using System.Runtime.InteropServices;

namespace PresentationBench;

// System OpenGL 1.1, one private window DC. The driver chooses its normal swap interval.
internal sealed class Gl : IDisposable
{
    private readonly nint _window, _dc, _context;
    internal string Renderer { get; }
    internal int? DriverSwapInterval()
    {
        var address = wglGetProcAddress("wglGetSwapIntervalEXT");
        if (address.ToInt64() is -1 or 0 or 1 or 2 or 3) return null;
        return Marshal.GetDelegateForFunctionPointer<GetInterval>(address)();
    }
    internal Gl(nint window)
    {
        _window = window;
        _dc = GetDC(window);
        try
        {
            var format = new PixelFormat
            {
                Size = 40, Version = 1, Flags = 0x25, // DOUBLEBUFFER | DRAW_TO_WINDOW | SUPPORT_OPENGL
                ColorBits = 24, DepthBits = 24
            };
            int id = ChoosePixelFormat(_dc, in format);
            if (_dc == 0 || id == 0 || !SetPixelFormat(_dc, id, in format) ||
                (_context = wglCreateContext(_dc)) == 0 || !wglMakeCurrent(_dc, _context))
                throw new InvalidOperationException("Cannot create a double-buffered desktop OpenGL context.");
            // Classify GL_RENDERER locally. Do not export device IDs or the full driver string.
            string device = Marshal.PtrToStringAnsi(glGetString(0x1F01)) ?? "";
            Renderer = new[] { "NVIDIA", "Radeon", "AMD", "Intel", "GDI Generic", "llvmpipe" }
                .FirstOrDefault(s => device.Contains(s, StringComparison.OrdinalIgnoreCase)) ?? "Other";
            if (Renderer is "GDI Generic" or "llvmpipe")
                throw new InvalidOperationException("Software OpenGL detected. Use a local desktop with graphics drivers.");
        }
        catch { Dispose(); throw; }
    }

    internal void Present()
    {
        if (glGetError() != 0 || !SwapBuffers(_dc))
            throw new InvalidOperationException("OpenGL draw or SwapBuffers failed.");
    }

    public void Dispose()
    {
        if (_context != 0) { wglMakeCurrent(0, 0); wglDeleteContext(_context); }
        if (_dc != 0) ReleaseDC(_window, _dc);
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct PixelFormat
    {
        [FieldOffset(0)] public ushort Size;
        [FieldOffset(2)] public ushort Version;
        [FieldOffset(4)] public uint Flags;
        [FieldOffset(9)] public byte ColorBits;
        [FieldOffset(23)] public byte DepthBits;
    }

    private const string Lib = "opengl32.dll";
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetInterval();
    [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi)] private static extern nint wglGetProcAddress(string name);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern int ChoosePixelFormat(nint dc, in PixelFormat format);
    [DllImport("gdi32.dll")] private static extern bool SetPixelFormat(nint dc, int index, in PixelFormat format);
    [DllImport("gdi32.dll")] private static extern bool SwapBuffers(nint dc);
    [DllImport(Lib)] private static extern nint wglCreateContext(nint dc);
    [DllImport(Lib)] private static extern bool wglMakeCurrent(nint dc, nint context);
    [DllImport(Lib)] private static extern bool wglDeleteContext(nint context);
    [DllImport(Lib)] private static extern uint glGetError();
    [DllImport(Lib)] private static extern nint glGetString(uint name);
    [DllImport(Lib)] internal static extern void glViewport(int x, int y, int width, int height);
    [DllImport(Lib)] internal static extern void glMatrixMode(uint mode);
    [DllImport(Lib)] internal static extern void glFrustum(double l, double r, double b, double t, double n, double f);
    [DllImport(Lib)] internal static extern void glEnable(uint cap);
    [DllImport(Lib)] internal static extern void glDisable(uint cap);
    [DllImport(Lib)] internal static extern void glClear(uint mask);
    [DllImport(Lib)] internal static extern void glBegin(uint mode);
    [DllImport(Lib)] internal static extern void glColor3ub(byte r, byte g, byte b);
    [DllImport(Lib)] internal static extern void glVertex3d(double x, double y, double z);
    [DllImport(Lib)] internal static extern void glEnd();
}
