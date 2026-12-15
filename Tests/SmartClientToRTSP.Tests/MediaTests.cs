using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using FFmpeg.AutoGen;
using SmartClientToRTSP.Core;
using SmartClientToRTSP.Media;
using SmartClientToRTSP.Rtsp;
using Xunit;
using Xunit.Abstractions;

namespace SmartClientToRTSP.Tests
{
    public class FitTests
    {
        [Fact]
        public void BlackBarsKeepTheShapeAndCentre()
        {
            // A square source in a 16:9 picture: bars left and right.
            var (src, dst) = StreamProfile.Fit(800, 800, 1920, 1080, FitMode.BlackBars);
            Assert.Equal(new IntRect(0, 0, 800, 800), src);
            Assert.Equal(new IntRect(420, 0, 1080, 1080), dst);

            // A wide source: bars top and bottom, even numbers only.
            (_, dst) = StreamProfile.Fit(3000, 1000, 1920, 1080, FitMode.BlackBars);
            Assert.Equal(1920, dst.Width);
            Assert.Equal(640, dst.Height);
            Assert.Equal(220, dst.Y);
            Assert.True(dst.X % 2 == 0 && dst.Y % 2 == 0 && dst.Width % 2 == 0 && dst.Height % 2 == 0);
        }

        [Fact]
        public void StretchFillsEverything()
        {
            var (src, dst) = StreamProfile.Fit(333, 777, 1920, 1080, FitMode.Stretch);
            Assert.Equal(new IntRect(0, 0, 333, 777), src);
            Assert.Equal(new IntRect(0, 0, 1920, 1080), dst);
        }

        [Fact]
        public void CropToFillReadsTheCentre()
        {
            var (src, dst) = StreamProfile.Fit(1000, 1000, 1920, 1080, FitMode.CropToFill);
            Assert.Equal(new IntRect(0, 0, 1920, 1080), dst);
            Assert.Equal(new IntRect(0, 219, 1000, 562), src); // 562.5 rounds to even

            (src, _) = StreamProfile.Fit(4000, 1000, 1920, 1080, FitMode.CropToFill);
            Assert.Equal(new IntRect(1111, 0, 1778, 1000), src);
        }

        [Fact]
        public void SameShapeNeedsNoBars()
        {
            var (_, dst) = StreamProfile.Fit(1280, 720, 1920, 1080, FitMode.BlackBars);
            Assert.Equal(new IntRect(0, 0, 1920, 1080), dst);
        }

        [Theory]
        [InlineData(OutputResolution.FullHd, StreamQuality.Low, 3000)]
        [InlineData(OutputResolution.FullHd, StreamQuality.Medium, 6000)]
        [InlineData(OutputResolution.FullHd, StreamQuality.High, 10000)]
        [InlineData(OutputResolution.Uhd4K, StreamQuality.Low, 8000)]
        [InlineData(OutputResolution.Uhd4K, StreamQuality.Medium, 15000)]
        [InlineData(OutputResolution.Uhd4K, StreamQuality.High, 25000)]
        public void ProfilesHaveTheAgreedBitrates(OutputResolution r, StreamQuality q, int kbps)
        {
            Assert.Equal(kbps, StreamProfile.BitrateKbps(r, q));
        }
    }

    /// <summary>A moving test picture in BGRA.</summary>
    internal sealed class TestPattern : IDisposable
    {
        public readonly int Width, Height, Stride;
        public readonly IntPtr Pixels;

        public TestPattern(int width, int height)
        {
            Width = width;
            Height = height;
            Stride = width * 4;
            Pixels = Marshal.AllocHGlobal(Stride * height);
        }

        public unsafe void Draw(int frame)
        {
            var p = (byte*)Pixels;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var o = y * Stride + x * 4;
                p[o] = (byte)(x + frame * 4);
                p[o + 1] = (byte)(y + frame * 2);
                p[o + 2] = (byte)((x ^ y) + frame);
                p[o + 3] = 255;
            }
        }

        public void Dispose() => Marshal.FreeHGlobal(Pixels);
    }

    public class EncoderTests
    {
        private readonly ITestOutputHelper _out;
        public EncoderTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void X264GivesKeyframesWithParameterSetsEverySecond()
        {
            using (var pattern = new TestPattern(640, 360))
            using (var enc = new H264Encoder(1920, 1080, 10, 3000, _out.WriteLine))
            {
                enc.Open(new[] { "libx264" });
                var pictures = new List<EncodedPicture>();
                for (int i = 0; i < 25; i++)
                {
                    pattern.Draw(i);
                    pictures.AddRange(enc.Encode(pattern.Pixels, pattern.Width, pattern.Height, pattern.Stride,
                        FitMode.BlackBars, i * 9000L, forceKeyframe: i == 15));
                }

                Assert.Equal(25, pictures.Count); // zero latency: one picture out per picture in
                Assert.Equal(Enumerable.Range(0, 25).Select(i => i * 9000L), pictures.Select(p => p.Timestamp90k));

                var keyframes = pictures.Select((p, i) => (i, nals: H264.SplitAnnexB(p.AnnexB)))
                    .Where(x => x.nals.Any(n => H264.NalType(n) == H264.NalIdr)).ToList();
                // At most one second (10 pictures) between keyframes; x264 may put one earlier on a scene
                // change. The forced one comes exactly where it was asked for.
                var positions = keyframes.Select(k => k.i).ToList();
                Assert.Equal(0, positions[0]);
                Assert.Contains(15, positions);
                Assert.All(positions.Zip(positions.Skip(1), (a, b) => b - a), gap => Assert.InRange(gap, 1, 10));
                Assert.InRange(24 - positions.Last(), 0, 9);
                Assert.All(keyframes, k =>
                {
                    Assert.Contains(k.nals, n => H264.NalType(n) == H264.NalSps);
                    Assert.Contains(k.nals, n => H264.NalType(n) == H264.NalPps);
                });
            }
        }

        [Fact]
        public void DefaultOrderOpensSomeEncoder()
        {
            using (var enc = new H264Encoder(1920, 1080, 15, 6000, _out.WriteLine))
            {
                enc.Open();
                _out.WriteLine("Picked: " + enc.EncoderName);
                Assert.Contains(enc.EncoderName, H264Encoder.Candidates);
            }
        }
    }

    /// <summary>
    /// End to end: our encoder feeds our server, and FFmpeg's own RTSP client (libavformat) connects,
    /// logs in and decodes the stream; an independent client implementation, over TCP and UDP.
    /// </summary>
    public class EndToEndTests
    {
        private readonly ITestOutputHelper _out;
        public EndToEndTests(ITestOutputHelper output) { _out = output; }

        [Theory]
        [InlineData("tcp", true, "libx264")]
        [InlineData("udp", true, "libx264")]
        [InlineData("tcp", false, "libx264")]
        [InlineData("tcp", true, null)] // automatic choice: hardware when the machine has it
        public void FfmpegClientLogsInAndDecodes(string transport, bool digest, string encoder)
        {
            var log = new List<string>();
            using (var server = new RtspServer(new RtspServerOptions
            {
                Port = 0, BindAddress = IPAddress.Loopback, Username = "viewer", Password = "pa55word",
                AllowDigest = digest, UdpPortMin = 53000, UdpPortMax = 53999,
            }, m => { lock (log) log.Add(m); }))
            using (var pattern = new TestPattern(800, 800))
            using (var enc = new H264Encoder(1920, 1080, 15, 3000, null))
            {
                enc.Open(encoder == null ? null : new[] { encoder });
                _out.WriteLine("Encoder: " + enc.EncoderName);
                server.Start();
                bool keyframe = false;
                server.KeyframeRequested += () => keyframe = true;

                var stop = false;
                var feeder = new Thread(() =>
                {
                    for (int i = 0; !stop; i++)
                    {
                        pattern.Draw(i);
                        var force = keyframe;
                        keyframe = false;
                        foreach (var p in enc.Encode(pattern.Pixels, pattern.Width, pattern.Height, pattern.Stride,
                                     FitMode.BlackBars, server.CurrentTimestamp90k, force))
                            server.PushAccessUnit(p.AnnexB, p.Timestamp90k);
                        Thread.Sleep(66);
                    }
                }) { IsBackground = true };
                feeder.Start();
                try
                {
                    var (width, height, decoded) = FfmpegClient.Read(
                        $"rtsp://viewer:pa55word@127.0.0.1:{server.Port}/stream", transport, 20);
                    Assert.Equal(1920, width);
                    Assert.Equal(1080, height);
                    Assert.True(decoded >= 20, $"decoded {decoded} pictures");
                }
                finally
                {
                    stop = true;
                    feeder.Join();
                    lock (log) foreach (var l in log) _out.WriteLine(l);
                }
                lock (log)
                {
                    Assert.Contains(log, l => l.Contains($"started watching ({transport.ToUpperInvariant()})"));
                    Assert.DoesNotContain(log, l => l.Contains("Wrong username"));
                }
            }
        }
    }

    internal static unsafe class FfmpegClient
    {
        /// <summary>Opens the URL with libavformat, decodes <paramref name="pictures"/> pictures, returns their size.</summary>
        public static (int width, int height, int decoded) Read(string url, string transport, int pictures)
        {
            FfmpegLoader.Setup();
            AVFormatContext* fmt = null;
            AVDictionary* opts = null;
            ffmpeg.av_dict_set(&opts, "rtsp_transport", transport, 0);
            ffmpeg.av_dict_set(&opts, "timeout", "5000000", 0);
            var ret = ffmpeg.avformat_open_input(&fmt, url, null, &opts);
            ffmpeg.av_dict_free(&opts);
            if (ret < 0) throw new InvalidOperationException("avformat_open_input: " + FfmpegLoader.Error(ret));
            AVCodecContext* dec = null;
            AVFrame* frame = ffmpeg.av_frame_alloc();
            AVPacket* pkt = ffmpeg.av_packet_alloc();
            try
            {
                ret = ffmpeg.avformat_find_stream_info(fmt, null);
                if (ret < 0) throw new InvalidOperationException("find_stream_info: " + FfmpegLoader.Error(ret));
                var stream = fmt->streams[0];
                var codec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
                dec = ffmpeg.avcodec_alloc_context3(codec);
                ffmpeg.avcodec_parameters_to_context(dec, stream->codecpar);
                ret = ffmpeg.avcodec_open2(dec, codec, null);
                if (ret < 0) throw new InvalidOperationException("decoder: " + FfmpegLoader.Error(ret));

                int decoded = 0, w = 0, h = 0;
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (decoded < pictures && DateTime.UtcNow < deadline)
                {
                    ret = ffmpeg.av_read_frame(fmt, pkt);
                    if (ret < 0) throw new InvalidOperationException("av_read_frame: " + FfmpegLoader.Error(ret));
                    if (ffmpeg.avcodec_send_packet(dec, pkt) >= 0)
                    {
                        while (ffmpeg.avcodec_receive_frame(dec, frame) >= 0)
                        {
                            decoded++;
                            w = frame->width;
                            h = frame->height;
                        }
                    }
                    ffmpeg.av_packet_unref(pkt);
                }
                return (w, h, decoded);
            }
            finally
            {
                ffmpeg.av_packet_free(&pkt);
                ffmpeg.av_frame_free(&frame);
                if (dec != null) ffmpeg.avcodec_free_context(&dec);
                ffmpeg.avformat_close_input(&fmt);
            }
        }
    }
}
