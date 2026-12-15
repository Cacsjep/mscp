using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace SmartClientToRTSP.Rtsp
{
    public sealed class RtspServerOptions
    {
        public int Port { get; set; } = 8554;
        /// <summary>The stream path, e.g. "stream" for rtsp://host:8554/stream.</summary>
        public string Path { get; set; } = "stream";
        public string Username { get; set; }
        public string Password { get; set; }
        public bool AllowBasic { get; set; } = true;
        public bool AllowDigest { get; set; } = true;
        public int MaxViewers { get; set; } = 10;
        public TimeSpan SessionTimeout { get; set; } = TimeSpan.FromSeconds(60);
        public int UdpPortMin { get; set; } = 50000;
        public int UdpPortMax { get; set; } = 50999;
        /// <summary>Pictures queued per viewer before it is skipped to the next keyframe.</summary>
        public int MaxQueuedPictures { get; set; } = 60;
        public IPAddress BindAddress { get; set; } = IPAddress.IPv6Any;
    }

    /// <summary>
    /// A small RTSP server for one live H.264 stream (RFC 2326, RTP per RFC 3550/6184).
    /// Viewers connect with Basic or Digest authentication and get RTP over UDP or interleaved in the
    /// RTSP TCP connection. The encoder pushes access units with <see cref="PushAccessUnit"/>; each
    /// picture is encoded once and sent to every viewer.
    /// </summary>
    public sealed class RtspServer : IDisposable
    {
        public const string ServerName = "SmartClientToRTSP";
        public static readonly TimeSpan BlockDuration = TimeSpan.FromSeconds(60);
        private const int MaxFailures = 5;

        private readonly Action<string> _log;
        private readonly List<RtspConnection> _connections = new List<RtspConnection>();
        private readonly Dictionary<string, RtspSession> _sessions = new Dictionary<string, RtspSession>();
        private readonly Dictionary<IPAddress, List<DateTime>> _failures = new Dictionary<IPAddress, List<DateTime>>();
        private readonly Dictionary<IPAddress, DateTime> _blocked = new Dictionary<IPAddress, DateTime>();
        private readonly object _lock = new object();
        private readonly ManualResetEventSlim _haveParameterSets = new ManualResetEventSlim(false);
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private TcpListener _listener;
        private Thread _acceptThread;
        private Timer _watchdog;
        private volatile bool _running;
        private byte[] _sps;
        private byte[] _pps;
        private bool _demand;
        private int _reservedSessions;

        internal RtspServerOptions Options { get; }
        internal RtspAuthenticator Authenticator { get; }
        internal Random Random { get; } = new Random();
        internal ulong SessionVersion { get; } = (ulong)DateTime.UtcNow.Ticks;

        /// <summary>True while at least one client is asking for the stream; the encoder should run only then.</summary>
        public event Action<bool> DemandChanged;
        /// <summary>A viewer needs a keyframe now (it just started, or skipped ahead).</summary>
        public event Action KeyframeRequested;
        /// <summary>The number of watching viewers changed.</summary>
        public event Action<int> ViewerCountChanged;

        public int Port { get; private set; }

        public RtspServer(RtspServerOptions options, Action<string> log)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            _log = log ?? (_ => { });
            if (string.IsNullOrEmpty(options.Username) || string.IsNullOrEmpty(options.Password))
                throw new ArgumentException("The RTSP server needs a username and a password.");
            if (string.IsNullOrWhiteSpace(options.Path) || options.Path.Contains("/"))
                throw new ArgumentException("The stream path must be one word, e.g. \"stream\".");
            if (options.UdpPortMin < 1024 || options.UdpPortMax > 65535 || options.UdpPortMax - options.UdpPortMin < 1)
                throw new ArgumentException("The UDP port range is not valid.");
            Authenticator = new RtspAuthenticator(options.Username, options.Password, ServerName,
                options.AllowBasic, options.AllowDigest);
        }

        public void Start()
        {
            if (_running) return;
            _listener = new TcpListener(Options.BindAddress, Options.Port);
            if (Options.BindAddress.AddressFamily == AddressFamily.InterNetworkV6)
                _listener.Server.DualMode = true;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "RTSP accept" };
            _acceptThread.Start();
            _watchdog = new Timer(_ => ExpireSessions(), null, 5000, 5000);
            _log($"RTSP server listening on port {Port}, path /{Options.Path}.");
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener.Stop(); } catch { }
            _watchdog?.Dispose();
            List<RtspConnection> connections;
            lock (_lock) connections = _connections.ToList();
            foreach (var c in connections) c.Close();
            _acceptThread?.Join(2000);
            _log("RTSP server stopped.");
        }

        public void Dispose() => Stop();

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (SocketException) { if (!_running) return; continue; }
                catch (ObjectDisposedException) { return; }

                RtspConnection connection;
                try { connection = new RtspConnection(this, client); }
                catch { client.Close(); continue; }

                lock (_lock)
                {
                    // A bound on open connections, so idle sockets can't exhaust the process.
                    if (_connections.Count >= Options.MaxViewers * 4)
                    {
                        client.Close();
                        continue;
                    }
                    _connections.Add(connection);
                }
                new Thread(connection.Run) { IsBackground = true, Name = "RTSP connection" }.Start();
            }
        }

        // ---- Media -------------------------------------------------------------------------------

        /// <summary>Time since the server was created, in 90 kHz units; a good default capture clock.</summary>
        public long CurrentTimestamp90k => _clock.Elapsed.Ticks * 9 / 1000; // 100 ns ticks to 90 kHz, no overflow

        public (byte[] sps, byte[] pps) ParameterSets
        {
            get { lock (_lock) return (_sps, _pps); }
        }

        /// <summary>Sets the SPS and PPS, e.g. from the encoder's extradata.</summary>
        public void SetParameterSets(byte[] sps, byte[] pps)
        {
            lock (_lock)
            {
                _sps = sps;
                _pps = pps;
            }
            if (sps != null && pps != null) _haveParameterSets.Set();
        }

        internal void WaitForParameterSets(TimeSpan timeout) => _haveParameterSets.Wait(timeout);

        /// <summary>
        /// Sends one encoded picture (Annex B) to every watching viewer. SPS and PPS are remembered,
        /// and put in front of every keyframe that comes without them, so a viewer can always start at a keyframe.
        /// </summary>
        public void PushAccessUnit(byte[] annexB, long timestamp90k)
        {
            var nals = H264.SplitAnnexB(annexB).Where(n => n.Length > 0 && H264.NalType(n) != H264.NalAud).ToList();
            if (nals.Count == 0) return;

            byte[] sps = null, pps = null;
            foreach (var n in nals)
            {
                var t = H264.NalType(n);
                if (t == H264.NalSps) sps = n;
                else if (t == H264.NalPps) pps = n;
            }
            if (sps != null || pps != null)
            {
                lock (_lock)
                {
                    if (sps != null) _sps = sps;
                    if (pps != null) _pps = pps;
                    if (_sps != null && _pps != null) _haveParameterSets.Set();
                }
            }

            var au = new AccessUnit(nals, timestamp90k);
            if (au.IsKeyframe && (sps == null || pps == null))
            {
                var (s, p) = ParameterSets;
                if (s != null && p != null)
                {
                    var withSets = new List<byte[]> { s, p };
                    withSets.AddRange(nals.Where(n => H264.NalType(n) != H264.NalSps && H264.NalType(n) != H264.NalPps));
                    au = new AccessUnit(withSets, timestamp90k);
                }
            }

            List<RtspSession> sessions;
            lock (_lock) sessions = _sessions.Values.Where(s => s.Playing).ToList();
            foreach (var s in sessions) s.Enqueue(au);
        }

        // ---- Sessions and connections -----------------------------------------------------------

        internal bool TryReserveSession()
        {
            lock (_lock)
            {
                if (_sessions.Count + _reservedSessions >= Options.MaxViewers) return false;
                _reservedSessions++;
                return true;
            }
        }

        internal RtspSession CreateSession(RtspConnection connection, RtspTransport transport)
        {
            var bytes = new byte[14];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var id = BitConverter.ToString(bytes, 0, 8).Replace("-", "");
            var ssrc = BitConverter.ToUInt32(bytes, 8);
            var seq = BitConverter.ToUInt16(bytes, 12);
            var tsBase = (uint)Random.Next();
            var session = new RtspSession(id, connection, transport, new RtpH264Packetizer(ssrc, seq, tsBase),
                Options.MaxQueuedPictures, Log, RequestKeyframe);
            lock (_lock)
            {
                _reservedSessions--;
                _sessions[id] = session;
            }
            return session;
        }

        internal void RemoveSession(RtspSession session)
        {
            lock (_lock) _sessions.Remove(session.Id);
        }

        internal void ConnectionClosed(RtspConnection connection)
        {
            lock (_lock) _connections.Remove(connection);
            UpdateDemand();
        }

        public int ViewerCount
        {
            get { lock (_lock) return _sessions.Values.Count(s => s.Playing); }
        }

        internal void ViewersChanged()
        {
            var count = ViewerCount;
            Raise(() => ViewerCountChanged?.Invoke(count));
        }

        internal void UpdateDemand()
        {
            bool demand;
            lock (_lock)
            {
                demand = _connections.Any(c => c.Interested);
                if (demand == _demand) return;
                _demand = demand;
            }
            // Reads the state when it runs: queued callbacks may run out of order, the last one must be right.
            Raise(() =>
            {
                bool now;
                lock (_lock) now = _demand;
                DemandChanged?.Invoke(now);
            });
        }

        internal void RequestKeyframe() => Raise(() => KeyframeRequested?.Invoke());

        private void Raise(Action a)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { a(); }
                catch (Exception ex) { Log("Event handler failed: " + ex.Message); }
            });
        }

        private void ExpireSessions()
        {
            var limit = DateTime.UtcNow - Options.SessionTimeout;
            List<RtspSession> expired;
            lock (_lock)
                expired = _sessions.Values.Where(s => new DateTime(Interlocked.Read(ref s.LastActivityTicks), DateTimeKind.Utc) < limit).ToList();
            foreach (var s in expired)
            {
                Log($"Session of {s.Connection.RemoteAddress} timed out.");
                s.Connection.EndSession(s);
                s.Connection.Close(); // also ends the connection's interest, so the encoder can stop
            }

            lock (_lock)
            {
                var now = DateTime.UtcNow;
                foreach (var ip in _blocked.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList()) _blocked.Remove(ip);
                foreach (var ip in _failures.Keys.ToList())
                {
                    _failures[ip].RemoveAll(t => now - t > BlockDuration);
                    if (_failures[ip].Count == 0) _failures.Remove(ip);
                }
            }
        }

        // ---- Failed logins ----------------------------------------------------------------------

        internal bool IsBlocked(IPAddress ip)
        {
            lock (_lock) return _blocked.TryGetValue(ip, out var until) && until > DateTime.UtcNow;
        }

        /// <summary>Counts a failed login; true when the address is now blocked.</summary>
        internal bool RecordFailure(IPAddress ip)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                if (!_failures.TryGetValue(ip, out var list)) _failures[ip] = list = new List<DateTime>();
                list.RemoveAll(t => now - t > BlockDuration);
                list.Add(now);
                if (list.Count < MaxFailures) return false;
                _blocked[ip] = now + BlockDuration;
                list.Clear();
                return true;
            }
        }

        internal void Log(string message) => _log(message);
    }
}
