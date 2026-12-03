using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace WslContainersDesktop_App.Hosting;

internal sealed class TerminalNativeWindow : IDisposable
{
    private const uint ChildStyle = 0x40000000 | 0x04000000 | 0x02000000;
    private const uint NoActivate = 0x08000000;
    private (int X, int Y, int Width, int Height, int Left, int Top, int Right, int Bottom)? _layout;
    private NativeRect _rootBounds;
    private bool _visible;

    internal nint Handle { get; private set; }

    internal static bool IsAttached(FrameworkElement host)
    {
        if (host.XamlRoot?.Content is not { } root) return false;
        // Loaded/Unloaded bookkeeping can lag a reattached WinUI element.
        for (DependencyObject? element = host; element is not null; element = VisualTreeHelper.GetParent(element))
            if (ReferenceEquals(element, root)) return true;
        return false;
    }

    internal TerminalNativeWindow(nint parent = default)
    {
        // A parked browser must never activate an invisible top-level window.
        Handle = CreateWindowEx(parent == 0 ? NoActivate : 0, "STATIC", "",
            parent == 0 ? 0 : ChildStyle,
            0, 0, 1, 1, parent, 0, 0, 0);
        if (Handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal (Rect Bounds, bool Visible, bool Moved) Update(FrameworkElement host, Rect viewport)
    {
        XamlRoot root = host.XamlRoot;
        double scale = root.RasterizationScale;
        Point origin = host.TransformToVisual(root.Content).TransformPoint(default);
        int width = Math.Max(1, (int)Math.Ceiling(host.ActualWidth * scale));
        int height = Math.Max(1, (int)Math.Ceiling(host.ActualHeight * scale));
        int left = (int)Math.Clamp(Math.Ceiling(viewport.Left * scale), 0, width);
        int top = (int)Math.Clamp(Math.Ceiling(viewport.Top * scale), 0, height);
        int right = (int)Math.Clamp(Math.Floor(viewport.Right * scale), left, width);
        int bottom = (int)Math.Clamp(Math.Floor(viewport.Bottom * scale), top, height);
        var layout = ((int)Math.Round(origin.X * scale), (int)Math.Round(origin.Y * scale),
            width, height, left, top, right, bottom);
        bool moved = _layout != layout;
        if (moved || GetWindow(Handle, 3) != 0)
        {
            if (!SetWindowPos(Handle, 0, layout.Item1, layout.Item2, width, height, 0x0010 | 0x0200))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if (moved)
        {
            nint region = CreateRectRgn(left, top, right, bottom);
            if (region == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (SetWindowRgn(Handle, region, true) == 0)
            {
                DeleteObject(region);
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            _layout = layout;
        }
        nint rootWindow = Microsoft.UI.Win32Interop.GetWindowFromWindowId(root.ContentIslandEnvironment.AppWindowId);
        if (!GetWindowRect(rootWindow, out NativeRect bounds))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        moved |= bounds != _rootBounds;
        _rootBounds = bounds;
        return (new Rect(0, 0, width, height), root.IsHostVisible && right > left && bottom > top, moved);
    }

    internal void Show(bool visible)
    {
        if (_visible == visible) return;
        ShowWindow(Handle, visible ? 4 : 0);
        _visible = visible;
    }

    internal void Disable() => EnableWindow(Handle, false);

    public void Dispose()
    {
        if (Handle == 0) return;
        if (!DestroyWindow(Handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
        Handle = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enabled);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect bounds);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);
}
