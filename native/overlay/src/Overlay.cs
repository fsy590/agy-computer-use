// agy-cua-pointer: a click-through, non-activating overlay that shows a virtual cursor where an
// automation helper operates, plus a border around the operated window.
//
// Protocol: one JSON object per line on standard input, one JSON object per line on standard output.
//   {"id":1,"method":"pointer","x":1234,"y":567}
//   {"id":2,"method":"pointer","x":1234,"y":567,"gesture":"click","holdMs":80}
//   {"id":3,"method":"pointer","x":1234,"y":567,"gesture":"drag","toX":1500,"toY":900,"durationMs":600}
//   {"id":4,"method":"border","hwnd":123456}
//   {"id":5,"method":"settle"}
//   {"id":6,"method":"clear"}
//   {"id":7,"method":"shutdown"}
// Coordinates are physical screen pixels, the same space SendInput/SetCursorPos use.
// Every instruction is answered immediately unless it carries "awaitDispatch":true: then a pointer
// instruction answers once the cursor has finished travelling, so the caller posts the real input at
// the moment the pointer lands. Closing standard input ends the process.
//
// Drawing never fails an instruction: a window that is gone draws no border and still answers.
//
// Build: see build-pointer.ps1 next to this file (system csc.exe, no SDK needed).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using Point = System.Windows.Point;

namespace AgyCua.Overlay
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct SIZE { internal int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT { internal int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct MONITORINFO
        {
            internal int cbSize;
            internal RECT rcMonitor;
            internal RECT rcWork;
            internal uint dwFlags;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct DWM_THUMBNAIL_PROPERTIES
        {
            internal int dwFlags;
            internal RECT rcDestination;
            internal RECT rcSource;
            internal byte opacity;
            [MarshalAs(UnmanagedType.Bool)] internal bool fVisible;
            [MarshalAs(UnmanagedType.Bool)] internal bool fSourceClientAreaOnly;
        }

        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr h, int command);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr h, StringBuilder sb, int maxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool SystemParametersInfo(uint action, uint param, out RECT rect, uint winIni);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h, out uint processId);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out RECT r, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] internal static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] internal static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
        [DllImport("dwmapi.dll")] internal static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
        [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] internal static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();

        internal const uint MONITOR_DEFAULTTONEAREST = 2;
        internal const uint GA_ROOT = 2;

        /// <summary>True when a screen point on targetHwnd is covered by a different top-level window.</summary>
        internal static bool IsPointOccluded(IntPtr targetHwnd, double screenX, double screenY)
        {
            if (targetHwnd == IntPtr.Zero) return false;
            try
            {
                IntPtr targetRoot = GetAncestor(targetHwnd, GA_ROOT);
                if (targetRoot == IntPtr.Zero) targetRoot = targetHwnd;
                IntPtr fg = GetForegroundWindow();
                IntPtr fgRoot = fg != IntPtr.Zero ? GetAncestor(fg, GA_ROOT) : IntPtr.Zero;
                if (fgRoot == targetRoot) return false;

                var pt = new POINT { x = (int)Math.Round(screenX), y = (int)Math.Round(screenY) };
                IntPtr hit = WindowFromPoint(pt);
                if (hit == IntPtr.Zero) return false;
                IntPtr hitRoot = GetAncestor(hit, GA_ROOT);
                if (hitRoot == IntPtr.Zero) hitRoot = hit;
                return hitRoot != targetRoot;
            }
            catch (Exception) { return false; }
        }

        internal static bool TryPrimaryWorkArea(out RECT rect)
        {
            return SystemParametersInfo(0x0030 /*SPI_GETWORKAREA*/, 0, out rect, 0);
        }

        internal static bool TryMonitorWorkArea(IntPtr hwnd, out RECT rect)
        {
            rect = new RECT();
            if (hwnd != IntPtr.Zero)
            {
                try
                {
                    IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                    if (hMon != IntPtr.Zero)
                    {
                        var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                        if (GetMonitorInfo(hMon, ref mi) && mi.rcWork.Right > mi.rcWork.Left && mi.rcWork.Bottom > mi.rcWork.Top)
                        {
                            rect = mi.rcWork;
                            return true;
                        }
                    }
                }
                catch (Exception) { }
            }
            return TryPrimaryWorkArea(out rect);
        }

        internal static bool TryMonitorWorkAreaFromPoint(int x, int y, out RECT rect)
        {
            rect = new RECT();
            try
            {
                IntPtr hMon = MonitorFromPoint(new POINT { x = x, y = y }, MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(hMon, ref mi) && mi.rcWork.Right > mi.rcWork.Left && mi.rcWork.Bottom > mi.rcWork.Top)
                    {
                        rect = mi.rcWork;
                        return true;
                    }
                }
            }
            catch (Exception) { }
            return TryPrimaryWorkArea(out rect);
        }

        internal static bool IsRootForeground(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return false;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                IntPtr fgRoot = GetAncestor(fg, GA_ROOT);
                if (fgRoot == IntPtr.Zero) fgRoot = fg;
                IntPtr targetRoot = GetAncestor(hwnd, GA_ROOT);
                if (targetRoot == IntPtr.Zero) targetRoot = hwnd;
                return fgRoot == targetRoot;
            }
            catch (Exception) { return false; }
        }

        internal static string GetWindowTitle(IntPtr h)
        {
            try
            {
                int len = GetWindowTextLength(h);
                if (len <= 0) return "";
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                return sb.ToString().Trim();
            }
            catch (Exception) { return ""; }
        }

        /// <summary>Translate a point inside a window's visible bounds into physical screen pixels.</summary>
        internal static bool TryScreenPoint(IntPtr hwnd, double x, double y, bool relative, out double screenX, out double screenY)
        {
            screenX = 0; screenY = 0;
            RECT bounds;
            if (!TryBounds(hwnd, out bounds)) return false;
            double width = bounds.Right - bounds.Left;
            double height = bounds.Bottom - bounds.Top;
            if (width <= 0 || height <= 0) return false;
            double localX = relative ? x * width / 1000.0 : x;
            double localY = relative ? y * height / 1000.0 : y;
            screenX = bounds.Left + localX;
            screenY = bounds.Top + localY;
            return true;
        }

        internal const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
        internal const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
        internal const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
        internal const uint WDA_NONE = 0x0, WDA_EXCLUDEFROMCAPTURE = 0x11;
        internal const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOSENDCHANGING = 0x200;
        internal const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2;
        internal static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        internal static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        internal static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        internal const int SW_SHOWNOACTIVATE = 4;
        internal static readonly IntPtr DPI_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        internal static bool IsCloaked(IntPtr h)
        {
            int cloaked;
            return h != IntPtr.Zero && DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0;
        }

        /// <summary>True when DwmRegisterThumbnail can render the window (including minimized windows whose last surface DWM retains).</summary>
        internal static bool TryPreviewable(IntPtr h)
        {
            return h != IntPtr.Zero && IsWindow(h) && IsWindowVisible(h) && !IsCloaked(h);
        }

        /// <summary>Visible bounds in physical pixels, or false when the window is gone, hidden, minimised or cloaked.</summary>
        internal static bool TryBounds(IntPtr h, out RECT bounds)
        {
            bounds = new RECT();
            if (h == IntPtr.Zero || !IsWindow(h) || !IsWindowVisible(h) || IsIconic(h)) return false;
            if (IsCloaked(h)) return false;
            if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out bounds, Marshal.SizeOf(typeof(RECT))) != 0
                || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
            {
                if (!GetWindowRect(h, out bounds) || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return false;
            }
            return true;
        }

        internal static int VirtualLeft { get { return GetSystemMetrics(SM_XVIRTUALSCREEN); } }
        internal static int VirtualTop { get { return GetSystemMetrics(SM_YVIRTUALSCREEN); } }
        internal static int VirtualWidth { get { return GetSystemMetrics(SM_CXVIRTUALSCREEN); } }
        internal static int VirtualHeight { get { return GetSystemMetrics(SM_CYVIRTUALSCREEN); } }
    }

    /// <summary>One transparent, never-activating, click-through topmost window.</summary>
    internal sealed class OverlayWindow : IDisposable
    {
        internal readonly Canvas Root = new Canvas();
        private readonly HwndSource source;
        private readonly bool excludeFromCapture;
        private bool visible;
        private int shownX, shownY, shownWidth, shownHeight;
        private const int SW_HIDE = 0;

        internal OverlayWindow(string title, bool excludeFromCapture)
        {
            this.excludeFromCapture = excludeFromCapture;
            var parameters = new HwndSourceParameters(title)
            {
                // WS_POPUP keeps every frame, caption and client-area decoration out of the picture.
                WindowStyle = unchecked((int)0x80000000),
                // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT: never takes focus, never in Alt+Tab,
                // and every hit test falls through to whatever window is underneath.
                ExtendedWindowStyle = 0x08000000 | 0x80 | 0x20,
                // Adds WS_EX_LAYERED so per-pixel alpha can keep the untouched area fully transparent.
                UsesPerPixelOpacity = true,
                Width = 1,
                Height = 1,
            };
            source = new HwndSource(parameters);
            source.AddHook(Messages);
            source.RootVisual = Root;
            // The source is born shown at 1x1 in the top-left corner of the primary monitor; go dark at once.
            Native.ShowWindow(source.Handle, SW_HIDE);
            if (excludeFromCapture)
            {
                try { Native.SetWindowDisplayAffinity(source.Handle, Native.WDA_EXCLUDEFROMCAPTURE); }
                catch (Exception) { } // Only a nicety for the caller's own screenshots, never a requirement.
            }
        }

        internal IntPtr Handle { get { return source.Handle; } }

        private static IntPtr Messages(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WM_NCHITTEST -> HTTRANSPARENT: the click belongs to the window underneath.
            if (message == 0x84) { handled = true; return new IntPtr(-1); }
            // WM_MOUSEACTIVATE -> MA_NOACTIVATE: no focus change even for a press that reaches us.
            if (message == 0x21) { handled = true; return new IntPtr(3); }
            return IntPtr.Zero;
        }

        /// <summary>Device pixels per device-independent pixel on the monitor this overlay sits on.</summary>
        internal double Scale
        {
            get
            {
                try
                {
                    uint dpi = Native.GetDpiForWindow(source.Handle);
                    return dpi > 0 ? dpi / 96.0 : 1.0;
                }
                catch (Exception) { return 1.0; }
            }
        }

        /// <summary>Place the overlay in physical pixels; its content is laid out in device-independent pixels.</summary>
        internal void Place(int x, int y, int width, int height)
        {
            if (width < 1) width = 1;
            if (height < 1) height = 1;
            double scale = Scale;
            Root.Width = width / scale;
            Root.Height = height / scale;
            if (!visible)
            {
                Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, x, y, width, height,
                                    Native.SWP_SHOWWINDOW | Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
                visible = true;
                shownX = x; shownY = y; shownWidth = width; shownHeight = height;
                return;
            }
            if (x == shownX && y == shownY && width == shownWidth && height == shownHeight) return;
            Native.SetWindowPos(source.Handle, Native.HWND_TOPMOST, x, y, width, height,
                                Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            shownX = x; shownY = y; shownWidth = width; shownHeight = height;
        }

        internal void Hide()
        {
            visible = false;
            Native.SetWindowPos(source.Handle, Native.HWND_NOTOPMOST, 0, 0, 1, 1,
                                Native.SWP_NOACTIVATE | Native.SWP_NOSENDCHANGING);
            Native.ShowWindow(source.Handle, SW_HIDE);
        }

        public void Dispose()
        {
            try { source.Dispose(); }
            catch (Exception) { }
        }
    }
}