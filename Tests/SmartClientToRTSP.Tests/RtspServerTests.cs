using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using SmartClientToRTSP.Rtsp;
using Xunit;

namespace SmartClientToRTSP.Tests
{
    /// <summary>Runs the real server on the loopback address and talks to it like a viewer would.</summary>
    public sealed class RtspServerTests : IDisposable
    {
        private const string User = "viewer";
        private const string Password = "pa55word";

        private readonly RtspServer _server;
        private readonly List<string> _log = new List<string>();
        private int _keyframeRequests;
        private bool? _demand;

        public RtspServerTests()
        {
            _server = new RtspServer(new RtspServerOptions
            {
                Port = 0,
                BindAddress = IPAddress.Loopback,
                Username = User,
                Password = Password,
                MaxViewers = 2,
                UdpPortMin = 52000,
                UdpPortMax = 52999,
            }, m => { lock (_log) _log.Add(m); });
            _server.KeyframeRequested += () => Interlocked.Increment(ref _keyframeRequests);
            _server.DemandChanged += d => _demand = d;
            _server.Start();
        }

        public void Dispose() => _server.Dispose();

        private string Url => $"rtsp://127.0.0.1:{_server.Port}/stream";

        private static byte[] Sps => new byte[] { 0x67, 0x42, 0xC0, 0x1F, 0xAA };
        private static byte[] Pps => new byte[] { 0x68, 0xCE, 0x3C, 0x80 };

        private static byte[] AnnexB(params byte[][] nals)
        {
            var ms = new MemoryStream();
            foreach (var n in nals)
            {
                ms.Write(new byte[] { 0, 0, 0, 1 }, 0, 4);
                ms.Write(n, 0, n.Length);
            }
            return ms.ToArray();
        }

        private static void WaitUntil(Func<bool> condition, int ms = 3000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (!condition())
            {
                if (DateTime.UtcNow > until) throw new TimeoutException("Condition not met in time.");
                Thread.Sleep(10);
            }
        }

        [Fact]
        public void OptionsNeedsNoLoginButDescribeDoes()
        {
            using (var c = new TestClient(_server.Port))
            {
                var opt = c.Send("OPTIONS", Url);
                Assert.Equal(200, opt.Status);
                Assert.Contains("DESCRIBE", opt.Headers["Public"].Single());

                var desc = c.Send("DESCRIBE", Url);
                Assert.Equal(401, desc.Status);
                var challenges = desc.Headers["WWW-Authenticate"];
                Assert.Contains(challenges, h => h.StartsWith("Digest "));
                Assert.Contains(challenges, h => h.StartsWith("Basic "));
            }
        }

        [Fact]
        public void TcpViewerGetsSdpAndRtpStartingAtAKeyframe()
        {
            _server.SetParameterSets(Sps, Pps);
            using (var c = new TestClient(_server.Port) { UseDigest = true, User = User, Password = Password })
            {
                var desc = c.Send("DESCRIBE", Url, ("Accept", "application/sdp"));
                Assert.Equal(200, desc.Status);
                Assert.Equal(Url + "/", desc.Headers["Content-Base"].Single());
                Assert.Contains("sprop-parameter-sets=" + Convert.ToBase64String(Sps), desc.Body);
                WaitUntil(() => _demand == true);

                var setup = c.Send("SETUP", Url + "/trackID=0", ("Transport", "RTP/AVP/TCP;unicast;interleaved=0-1"));
                Assert.Equal(200, setup.Status);
                Assert.StartsWith("RTP/AVP/TCP;unicast;interleaved=0-1;ssrc=", setup.Headers["Transport"].Single());
                var session = setup.Headers["Session"].Single().Split(';')[0];

                var play = c.Send("PLAY", Url + "/", ("Session", session));
                Assert.Equal(200, play.Status);
                Assert.Contains("seq=", play.Headers["RTP-Info"].Single());
                WaitUntil(() => _keyframeRequests > 0);
                Assert.Equal(1, _server.ViewerCount);

                // A P-frame before the first keyframe is not sent; the keyframe gets SPS/PPS in front.
                _server.PushAccessUnit(AnnexB(new byte[] { 0x41, 1 }), 0);
                _server.PushAccessUnit(AnnexB(new byte[] { 0x65, 2, 3 }), 3000);
                _server.PushAccessUnit(AnnexB(new byte[] { 0x41, 4 }), 6000);

                // Channel 1 carries our RTCP sender reports; the test looks at RTP only.
                var packets = new List<(int channel, byte[] data)>();
                bool sawSenderReport = false;
                while (packets.Count < 4)
                {
                    var f = c.ReadInterleaved();
                    if (f.channel == 1) { sawSenderReport = f.data[1] == 200; continue; }
                    Assert.Equal(0, f.channel);
                    packets.Add(f);
                }
                Assert.True(sawSenderReport);
                Assert.Equal(new[] { 0x67, 0x68, 0x65, 0x41 }, packets.Select(p => (int)p.data[12]));
                Assert.Equal(0x80, packets[2].data[1] & 0x80); // marker at the end of the keyframe
                var seq0 = packets[0].data[2] << 8 | packets[0].data[3];
                var seq3 = packets[3].data[2] << 8 | packets[3].data[3];
                Assert.Equal((seq0 + 3) & 0xFFFF, seq3);

                var teardown = c.Send("TEARDOWN", Url, ("Session", session));
                Assert.Equal(200, teardown.Status);
                Assert.Equal(0, _server.ViewerCount);
            }
            WaitUntil(() => _demand == false);
        }

        [Fact]
        public void UdpViewerGetsRtpOnItsPort()
        {
            using (var rtp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            using (var c = new TestClient(_server.Port) { User = User, Password = Password })
            {
                rtp.Client.ReceiveTimeout = 3000;
                var port = ((IPEndPoint)rtp.Client.LocalEndPoint).Port;
                Assert.Equal(200, c.Send("DESCRIBE", Url).Status);
                var setup = c.Send("SETUP", Url + "/trackID=0", ("Transport", $"RTP/AVP;unicast;client_port={port}-{port + 1};destination=203.0.113.7"));
                Assert.Equal(200, setup.Status);
                var transport = setup.Headers["Transport"].Single();
                Assert.Contains($"client_port={port}-{port + 1};server_port=52", transport);
                var session = setup.Headers["Session"].Single().Split(';')[0];
                Assert.Equal(200, c.Send("PLAY", Url, ("Session", session)).Status);

                _server.PushAccessUnit(AnnexB(Sps, Pps, new byte[] { 0x65, 9 }), 0);
                IPEndPoint from = null;
                var first = rtp.Receive(ref from);
                Assert.Equal(0x67, first[12]);
                Assert.Equal(IPAddress.Loopback, from.Address); // sent to the RTSP client, not to "destination"
            }
        }

        [Fact]
        public void WrongPasswordsAreCountedAndTheAddressIsBlocked()
        {
            using (var c = new TestClient(_server.Port) { User = User, Password = "nope" })
            {
                for (int i = 0; i < 4; i++) Assert.Equal(401, c.Send("DESCRIBE", Url).Status);
                Assert.Equal(403, c.Send("DESCRIBE", Url).Status);
            }
            using (var c = new TestClient(_server.Port) { User = User, Password = Password })
                Assert.Equal(403, c.Send("DESCRIBE", Url).Status);
            Assert.Contains(_log, l => l.StartsWith("Blocked 127.0.0.1"));
        }

        [Fact]
        public void UnknownPathAndTooManyViewersAreRefused()
        {
            using (var c = new TestClient(_server.Port) { User = User, Password = Password })
            {
                Assert.Equal(404, c.Send("DESCRIBE", $"rtsp://127.0.0.1:{_server.Port}/other").Status);
                Assert.Equal(461, c.Send("SETUP", Url, ("Transport", "RTP/AVP;multicast")).Status);
                Assert.Equal(454, c.Send("PLAY", Url, ("Session", "nope")).Status);
            }
            using (var a = new TestClient(_server.Port) { User = User, Password = Password })
            using (var b = new TestClient(_server.Port) { User = User, Password = Password })
            using (var d = new TestClient(_server.Port) { User = User, Password = Password })
            {
                Assert.Equal(200, a.Send("SETUP", Url, ("Transport", "RTP/AVP/TCP;unicast;interleaved=0-1")).Status);
                Assert.Equal(200, b.Send("SETUP", Url, ("Transport", "RTP/AVP/TCP;unicast;interleaved=0-1")).Status);
                Assert.Equal(453, d.Send("SETUP", Url, ("Transport", "RTP/AVP/TCP;unicast;interleaved=0-1")).Status);
            }
        }

        [Fact]
        public void ClosingTheConnectionEndsItsSessions()
        {
            var c = new TestClient(_server.Port) { User = User, Password = Password };
            var setup = c.Send("SETUP", Url, ("Transport", "RTP/AVP/TCP;unicast;interleaved=0-1"));
            Assert.Equal(200, c.Send("PLAY", Url, ("Session", setup.Headers["Session"].Single().Split(';')[0])).Status);
            Assert.Equal(1, _server.ViewerCount);
            c.Dispose();
            WaitUntil(() => _server.ViewerCount == 0);
        }

        /// <summary>A minimal RTSP client: one request at a time, with Basic or Digest login.</summary>
        private sealed class TestClient : IDisposable
        {
            private readonly TcpClient _tcp;
            private readonly Stream _s;
            private int _cseq;
            private string _nonce;
            private string _realm;

            public bool UseDigest { get; set; }
            public string User { get; set; }
            public string Password { get; set; }

            public TestClient(int port)
            {
                _tcp = new TcpClient();
                _tcp.Connect(IPAddress.Loopback, port);
                _tcp.ReceiveTimeout = 5000;
                _s = _tcp.GetStream();
            }

            public sealed class Response
            {
                public int Status;
                public Dictionary<string, List<string>> Headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                public string Body = "";
            }

            public Response Send(string method, string uri, params (string, string)[] headers)
            {
                var res = SendOnce(method, uri, headers);
                if (res.Status == 401 && UseDigest && User != null)
                {
                    var digest = res.Headers["WWW-Authenticate"].First(h => h.StartsWith("Digest "));
                    var p = RtspAuthenticator.ParseParams(digest.Substring(7));
                    _nonce = p["nonce"];
                    _realm = p["realm"];
                    res = SendOnce(method, uri, headers);
                }
                return res;
            }

            private Response SendOnce(string method, string uri, (string, string)[] headers)
            {
                var sb = new StringBuilder($"{method} {uri} RTSP/1.0\r\nCSeq: {++_cseq}\r\n");
                if (User != null && (_nonce != null || !UseDigest))
                {
                    if (UseDigest)
                    {
                        var r = RtspAuthenticator.DigestResponse(User, _realm, Password, method, uri, _nonce);
                        sb.Append($"Authorization: Digest username=\"{User}\", realm=\"{_realm}\", nonce=\"{_nonce}\", uri=\"{uri}\", response=\"{r}\"\r\n");
                    }
                    else
                    {
                        sb.Append("Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + Password)) + "\r\n");
                    }
                }
                foreach (var (k, v) in headers) sb.Append(k).Append(": ").Append(v).Append("\r\n");
                sb.Append("\r\n");
                var bytes = Encoding.ASCII.GetBytes(sb.ToString());
                _s.Write(bytes, 0, bytes.Length);
                return ReadResponse();
            }

            private Response ReadResponse()
            {
                // Media frames may arrive before the response.
                int first;
                while ((first = _s.ReadByte()) == '$')
                {
                    _s.ReadByte();
                    var len = _s.ReadByte() << 8 | _s.ReadByte();
                    ReadExact(len);
                }
                var line = (char)first + ReadLine();
                var res = new Response { Status = int.Parse(line.Split(' ')[1]) };
                string h;
                while ((h = ReadLine()).Length > 0)
                {
                    var i = h.IndexOf(':');
                    var name = h.Substring(0, i).Trim();
                    if (!res.Headers.TryGetValue(name, out var list)) res.Headers[name] = list = new List<string>();
                    list.Add(h.Substring(i + 1).Trim());
                }
                if (res.Headers.TryGetValue("Content-Length", out var cl))
                    res.Body = Encoding.UTF8.GetString(ReadExact(int.Parse(cl[0])));
                Assert.Equal(_cseq.ToString(), res.Headers["CSeq"].Single());
                return res;
            }

            public (int channel, byte[] data) ReadInterleaved()
            {
                var b = _s.ReadByte();
                Assert.Equal('$', b);
                var ch = _s.ReadByte();
                var len = _s.ReadByte() << 8 | _s.ReadByte();
                return (ch, ReadExact(len));
            }

            private string ReadLine()
            {
                var sb = new StringBuilder();
                int b;
                while ((b = _s.ReadByte()) != '\n')
                {
                    if (b < 0) throw new EndOfStreamException();
                    if (b != '\r') sb.Append((char)b);
                }
                return sb.ToString();
            }

            private byte[] ReadExact(int n)
            {
                var buf = new byte[n];
                int got = 0;
                while (got < n)
                {
                    var r = _s.Read(buf, got, n - got);
                    if (r <= 0) throw new EndOfStreamException();
                    got += r;
                }
                return buf;
            }

            public void Dispose() => _tcp.Close();
        }
    }
}
