using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using SmartClientToRTSP.Client;
using SmartClientToRTSP.Core;
using SmartClientToRTSP.Media;
using SmartClientToRTSP.Rtsp;

namespace SmartClientToRTSP.Background
{
    /// <summary>What the settings page shows.</summary>
    public sealed class EngineStatus
    {
        public string Server = "Off";
        public int Viewers;
        public string Encoder = "";
        public string Capture = "";
        public string Source = "";
        public bool SourceVisible;
        public double Fps;
        public string Error = "";
        public List<string> Urls = new List<string>();
    }

    /// <summary>
    /// Runs the RTSP server and, while someone asks for the stream, the loop that captures the
    /// selection, encodes it and hands it to the server. When the selection isn't visible a
    /// "source not visible" picture is sent instead, so the stream never stops.
    /// </summary>
    internal sealed class StreamEngine : IDisposable
    {
        public static readonly StreamEngine Instance = new StreamEngine();

        private readonly object _lock = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly SourceTracker _tracker = new SourceTracker();
        private StreamSettings _settings = new StreamSettings();
        private RtspServer _server;
        private Thread _thread;
        private volatile bool _running;
        private volatile bool _demand;
        private volatile bool _keyframe;
        private volatile bool _rebuildEncoder;
        private EngineStatus _status = new EngineStatus();

        public SourceTracker Tracker => _tracker;

        public StreamSettings Settings
        {
            get { lock (_lock) return _settings.Clone(); }
        }

        public EngineStatus Status
        {
            get { lock (_lock) return _status; }
        }

        private static void Log(string m) => SmartClientToRTSPDefinition.Log.Info(m);

        public void Start(StreamSettings settings)
        {
            lock (_lock) _settings = settings.Clone();
            _tracker.SetSource(settings.Source);
            HotkeyHandler.Key = settings.HotkeyKey;
            HotkeyHandler.Modifiers = settings.HotkeyModifiers;
            RestartServer();
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "SmartClientToRTSP engine" };
            _thread.Start();
        }

        /// <summary>Applies changed settings: restarts the server only when its own settings changed.</summary>
        public void Apply(StreamSettings settings)
        {
            StreamSettings old;
            lock (_lock)
            {
                old = _settings;
                _settings = settings.Clone();
            }
            HotkeyHandler.Key = settings.HotkeyKey;
            HotkeyHandler.Modifiers = settings.HotkeyModifiers;
            if (old.Resolution != settings.Resolution || old.Quality != settings.Quality || old.Fps != settings.Fps)
                _rebuildEncoder = true;
            if (old.Enabled != settings.Enabled || old.Port != settings.Port || old.Username != settings.Username ||
                old.Password != settings.Password || old.AllowBasic != settings.AllowBasic ||
                old.UdpPortMin != settings.UdpPortMin || old.UdpPortMax != settings.UdpPortMax)
                RestartServer();
            _wake.Set();
        }

        /// <summary>The user picked a new source in the overlay.</summary>
        public void SetSource(SourceSpec spec, System.Windows.Window window, System.Windows.FrameworkElement element)
        {
            StreamSettings s;
            lock (_lock)
            {
                _settings.Source = spec;
                s = _settings.Clone();
            }
            _tracker.SetSource(spec, window, element);
            try { s.Save(); } catch (Exception ex) { SmartClientToRTSPDefinition.Log.Error("Saving the selection failed", ex); }
            Log("Streaming: " + (spec.Kind == SourceKind.None ? "nothing" : spec.Description));
            _keyframe = true;
            _wake.Set();
        }

        private void RestartServer()
        {
            StreamSettings s;
            lock (_lock) s = _settings.Clone();
            _server?.Dispose();
            _server = null;
            _demand = false;
            SetStatus(st => { st.Server = "Off"; st.Viewers = 0; st.Urls = new List<string>(); st.Error = ""; });

            if (!s.Enabled) return;
            var problem = s.Problem();
            if (problem != null)
            {
                SetStatus(st => st.Error = problem);
                return;
            }
            try
            {
                var server = new RtspServer(new RtspServerOptions
                {
                    Port = s.Port,
                    Username = s.Username,
                    Password = s.Password,
                    AllowBasic = s.AllowBasic,
                    AllowDigest = true,
                    UdpPortMin = s.UdpPortMin,
                    UdpPortMax = s.UdpPortMax,
                }, Log);
                server.DemandChanged += d => { _demand = d; _wake.Set(); };
                server.KeyframeRequested += () => _keyframe = true;
                server.ViewerCountChanged += n => SetStatus(st => st.Viewers = n);
                server.Start();
                _server = server;
                SetStatus(st =>
                {
                    st.Server = $"Listening on port {server.Port}";
                    st.Urls = Urls(server.Port, "stream");
                });
            }
            catch (Exception ex)
            {
                SmartClientToRTSPDefinition.Log.Error("The RTSP server could not start", ex);
                SetStatus(st => { st.Server = "Not running"; st.Error = $"The RTSP server could not start on port {s.Port}: {ex.Message}"; });
            }
        }

        private void Loop()
        {
            // Physical pixels for capture and monitor lookups (Windows 10 1607 and later; older ones keep the default).
            try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            H264Encoder encoder = null;
            var capture = new RegionCapture(Log);
            var placeholders = new Dictionary<string, Placeholder>();
            var fpsWatch = Stopwatch.StartNew();
            int frames = 0;
            DateTime nextEncoderTry = DateTime.MinValue;

            try
            {
                while (_running)
                {
                    var server = _server;
                    if (server == null || !_demand)
                    {
                        if (encoder != null)
                        {
                            encoder.Dispose();
                            encoder = null;
                            capture.Dispose();
                            capture = new RegionCapture(Log);
                            SetStatus(st => { st.Encoder = ""; st.Capture = ""; st.Fps = 0; });
                        }
                        _wake.WaitOne(1000);
                        continue;
                    }

                    StreamSettings s;
                    lock (_lock) s = _settings;
                    var started = Stopwatch.StartNew();
                    try
                    {
                        if (encoder == null || _rebuildEncoder)
                        {
                            if (DateTime.UtcNow < nextEncoderTry) { _wake.WaitOne(500); continue; }
                            _rebuildEncoder = false;
                            encoder?.Dispose();
                            encoder = null;
                            var (w, h) = StreamProfile.Size(s.Resolution);
                            var e = new H264Encoder(w, h, s.Fps, StreamProfile.BitrateKbps(s.Resolution, s.Quality), Log);
                            try { e.Open(); }
                            catch { e.Dispose(); throw; }
                            encoder = e;
                            _keyframe = true;
                            SetStatus(st => st.Encoder = e.EncoderName + (e.IsHardware ? " (hardware)" : " (CPU)"));
                        }

                        var region = _tracker.CurrentRegion();
                        bool sent = false;
                        if (region.HasValue && capture.Capture(region.Value, out var frame))
                        {
                            Push(server, encoder.Encode(frame.Pixels, frame.Width, frame.Height, frame.Stride, s.Fit,
                                server.CurrentTimestamp90k, TakeKeyframe()));
                            capture.Release();
                            sent = true;
                        }
                        else
                        {
                            var text = s.Source.Kind == SourceKind.None
                                ? "No source selected. Press " + StreamSettings.FormatHotkey(s.HotkeyModifiers, s.HotkeyKey) + " in the Smart Client."
                                : "Source not visible";
                            if (!placeholders.TryGetValue(text, out var ph) || ph.Width != encoder.Width || ph.Height != encoder.Height)
                            {
                                ph?.Dispose();
                                placeholders[text] = ph = new Placeholder(encoder.Width, encoder.Height, text);
                            }
                            Push(server, encoder.Encode(ph.Pixels, ph.Width, ph.Height, ph.Stride, FitMode.Stretch,
                                server.CurrentTimestamp90k, TakeKeyframe()));
                        }

                        frames++;
                        var source = s.Source.Kind == SourceKind.None ? "" : s.Source.Description;
                        var method = sent ? capture.Method : "";
                        if (fpsWatch.ElapsedMilliseconds >= 2000)
                        {
                            var fps = frames * 1000.0 / fpsWatch.ElapsedMilliseconds;
                            frames = 0;
                            fpsWatch.Restart();
                            SetStatus(st => st.Fps = fps);
                        }
                        SetStatus(st => { st.Source = source; st.SourceVisible = sent; st.Capture = method; });
                    }
                    catch (Exception ex)
                    {
                        SmartClientToRTSPDefinition.Log.Error("Streaming failed", ex);
                        SetStatus(st => st.Error = ex.Message);
                        encoder?.Dispose();
                        encoder = null;
                        nextEncoderTry = DateTime.UtcNow.AddSeconds(10);
                    }

                    var interval = 1000 / StreamProfile.ClampFps(s.Fps);
                    var wait = interval - (int)started.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep(wait);
                }
            }
            finally
            {
                encoder?.Dispose();
                capture.Dispose();
                foreach (var p in placeholders.Values) p.Dispose();
            }
        }

        private bool TakeKeyframe()
        {
            if (!_keyframe) return false;
            _keyframe = false;
            return true;
        }

        private static void Push(RtspServer server, List<EncodedPicture> pictures)
        {
            foreach (var p in pictures) server.PushAccessUnit(p.AnnexB, p.Timestamp90k);
        }

        private void SetStatus(Action<EngineStatus> change)
        {
            lock (_lock)
            {
                var copy = new EngineStatus
                {
                    Server = _status.Server, Viewers = _status.Viewers, Encoder = _status.Encoder, Capture = _status.Capture,
                    Source = _status.Source, SourceVisible = _status.SourceVisible, Fps = _status.Fps, Error = _status.Error,
                    Urls = _status.Urls,
                };
                change(copy);
                _status = copy;
            }
        }

        /// <summary>The addresses viewers can use: this PC's IPv4 addresses that are up.</summary>
        private static List<string> Urls(int port, string path)
        {
            var urls = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        // Link-local addresses (169.254.x.x, no DHCP answer) can't be reached by viewers.
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                            urls.Add($"rtsp://{a.Address}:{port}/{path}");
                }
            }
            catch { }
            if (urls.Count == 0) urls.Add($"rtsp://{Dns.GetHostName()}:{port}/{path}");
            return urls.Distinct().ToList();
        }

        public void Dispose()
        {
            _running = false;
            _wake.Set();
            _thread?.Join(3000);
            _server?.Dispose();
            _server = null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        /// <summary>A dark picture with a short message, in BGRA.</summary>
        private sealed class Placeholder : IDisposable
        {
            private readonly Bitmap _bitmap;
            private readonly BitmapData _data;
            public int Width => _bitmap.Width;
            public int Height => _bitmap.Height;
            public IntPtr Pixels => _data.Scan0;
            public int Stride => _data.Stride;

            public Placeholder(int width, int height, string text)
            {
                _bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(_bitmap))
                using (var font = new Font("Segoe UI", height / 30f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var small = new Font("Segoe UI", height / 60f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(Color.FromArgb(230, 230, 230)))
                using (var dim = new SolidBrush(Color.FromArgb(140, 140, 140)))
                {
                    g.Clear(Color.FromArgb(24, 24, 24));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(text, font, fg, new RectangleF(0, 0, width, height), center);
                    g.DrawString("RTSP Streamer", small, dim, new RectangleF(0, height * 0.58f, width, height * 0.1f), center);
                }
                _data = _bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            }

            public void Dispose()
            {
                _bitmap.UnlockBits(_data);
                _bitmap.Dispose();
            }
        }
    }
}
