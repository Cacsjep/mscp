using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>
    /// One viewer's RTP session: its transport, its own sequence numbers and SSRC, and a sender
    /// thread with a short queue. A viewer that can't keep up loses the queued pictures and starts
    /// again at the next keyframe, so a slow viewer never slows down the others.
    /// </summary>
    internal sealed class RtspSession : IDisposable
    {
        private static readonly TimeSpan SenderReportInterval = TimeSpan.FromSeconds(5);

        private readonly RtspConnection _connection;
        private readonly RtspTransport _transport;
        private readonly int _maxQueued;
        private readonly Action<string> _log;
        private readonly Action _requestKeyframe;

        private readonly Queue<AccessUnit> _queue = new Queue<AccessUnit>();
        private readonly object _queueLock = new object();
        private readonly AutoResetEvent _queueSignal = new AutoResetEvent(false);
        private Thread _sender;
        private volatile bool _closed;
        private bool _waitingForKeyframe = true;
        private DateTime _lastSenderReport = DateTime.MinValue;

        private UdpClient _rtp;
        private UdpClient _rtcp;
        private IPEndPoint _clientRtp;
        private IPEndPoint _clientRtcp;

        public string Id { get; }
        public RtpH264Packetizer Packetizer { get; }
        public bool Playing { get; private set; }
        public int ServerRtpPort { get; private set; }
        public int ServerRtcpPort { get; private set; }
        public long LastActivityTicks;

        public RtspSession(string id, RtspConnection connection, RtspTransport transport, RtpH264Packetizer packetizer,
            int maxQueued, Action<string> log, Action requestKeyframe)
        {
            Id = id;
            _connection = connection;
            _transport = transport;
            Packetizer = packetizer;
            _maxQueued = maxQueued;
            _log = log;
            _requestKeyframe = requestKeyframe;
            Touch();
        }

        public RtspTransport Transport => _transport;
        public RtspConnection Connection => _connection;

        public void Touch() => Interlocked.Exchange(ref LastActivityTicks, DateTime.UtcNow.Ticks);

        /// <summary>Binds an even/odd UDP port pair in the range for RTP and RTCP.</summary>
        public void OpenUdp(IPAddress client, int portMin, int portMax, Random random)
        {
            var family = client.AddressFamily;
            int pairs = Math.Max(1, (portMax - portMin + 1) / 2);
            int start = random.Next(pairs);
            for (int i = 0; i < pairs; i++)
            {
                int port = portMin + ((start + i) % pairs) * 2;
                if (port % 2 == 1) port++;
                if (port + 1 > portMax) continue;
                UdpClient rtp = null, rtcp = null;
                try
                {
                    rtp = new UdpClient(family);
                    rtp.Client.Bind(new IPEndPoint(Any(family), port));
                    rtcp = new UdpClient(family);
                    rtcp.Client.Bind(new IPEndPoint(Any(family), port + 1));
                    _rtp = rtp;
                    _rtcp = rtcp;
                    ServerRtpPort = port;
                    ServerRtcpPort = port + 1;
                    _clientRtp = new IPEndPoint(client, _transport.ClientRtpPort);
                    _clientRtcp = new IPEndPoint(client, _transport.ClientRtcpPort);
                    IgnoreIcmpReset(_rtp);
                    IgnoreIcmpReset(_rtcp);
                    _rtcp.BeginReceive(OnRtcpReceived, null);
                    return;
                }
                catch (SocketException)
                {
                    rtp?.Close();
                    rtcp?.Close();
                }
            }
            throw new InvalidOperationException($"No free UDP port pair between {portMin} and {portMax}.");
        }

        private static IPAddress Any(AddressFamily family)
            => family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;

        // Without this an ICMP "port unreachable" from the viewer makes the next receive throw.
        private static void IgnoreIcmpReset(UdpClient c)
        {
            const int SIO_UDP_CONNRESET = -1744830452;
            try { c.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
        }

        private void OnRtcpReceived(IAsyncResult ar)
        {
            try
            {
                IPEndPoint from = null;
                _rtcp.EndReceive(ar, ref from);
                // Receiver reports from the viewer keep the session alive.
                if (from != null && from.Address.Equals(_clientRtcp.Address)) Touch();
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { }
            if (_closed) return;
            try { _rtcp.BeginReceive(OnRtcpReceived, null); } catch { }
        }

        public void Play()
        {
            if (Playing) return;
            Playing = true;
            _sender = new Thread(SendLoop) { IsBackground = true, Name = "RTSP sender " + Id };
            _sender.Start();
        }

        /// <summary>Queues a picture for this viewer; called from the encoder thread.</summary>
        public void Enqueue(AccessUnit au)
        {
            if (!Playing || _closed) return;
            bool askKeyframe = false;
            lock (_queueLock)
            {
                if (_waitingForKeyframe)
                {
                    if (!au.IsKeyframe) return;
                    _waitingForKeyframe = false;
                }
                if (_queue.Count >= _maxQueued)
                {
                    _queue.Clear();
                    if (au.IsKeyframe)
                    {
                        _queue.Enqueue(au);
                    }
                    else
                    {
                        _waitingForKeyframe = true;
                        askKeyframe = true;
                        _log($"Viewer {_connection.RemoteAddress} can't keep up; skipping to the next keyframe.");
                    }
                }
                else
                {
                    _queue.Enqueue(au);
                }
            }
            if (askKeyframe) _requestKeyframe();
            _queueSignal.Set();
        }

        private void SendLoop()
        {
            try
            {
                while (!_closed)
                {
                    _queueSignal.WaitOne(500);
                    while (!_closed)
                    {
                        AccessUnit au;
                        lock (_queueLock)
                        {
                            if (_queue.Count == 0) break;
                            au = _queue.Dequeue();
                        }
                        var packets = Packetizer.Packetize(au);
                        if (_transport.Tcp) _connection.WriteInterleaved(_transport.RtpChannel, packets);
                        else foreach (var p in packets) _rtp.Send(p, p.Length, _clientRtp);

                        var now = DateTime.UtcNow;
                        if (now - _lastSenderReport >= SenderReportInterval)
                        {
                            _lastSenderReport = now;
                            var sr = Packetizer.SenderReport(now, Packetizer.LastRtpTimestamp);
                            if (_transport.Tcp) _connection.WriteInterleaved(_transport.RtcpChannel, new List<byte[]> { sr });
                            else _rtcp.Send(sr, sr.Length, _clientRtcp);
                        }
                    }
                }
            }
            catch (Exception ex) when (!_closed)
            {
                _log($"Sending to {_connection.RemoteAddress} stopped: {ex.Message}");
                _connection.Close();
            }
            catch
            {
                // closed while sending
            }
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            Playing = false;
            _queueSignal.Set();
            try { _rtp?.Close(); } catch { }
            try { _rtcp?.Close(); } catch { }
            if (_sender != null && _sender != Thread.CurrentThread) _sender.Join(2000);
        }
    }
}
