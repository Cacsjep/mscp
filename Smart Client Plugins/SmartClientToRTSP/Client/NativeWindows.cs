using System;
using System.Runtime.InteropServices;
using SmartClientToRTSP.Core;

namespace SmartClientToRTSP.Client
{
    /// <summary>
    /// Win32 helpers that return physical screen pixels (what DXGI captures), whatever DPI mode the
    /// Smart Client runs in: the calls are made with the thread switched to per-monitor DPI awareness.
    /// </summary>
    internal static class NativeWindows
    {
        /// <summary>The window's inner (client) area on screen, in physical pixels; empty when it can't be read.</summary>
        public static IntRect PhysicalClientRect(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return default;
            using (new PerMonitorDpiScope())
            {
                if (!GetClientRect(hwnd, out var rc)) return default;
                var origin = new POINT { X = 0, Y = 0 };
                if (!ClientToScreen(hwnd, ref origin)) return default;
                return new IntRect(origin.X, origin.Y, rc.Right - rc.Left, rc.Bottom - rc.Top);
            }
        }

        public static bool IsMinimized(IntPtr hwnd) => hwnd != IntPtr.Zero && IsIconic(hwnd);

        /// <summary>Switches the calling thread to per-monitor DPI awareness until disposed (Windows 10 1607 and later).</summary>
        private sealed class PerMonitorDpiScope : IDisposable
        {
            private static readonly IntPtr PerMonitorAwareV2 = new IntPtr(-4);
            private static bool _unsupported;
            private readonly IntPtr _previous;

            public PerMonitorDpiScope()
            {
                if (_unsupported) return;
                try { _previous = SetThreadDpiAwarenessContext(PerMonitorAwareV2); }
                catch (EntryPointNotFoundException) { _unsupported = true; }
            }

            public void Dispose()
            {
                if (_previous != IntPtr.Zero) SetThreadDpiAwarenessContext(_previous);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
    }
}
