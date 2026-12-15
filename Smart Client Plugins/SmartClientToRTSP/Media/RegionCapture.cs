using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SmartClientToRTSP.Core;
using Device = SharpDX.Direct3D11.Device;
using MapFlags = SharpDX.Direct3D11.MapFlags;
using Resource = SharpDX.DXGI.Resource;

namespace SmartClientToRTSP.Media
{
    /// <summary>A captured picture in BGRA; valid until the next capture.</summary>
    public struct CapturedFrame
    {
        public IntPtr Pixels;
        public int Width;
        public int Height;
        public int Stride;
    }

    /// <summary>
    /// Captures one rectangle of the desktop (physical pixels). Uses DXGI Desktop Duplication and copies
    /// only the rectangle from the GPU; falls back to GDI where DXGI is not available (e.g. RDP).
    /// A rectangle that spans monitors is cut to the monitor that holds most of it.
    /// </summary>
    public sealed class RegionCapture : IDisposable
    {
        private const int AccessLost = unchecked((int)0x887A0026);
        private const int WaitTimeout = unchecked((int)0x887A0027);

        private readonly Action<string> _log;

        private Device _device;
        private OutputDuplication _duplication;
        private IntRect _monitor;
        private Texture2D _staging;
        private IntRect _stagingRect;
        private bool _mapped;
        private bool _hasFrame;
        private DateTime _dxgiRetryAt = DateTime.MinValue; // after a DXGI failure, GDI only until then
        private string _lastError;                          // logs a failure once, not every frame

        private Bitmap _gdiBitmap;
        private BitmapData _gdiData;

        public string Method { get; private set; } = "";

        public RegionCapture(Action<string> log)
        {
            _log = log ?? (_ => { });
        }

        /// <summary>Captures <paramref name="region"/> (screen coordinates, physical pixels). Returns false when nothing could be captured.</summary>
        public bool Capture(IntRect region, out CapturedFrame frame)
        {
            frame = default;
            Release();
            if (region.IsEmpty) return false;

            var monitor = MonitorFor(region);
            if (monitor.IsEmpty) return false;
            var rect = region.Intersect(monitor);
            if (rect.Width < 2 || rect.Height < 2) return false;

            if (DateTime.UtcNow >= _dxgiRetryAt)
            {
                try
                {
                    if (TryDxgi(monitor, rect, out frame))
                    {
                        Method = "DXGI";
                        _lastError = null;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    LogOnce($"DXGI capture failed, using GDI for 30 s: {ex.Message}");
                    CloseDxgi();
                    _dxgiRetryAt = DateTime.UtcNow.AddSeconds(30);
                }
            }

            Method = "GDI";
            return CaptureGdi(rect, out frame);
        }

        private void LogOnce(string message)
        {
            if (message == _lastError) return;
            _lastError = message;
            _log(message);
        }

        // ---- DXGI --------------------------------------------------------------------------------

        private bool TryDxgi(IntRect monitor, IntRect rect, out CapturedFrame frame)
        {
            frame = default;
            if (_duplication == null || !_monitor.Equals(monitor))
            {
                CloseDxgi();
                if (!OpenDxgi(monitor))
                {
                    _dxgiRetryAt = DateTime.UtcNow.AddSeconds(30); // e.g. RDP: don't build a device every frame
                    return false;
                }
            }

            if (_staging == null || _stagingRect.Width != rect.Width || _stagingRect.Height != rect.Height)
            {
                _staging?.Dispose();
                _staging = new Texture2D(_device, new Texture2DDescription
                {
                    Width = rect.Width,
                    Height = rect.Height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = Format.B8G8R8A8_UNorm,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Staging,
                    CpuAccessFlags = CpuAccessFlags.Read,
                    BindFlags = BindFlags.None,
                    OptionFlags = ResourceOptionFlags.None,
                });
                _hasFrame = false;
            }
            bool moved = !_stagingRect.Equals(rect);
            _stagingRect = rect;

            // Wait for the very first picture; afterwards "no new picture" means the screen didn't change.
            // When the region moved over an unchanged screen, the old copy is useless: this one picture
            // then comes from GDI (TryDxgi returns false).
            var timeout = !_hasFrame ? 500 : moved ? 50 : 0;
            Resource resource = null;
            bool acquired = false, copied = false;
            try
            {
                var hr = _duplication.TryAcquireNextFrame(timeout, out var info, out resource);
                if (hr.Code == AccessLost) throw new SharpDXException(hr);
                if (hr.Success && resource != null) acquired = true;
                // LastPresentTime 0: only the mouse moved and the desktop picture was not updated; such a
                // frame can be empty (black), so only frames with a new desktop picture are copied.
                if (acquired && info.LastPresentTime != 0)
                {
                    copied = true;
                    using (var tex = resource.QueryInterface<Texture2D>())
                    {
                        var box = new ResourceRegion(rect.X - monitor.X, rect.Y - monitor.Y, 0,
                            rect.Right - monitor.X, rect.Bottom - monitor.Y, 1);
                        _device.ImmediateContext.CopySubresourceRegion(tex, 0, box, _staging, 0);
                    }
                    _hasFrame = true;
                }
                else if (hr.Code != WaitTimeout && hr.Failure)
                {
                    throw new SharpDXException(hr);
                }
            }
            catch (SharpDXException ex) when (ex.HResult == AccessLost)
            {
                // Desktop switch, resolution change, UAC prompt: open again next time.
                _log("DXGI access lost; reopening.");
                CloseDxgi();
                return false;
            }
            finally
            {
                resource?.Dispose();
                if (acquired) try { _duplication.ReleaseFrame(); } catch { }
            }

            // No picture yet, or the screen hasn't changed but the old copy is of another position:
            // this picture comes from GDI.
            if (!_hasFrame || (moved && !copied)) return false;

            var map = _device.ImmediateContext.MapSubresource(_staging, 0, MapMode.Read, MapFlags.None);
            _mapped = true;
            frame = new CapturedFrame { Pixels = map.DataPointer, Width = rect.Width, Height = rect.Height, Stride = map.RowPitch };
            return true;
        }

        private bool OpenDxgi(IntRect monitor)
        {
            using (var factory = new Factory1())
            {
                for (int a = 0; ; a++)
                {
                    Adapter1 adapter;
                    try { adapter = factory.GetAdapter1(a); } catch (SharpDXException) { return false; }
                    using (adapter)
                    {
                        for (int o = 0; ; o++)
                        {
                            Output output;
                            try { output = adapter.GetOutput(o); } catch (SharpDXException) { break; }
                            using (output)
                            {
                                var b = output.Description.DesktopBounds;
                                if (b.Left != monitor.X || b.Top != monitor.Y ||
                                    b.Right - b.Left != monitor.Width || b.Bottom - b.Top != monitor.Height)
                                    continue;
                                using (var output1 = output.QueryInterface<Output1>())
                                {
                                    _device = new Device(adapter);
                                    _duplication = output1.DuplicateOutput(_device);
                                    _monitor = monitor;
                                    _hasFrame = false;
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
        }

        private void CloseDxgi()
        {
            ReleaseMap();
            _staging?.Dispose();
            _staging = null;
            _stagingRect = default;
            try { _duplication?.Dispose(); } catch { }
            _duplication = null;
            try { _device?.Dispose(); } catch { }
            _device = null;
            _hasFrame = false;
        }

        // ---- GDI ---------------------------------------------------------------------------------

        private bool CaptureGdi(IntRect rect, out CapturedFrame frame)
        {
            frame = default;
            if (_gdiBitmap == null || _gdiBitmap.Width != rect.Width || _gdiBitmap.Height != rect.Height)
            {
                _gdiBitmap?.Dispose();
                _gdiBitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
            }
            try
            {
                using (var g = Graphics.FromImage(_gdiBitmap))
                    g.CopyFromScreen(rect.X, rect.Y, 0, 0, new Size(rect.Width, rect.Height));
            }
            catch (Exception ex)
            {
                // Locked workstation or secure desktop.
                LogOnce($"GDI capture failed: {ex.Message}");
                return false;
            }
            _gdiData = _gdiBitmap.LockBits(new Rectangle(0, 0, rect.Width, rect.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            frame = new CapturedFrame { Pixels = _gdiData.Scan0, Width = rect.Width, Height = rect.Height, Stride = _gdiData.Stride };
            return true;
        }

        // ---- Monitors ----------------------------------------------------------------------------

        /// <summary>The bounds of the monitor that holds most of the region (physical pixels).</summary>
        public static IntRect MonitorFor(IntRect region)
        {
            var r = new RECT { Left = region.X, Top = region.Y, Right = region.Right, Bottom = region.Bottom };
            var h = MonitorFromRect(ref r, 0 /* MONITOR_DEFAULTTONULL */);
            if (h == IntPtr.Zero) return default;
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(h, ref info)) return default;
            var m = info.rcMonitor;
            return new IntRect(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        // ---- Cleanup -----------------------------------------------------------------------------

        private void ReleaseMap()
        {
            if (_mapped)
            {
                try { _device.ImmediateContext.UnmapSubresource(_staging, 0); } catch { }
                _mapped = false;
            }
        }

        /// <summary>Releases the last frame's pixels; called automatically by the next capture.</summary>
        public void Release()
        {
            ReleaseMap();
            if (_gdiData != null)
            {
                _gdiBitmap.UnlockBits(_gdiData);
                _gdiData = null;
            }
        }

        public void Dispose()
        {
            Release();
            CloseDxgi();
            _gdiBitmap?.Dispose();
            _gdiBitmap = null;
        }
    }
}
