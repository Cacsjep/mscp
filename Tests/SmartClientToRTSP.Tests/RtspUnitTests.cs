using System;
using System.IO;
using System.Linq;
using System.Text;
using SmartClientToRTSP.Rtsp;
using Xunit;

namespace SmartClientToRTSP.Tests
{
    public class RtspReaderTests
    {
        private static RtspReader Reader(string text, params byte[][] prefix)
        {
            var ms = new MemoryStream();
            foreach (var p in prefix) ms.Write(p, 0, p.Length);
            var b = Encoding.ASCII.GetBytes(text);
            ms.Write(b, 0, b.Length);
            ms.Position = 0;
            return new RtspReader(ms);
        }

        [Fact]
        public void ReadsRequestLineHeadersAndBody()
        {
            var r = Reader("SET_PARAMETER rtsp://h:8554/stream RTSP/1.0\r\nCSeq: 7\r\ncontent-length: 5\r\nX-A:  b \r\n\r\nhello");
            var req = r.ReadRequest();
            Assert.Equal("SET_PARAMETER", req.Method);
            Assert.Equal("rtsp://h:8554/stream", req.Uri);
            Assert.Equal("7", req.CSeq);
            Assert.Equal("b", req.Header("x-a"));
            Assert.Equal("hello", Encoding.ASCII.GetString(req.Body));
            Assert.Null(r.ReadRequest());
        }

        [Fact]
        public void SkipsInterleavedFramesAndReportsTheirChannel()
        {
            var frame = new byte[] { (byte)'$', 1, 0, 3, 9, 9, 9 };
            var r = Reader("OPTIONS * RTSP/1.0\r\nCSeq: 1\r\n\r\n", frame);
            int channel = -1;
            r.InterleavedFrame = c => channel = c;
            var req = r.ReadRequest();
            Assert.Equal(1, channel);
            Assert.Equal("OPTIONS", req.Method);
            Assert.Equal("", req.Path);
        }

        [Fact]
        public void RejectsGarbage()
        {
            Assert.Throws<RtspProtocolException>(() => Reader("GET / HTTP/1.1\r\n\r\n").ReadRequest());
        }

        [Theory]
        [InlineData("rtsp://10.0.0.1:8554/stream", "stream")]
        [InlineData("rtsp://10.0.0.1:8554/stream/trackID=0", "stream/trackID=0")]
        [InlineData("rtsp://[::1]:8554/stream/?x=1", "stream")]
        [InlineData("rtsp://10.0.0.1:8554", "")]
        [InlineData("/stream", "stream")]
        public void PathIgnoresHostAndSlashes(string uri, string path)
        {
            Assert.Equal(path, new RtspRequest { Uri = uri }.Path);
        }

        [Fact]
        public void ResponseHasCSeqFirstAndContentLength()
        {
            var bytes = new RtspResponse(200, "OK").Add("Public", "OPTIONS").WithBody("application/sdp", "v=0\r\n").Serialize("3");
            var text = Encoding.UTF8.GetString(bytes);
            Assert.StartsWith("RTSP/1.0 200 OK\r\nCSeq: 3\r\nPublic: OPTIONS\r\n", text);
            Assert.Contains("Content-Length: 5\r\n\r\nv=0\r\n", text);
        }
    }

    public class RtspAuthenticatorTests
    {
        [Fact]
        public void DigestMatchesTheRfc2617Example()
        {
            var r = RtspAuthenticator.DigestResponse("Mufasa", "testrealm@host.com", "Circle Of Life", "GET",
                "/dir/index.html", "dcd98b7102dd2f0e8b11d0f600bfb0c093", "auth", "00000001", "0a4f113b");
            Assert.Equal("6629fae49393a05397450978507c4ef1", r);
        }

        private static string DigestHeader(RtspAuthenticator a, string user, string password, string nonce, string uri = "rtsp://h/stream", string method = "DESCRIBE")
        {
            var resp = RtspAuthenticator.DigestResponse(user, a.Realm, password, method, uri, nonce);
            return $"Digest username=\"{user}\", realm=\"{a.Realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{resp}\"";
        }

        [Fact]
        public void DigestWithTheRightPasswordIsAccepted()
        {
            var a = new RtspAuthenticator("viewer", "s3cret");
            Assert.Equal(RtspAuthenticator.Result.Ok, a.Check("DESCRIBE", DigestHeader(a, "viewer", "s3cret", a.NewNonce())));
        }

        [Fact]
        public void DigestWithAWrongPasswordOrUserFails()
        {
            var a = new RtspAuthenticator("viewer", "s3cret");
            Assert.Equal(RtspAuthenticator.Result.Failed, a.Check("DESCRIBE", DigestHeader(a, "viewer", "wrong", a.NewNonce())));
            Assert.Equal(RtspAuthenticator.Result.Failed, a.Check("DESCRIBE", DigestHeader(a, "other", "s3cret", a.NewNonce())));
        }

        [Fact]
        public void ANonceFromAnotherServerFails()
        {
            var a = new RtspAuthenticator("viewer", "s3cret");
            var b = new RtspAuthenticator("viewer", "s3cret");
            Assert.Equal(RtspAuthenticator.Result.Failed, a.Check("DESCRIBE", DigestHeader(a, "viewer", "s3cret", b.NewNonce())));
        }

        [Fact]
        public void AnOldNonceIsStale()
        {
            var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
            var a = new RtspAuthenticator("viewer", "s3cret", clock: () => now);
            var nonce = a.NewNonce();
            now = now.AddMinutes(11);
            Assert.Equal(RtspAuthenticator.Result.StaleNonce, a.Check("PLAY", DigestHeader(a, "viewer", "s3cret", nonce, method: "PLAY")));
            Assert.Contains(a.Challenges(stale: true), c => c.Contains("stale=TRUE"));
        }

        [Fact]
        public void BasicIsCheckedAndCanBeTurnedOff()
        {
            var a = new RtspAuthenticator("viewer", "s3:cret");
            string Basic(string up) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(up));
            Assert.Equal(RtspAuthenticator.Result.Ok, a.Check("DESCRIBE", Basic("viewer:s3:cret")));
            Assert.Equal(RtspAuthenticator.Result.Failed, a.Check("DESCRIBE", Basic("viewer:s3")));
            Assert.Equal(RtspAuthenticator.Result.Failed, a.Check("DESCRIBE", "Basic ###"));
            Assert.Equal(RtspAuthenticator.Result.Missing, a.Check("DESCRIBE", null));

            var digestOnly = new RtspAuthenticator("viewer", "s3:cret", allowBasic: false);
            Assert.Equal(RtspAuthenticator.Result.Failed, digestOnly.Check("DESCRIBE", Basic("viewer:s3:cret")));
            Assert.DoesNotContain(digestOnly.Challenges(), c => c.StartsWith("Basic"));
        }

        [Fact]
        public void APasswordIsRequired()
        {
            Assert.Throws<ArgumentException>(() => new RtspAuthenticator("viewer", ""));
            Assert.Throws<ArgumentException>(() => new RtspAuthenticator("", "x"));
        }

        [Fact]
        public void ParsesQuotedAndBareParameters()
        {
            var p = RtspAuthenticator.ParseParams("username=\"a\\\"b\", qop=auth, nc=00000001,uri=\"rtsp://h/s,x\"");
            Assert.Equal("a\"b", p["username"]);
            Assert.Equal("auth", p["qop"]);
            Assert.Equal("00000001", p["nc"]);
            Assert.Equal("rtsp://h/s,x", p["uri"]);
        }
    }

    public class RtspTransportTests
    {
        [Fact]
        public void ParsesUdp()
        {
            var t = RtspTransport.Parse("RTP/AVP;unicast;client_port=5000-5001");
            Assert.False(t.Tcp);
            Assert.Equal(5000, t.ClientRtpPort);
            Assert.Equal(5001, t.ClientRtcpPort);
            Assert.Equal("RTP/AVP;unicast;client_port=5000-5001;server_port=50000-50001;ssrc=0000ABCD", t.Reply(0xABCD, 50000, 50001));
        }

        [Fact]
        public void ParsesTcp()
        {
            var t = RtspTransport.Parse("RTP/AVP/TCP;unicast;interleaved=2-3");
            Assert.True(t.Tcp);
            Assert.Equal(2, t.RtpChannel);
            Assert.Equal(3, t.RtcpChannel);
            Assert.StartsWith("RTP/AVP/TCP;unicast;interleaved=2-3;", t.Reply(1, 0, 0));
        }

        [Fact]
        public void PicksTheFirstSupportedOption()
        {
            var t = RtspTransport.Parse("RTP/AVP;multicast, RTP/SAVP;unicast;client_port=1-2, RTP/AVP/TCP;unicast;interleaved=0-1");
            Assert.True(t.Tcp);
        }

        [Theory]
        [InlineData("RTP/AVP;multicast;port=5000-5001")]
        [InlineData("RTP/AVP;unicast")]
        [InlineData("RAW/RAW/UDP;unicast;client_port=1-2")]
        [InlineData("RTP/AVP;unicast;client_port=0-1")]
        [InlineData("")]
        public void RejectsWhatWeDontServe(string header)
        {
            Assert.Null(RtspTransport.Parse(header));
        }
    }

    public class H264Tests
    {
        [Fact]
        public void SplitsAnnexBWithThreeAndFourByteStartCodes()
        {
            var data = new byte[] { 0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 0, 0, 0, 1, 0x65, 4, 5 };
            var nals = H264.SplitAnnexB(data);
            Assert.Equal(3, nals.Count);
            Assert.Equal(new byte[] { 0x67, 1, 2 }, nals[0]);
            Assert.Equal(new byte[] { 0x68, 3 }, nals[1]);
            Assert.Equal(new byte[] { 0x65, 4, 5 }, nals[2]);
            Assert.True(new AccessUnit(nals, 0).IsKeyframe);
        }

        [Fact]
        public void SmallNalGoesInOnePacketWithMarker()
        {
            var p = new RtpH264Packetizer(0x11223344, 65535, 1000);
            var packets = p.Packetize(new AccessUnit(new[] { new byte[] { 0x41, 1, 2, 3 } }, 90));
            var pkt = Assert.Single(packets);
            Assert.Equal(0x80, pkt[0]);
            Assert.Equal(0x80 | 96, pkt[1]); // marker + PT 96
            Assert.Equal(new byte[] { 0xFF, 0xFF }, pkt.Skip(2).Take(2).ToArray()); // seq 65535
            Assert.Equal(1090u, (uint)(pkt[4] << 24 | pkt[5] << 16 | pkt[6] << 8 | pkt[7]));
            Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, pkt.Skip(8).Take(4).ToArray());
            Assert.Equal(new byte[] { 0x41, 1, 2, 3 }, pkt.Skip(12).ToArray());
            Assert.Equal(0, p.NextSequence); // wrapped
        }

        [Fact]
        public void LargeNalIsSplitIntoFuA()
        {
            var nal = new byte[3001];
            nal[0] = 0x65; // nri 3, IDR
            for (int i = 1; i < nal.Length; i++) nal[i] = (byte)i;
            var sps = new byte[] { 0x67, 0x42, 0xE0, 0x1F };
            var p = new RtpH264Packetizer(1, 0, 0, maxPayload: 1000);
            var packets = p.Packetize(new AccessUnit(new[] { sps, nal }, 0));

            Assert.Equal(1 + 4, packets.Count); // SPS + 3000 bytes in chunks of 998
            Assert.Equal(0, packets[0][1] & 0x80); // no marker on the SPS
            var fus = packets.Skip(1).ToList();
            Assert.All(fus, f => Assert.Equal(0x60 | 28, f[12])); // FU indicator keeps NRI
            Assert.Equal(0x80 | 5, fus[0][13]); // start bit
            Assert.Equal(0x40 | 5, fus[3][13]); // end bit
            Assert.Equal(5, fus[1][13]);
            Assert.Equal(0x80, fus[3][1] & 0x80); // marker on the last packet only
            Assert.All(fus.Take(3), f => Assert.Equal(0, f[1] & 0x80));

            var rebuilt = new[] { nal[0] }.Concat(fus.SelectMany(f => f.Skip(14))).ToArray();
            Assert.Equal(nal, rebuilt);
            Assert.All(packets, x => Assert.True(x.Length <= 12 + 1000));
        }

        [Fact]
        public void SenderReportCarriesCounts()
        {
            var p = new RtpH264Packetizer(7, 0, 0);
            p.Packetize(new AccessUnit(new[] { new byte[] { 0x41, 1 } }, 0));
            var sr = p.SenderReport(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1234);
            Assert.Equal(28, sr.Length);
            Assert.Equal(200, sr[1]);
            Assert.Equal(1, sr[23]); // one packet
            Assert.Equal(2, sr[27]); // two payload bytes
        }

        [Fact]
        public void SdpNamesTheTrackAndParameterSets()
        {
            var sdp = Sdp.Build("192.0.2.1", 42, new byte[] { 0x67, 0x64, 0x00, 0x28 }, new byte[] { 0x68, 0xEE });
            Assert.Contains("m=video 0 RTP/AVP 96\r\n", sdp);
            Assert.Contains("a=rtpmap:96 H264/90000\r\n", sdp);
            Assert.Contains("profile-level-id=640028", sdp);
            Assert.Contains("sprop-parameter-sets=Z2QAKA==,aO4=", sdp);
            Assert.Contains("a=control:trackID=0\r\n", sdp);
            Assert.DoesNotContain("sprop", Sdp.Build("192.0.2.1", 42, null, null));
        }
    }
}
