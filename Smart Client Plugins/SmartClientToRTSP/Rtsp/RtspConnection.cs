using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>One client's RTSP (TCP) connection: reads requests, answers them, and carries interleaved RTP.</summary>
    internal sealed class RtspConnection
    {
        private const string Public = "OPTIONS, DESCRIBE, SETUP, PLAY, TEARDOWN, GET_PARAMETER, SET_PARAMETER";

        private readonly RtspServer _server;
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private readonly List<RtspSession> _sessions = new List<RtspSession>();

        private bool HasSessions { get { lock (_sessions) return _sessions.Count > 0; } }
        private int _closed;

        public IPAddress RemoteAddress { get; }
        public bool Interested { get; private set; }

        public RtspConnection(RtspServer server, TcpClient client)
        {
            _server = server;
            _client = client;
            _client.NoDelay = true;
            _client.SendTimeout = 10000;
            // A connection without a session that sends nothing (someone holding slots) is closed after twice the
            // session timeout. With a session, the session timeout decides: UDP viewers may keep it alive with
            // RTCP only, so their control connection can stay quiet.
            _client.ReceiveTimeout = (int)(server.Options.SessionTimeout.TotalMilliseconds * 2);
            _stream = client.GetStream();
            var remote = (IPEndPoint)client.Client.RemoteEndPoint;
            RemoteAddress = remote.Address.IsIPv4MappedToIPv6 ? remote.Address.MapToIPv4() : remote.Address;
        }

        public void Run()
        {
            try
            {
                var reader = new RtspReader(_stream) { InterleavedFrame = _ => TouchSessions() };
                while (_closed == 0)
                {
                    RtspRequest req;
                    try
                    {
                        req = reader.ReadRequest();
                    }
                    catch (IOException ex) when (ex.InnerException is SocketException se &&
                                                 se.SocketErrorCode == SocketError.TimedOut && HasSessions)
                    {
                        continue; // quiet control connection of a playing viewer; ExpireSessions handles dead ones
                    }
                    if (req == null) break;
                    TouchSessions();
                    var res = Handle(req);
                    var bytes = res.Serialize(req.CSeq);
                    lock (_writeLock) _stream.Write(bytes, 0, bytes.Length);
                    if (res.Status == 403 && _server.IsBlocked(RemoteAddress)) break;
                }
            }
            catch (RtspProtocolException ex)
            {
                _server.Log($"Closed connection from {RemoteAddress}: {ex.Message}");
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            catch (Exception ex)
            {
                _server.Log($"Connection from {RemoteAddress} failed: {ex.Message}");
            }
            finally
            {
                Close();
            }
        }

        private void TouchSessions()
        {
            lock (_sessions) foreach (var s in _sessions) s.Touch();
        }

        public void WriteInterleaved(int channel, List<byte[]> packets)
        {
            int total = packets.Sum(p => p.Length + 4);
            var buf = new byte[total];
            int o = 0;
            foreach (var p in packets)
            {
                buf[o] = (byte)'$';
                buf[o + 1] = (byte)channel;
                buf[o + 2] = (byte)(p.Length >> 8);
                buf[o + 3] = (byte)p.Length;
                Buffer.BlockCopy(p, 0, buf, o + 4, p.Length);
                o += p.Length + 4;
            }
            lock (_writeLock) _stream.Write(buf, 0, buf.Length);
        }

        internal RtspResponse Handle(RtspRequest req)
        {
            var res = Dispatch(req);
            res.Add("Server", RtspServer.ServerName);
            res.Add("Date", DateTime.UtcNow.ToString("r", CultureInfo.InvariantCulture));
            return res;
        }

        private RtspResponse Dispatch(RtspRequest req)
        {
            if (req.Version != "RTSP/1.0")
                return new RtspResponse(505, "RTSP Version Not Supported");

            if (req.Method == "OPTIONS")
                return new RtspResponse(200, "OK").Add("Public", Public);

            if (_server.IsBlocked(RemoteAddress))
                return new RtspResponse(403, "Forbidden");

            var auth = _server.Authenticator.Check(req.Method, req.Header("Authorization"));
            if (auth != RtspAuthenticator.Result.Ok)
            {
                if (auth == RtspAuthenticator.Result.Failed)
                {
                    _server.Log($"Wrong username or password from {RemoteAddress}.");
                    if (_server.RecordFailure(RemoteAddress))
                    {
                        _server.Log($"Blocked {RemoteAddress} for {RtspServer.BlockDuration.TotalSeconds:0} s after repeated failed logins.");
                        return new RtspResponse(403, "Forbidden");
                    }
                }
                var unauthorized = new RtspResponse(401, "Unauthorized");
                foreach (var c in _server.Authenticator.Challenges(auth == RtspAuthenticator.Result.StaleNonce))
                    unauthorized.Add("WWW-Authenticate", c);
                return unauthorized;
            }

            switch (req.Method)
            {
                case "DESCRIBE": return Describe(req);
                case "SETUP": return Setup(req);
                case "PLAY": return Play(req);
                case "TEARDOWN": return Teardown(req);
                case "GET_PARAMETER":
                case "SET_PARAMETER":
                    return WithSession(new RtspResponse(200, "OK"), FindSession(req));
                default:
                    return new RtspResponse(501, "Not Implemented").Add("Public", Public);
            }
        }

        private bool IsStreamPath(string path) => string.Equals(path, _server.Options.Path, StringComparison.OrdinalIgnoreCase);

        private bool IsTrackPath(string path)
        {
            if (string.Equals(path, "trackID=0", StringComparison.OrdinalIgnoreCase)) return true;
            if (IsStreamPath(path)) return true;
            return string.Equals(path, _server.Options.Path + "/trackID=0", StringComparison.OrdinalIgnoreCase);
        }

        private RtspResponse Describe(RtspRequest req)
        {
            if (!IsStreamPath(req.Path)) return new RtspResponse(404, "Not Found");
            if (!Interested)
            {
                Interested = true;
                _server.UpdateDemand();
            }
            var accept = req.Header("Accept");
            if (accept != null && accept.IndexOf("application/sdp", StringComparison.OrdinalIgnoreCase) < 0 && accept != "*/*")
                return new RtspResponse(406, "Not Acceptable");

            _server.WaitForParameterSets(TimeSpan.FromSeconds(3));
            var (sps, pps) = _server.ParameterSets;
            var local = (IPEndPoint)_client.Client.LocalEndPoint;
            var localAddress = local.Address.IsIPv4MappedToIPv6 ? local.Address.MapToIPv4() : local.Address;
            var sdp = Sdp.Build(localAddress.ToString(), _server.SessionVersion, sps, pps);

            var baseUri = req.Uri.TrimEnd('/') + "/";
            return new RtspResponse(200, "OK")
                .Add("Content-Base", baseUri)
                .WithBody("application/sdp", sdp);
        }

        private RtspResponse Setup(RtspRequest req)
        {
            if (!IsTrackPath(req.Path)) return new RtspResponse(404, "Not Found");
            if (FindSession(req) != null) return new RtspResponse(459, "Aggregate Operation Not Allowed");
            if (req.Header("Session") != null) return new RtspResponse(454, "Session Not Found");

            var transport = RtspTransport.Parse(req.Header("Transport"));
            if (transport == null) return new RtspResponse(461, "Unsupported Transport");

            if (!_server.TryReserveSession()) return new RtspResponse(453, "Not Enough Bandwidth");

            var session = _server.CreateSession(this, transport);
            try
            {
                if (!transport.Tcp)
                    session.OpenUdp(RemoteAddress, _server.Options.UdpPortMin, _server.Options.UdpPortMax, _server.Random);
            }
            catch (Exception ex)
            {
                _server.Log($"SETUP from {RemoteAddress} failed: {ex.Message}");
                _server.RemoveSession(session);
                session.Dispose();
                return new RtspResponse(500, "Internal Server Error");
            }

            lock (_sessions) _sessions.Add(session);
            if (!Interested)
            {
                Interested = true;
                _server.UpdateDemand();
            }
            return new RtspResponse(200, "OK")
                .Add("Transport", transport.Reply(session.Packetizer.Ssrc, session.ServerRtpPort, session.ServerRtcpPort))
                .Add("Session", $"{session.Id};timeout={(int)_server.Options.SessionTimeout.TotalSeconds}");
        }

        private RtspResponse Play(RtspRequest req)
        {
            var session = FindSession(req);
            if (session == null) return new RtspResponse(454, "Session Not Found");
            var p = req.Path;
            if (p.Length > 0 && !IsStreamPath(p) && !IsTrackPath(p)) return new RtspResponse(404, "Not Found");

            var trackUri = req.Uri.TrimEnd('/');
            if (!trackUri.EndsWith("trackID=0", StringComparison.OrdinalIgnoreCase)) trackUri += "/trackID=0";
            var res = new RtspResponse(200, "OK")
                .Add("Range", "npt=0.000-")
                .Add("RTP-Info", $"url={trackUri};seq={session.Packetizer.NextSequence};rtptime={session.Packetizer.RtpTimestamp(_server.CurrentTimestamp90k)}");
            WithSession(res, session);

            if (!session.Playing)
            {
                session.Play();
                _server.Log($"Viewer {RemoteAddress} started watching ({(session.Transport.Tcp ? "TCP" : "UDP")}).");
                _server.ViewersChanged();
                _server.RequestKeyframe();
            }
            return res;
        }

        private RtspResponse Teardown(RtspRequest req)
        {
            var session = FindSession(req);
            if (session == null) return new RtspResponse(454, "Session Not Found");
            EndSession(session);
            return new RtspResponse(200, "OK");
        }

        private RtspResponse WithSession(RtspResponse res, RtspSession session)
        {
            if (session != null)
                res.Add("Session", $"{session.Id};timeout={(int)_server.Options.SessionTimeout.TotalSeconds}");
            return res;
        }

        private RtspSession FindSession(RtspRequest req)
        {
            var h = req.Header("Session");
            if (h == null) return null;
            var id = h.Split(';')[0].Trim();
            lock (_sessions) return _sessions.FirstOrDefault(s => s.Id == id);
        }

        public void EndSession(RtspSession session)
        {
            bool wasPlaying = session.Playing;
            lock (_sessions) _sessions.Remove(session);
            _server.RemoveSession(session);
            session.Dispose();
            if (wasPlaying)
            {
                _server.Log($"Viewer {RemoteAddress} stopped watching.");
                _server.ViewersChanged();
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1) return;
            List<RtspSession> sessions;
            lock (_sessions) sessions = _sessions.ToList();
            foreach (var s in sessions) EndSession(s);
            try { _client.Close(); } catch { }
            _server.ConnectionClosed(this);
        }
    }
}
