using System;
using System.Collections.Generic;
using FFmpeg.AutoGen;
using SmartClientToRTSP.Core;

namespace SmartClientToRTSP.Media
{
    /// <summary>One encoded picture in Annex B format with the capture time of its source.</summary>
    public sealed class EncodedPicture
    {
        public byte[] AnnexB;
        public long Timestamp90k;
    }

    /// <summary>
    /// H.264 encoder for the fixed output picture. Tries the hardware encoders first (NVIDIA NVENC,
    /// Intel Quick Sync, AMD AMF) and falls back to x264 on the CPU. Constant bitrate, a keyframe every
    /// second, no B-frames, SPS/PPS in front of every keyframe (no global header) so viewers can join any time.
    /// The BGRA source is fitted into the output with swscale according to the fit mode.
    /// </summary>
    public sealed unsafe class H264Encoder : IDisposable
    {
        public static readonly string[] Candidates = { "h264_nvenc", "h264_qsv", "h264_amf", "libx264" };

        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private readonly int _bitrateKbps;
        private readonly Action<string> _log;

        private AVCodecContext* _ctx;
        private AVFrame* _frame;
        private AVPacket* _packet;
        private SwsContext* _sws;
        private AVPixelFormat _pixFmt;
        private (int w, int h, IntRect src, IntRect dst) _swsKey;
        private long _frameIndex;
        private readonly Dictionary<long, long> _timestamps = new Dictionary<long, long>();

        /// <summary>The FFmpeg name of the encoder in use, e.g. "h264_nvenc" or "libx264".</summary>
        public string EncoderName { get; private set; }
        public bool IsHardware => EncoderName != null && EncoderName != "libx264";
        public int Width => _width;
        public int Height => _height;

        public H264Encoder(int width, int height, int fps, int bitrateKbps, Action<string> log)
        {
            _width = width & ~1;
            _height = height & ~1;
            _fps = StreamProfile.ClampFps(fps);
            _bitrateKbps = bitrateKbps;
            _log = log ?? (_ => { });
        }

        /// <summary>Opens the first encoder that works, in the order of <paramref name="candidates"/> (default: hardware first).</summary>
        public void Open(IEnumerable<string> candidates = null)
        {
            FfmpegLoader.Setup();
            var failures = new List<string>();
            foreach (var name in candidates ?? Candidates)
            {
                var error = TryOpen(name);
                if (error == null)
                {
                    EncoderName = name;
                    _log($"H.264 encoder: {name} ({_width}x{_height}, {_fps} FPS, {_bitrateKbps} kbit/s).");
                    return;
                }
                failures.Add($"{name}: {error}");
                Close();
            }
            throw new InvalidOperationException("No H.264 encoder could be opened. " + string.Join("; ", failures));
        }

        private string TryOpen(string name)
        {
            var codec = ffmpeg.avcodec_find_encoder_by_name(name);
            if (codec == null) return "not in this FFmpeg build";

            _pixFmt = name == "libx264" ? AVPixelFormat.AV_PIX_FMT_YUV420P : AVPixelFormat.AV_PIX_FMT_NV12;
            _ctx = ffmpeg.avcodec_alloc_context3(codec);
            _ctx->width = _width;
            _ctx->height = _height;
            _ctx->time_base = new AVRational { num = 1, den = _fps };
            _ctx->framerate = new AVRational { num = _fps, den = 1 };
            _ctx->pix_fmt = _pixFmt;
            _ctx->gop_size = _fps;
            _ctx->keyint_min = _fps;
            _ctx->max_b_frames = 0;
            long bps = _bitrateKbps * 1000L;
            _ctx->bit_rate = bps;
            _ctx->rc_max_rate = bps;
            _ctx->rc_min_rate = bps;
            _ctx->rc_buffer_size = (int)Math.Min(int.MaxValue, bps);
            _ctx->thread_count = 0;

            var opts = _ctx->priv_data;
            switch (name)
            {
                case "h264_nvenc":
                    ffmpeg.av_opt_set(opts, "preset", "p4", 0);
                    ffmpeg.av_opt_set(opts, "tune", "ll", 0);
                    ffmpeg.av_opt_set(opts, "rc", "cbr", 0);
                    ffmpeg.av_opt_set(opts, "zerolatency", "1", 0);
                    ffmpeg.av_opt_set(opts, "delay", "0", 0);
                    ffmpeg.av_opt_set(opts, "forced-idr", "1", 0);
                    break;
                case "h264_qsv":
                    ffmpeg.av_opt_set(opts, "preset", "veryfast", 0);
                    ffmpeg.av_opt_set(opts, "look_ahead", "0", 0);
                    ffmpeg.av_opt_set(opts, "async_depth", "1", 0);
                    ffmpeg.av_opt_set(opts, "forced_idr", "1", 0);
                    break;
                case "h264_amf":
                    ffmpeg.av_opt_set(opts, "usage", "lowlatency", 0);
                    ffmpeg.av_opt_set(opts, "rc", "cbr", 0);
                    ffmpeg.av_opt_set(opts, "forced_idr", "1", 0);
                    break;
                default:
                    ffmpeg.av_opt_set(opts, "preset", _width > 1920 ? "ultrafast" : "veryfast", 0);
                    ffmpeg.av_opt_set(opts, "tune", "zerolatency", 0);
                    ffmpeg.av_opt_set(opts, "forced-idr", "1", 0);
                    ffmpeg.av_opt_set(opts, "x264-params", "nal-hrd=cbr", 0);
                    break;
            }

            var ret = ffmpeg.avcodec_open2(_ctx, codec, null);
            if (ret < 0) return FfmpegLoader.Error(ret);

            _frame = ffmpeg.av_frame_alloc();
            _frame->format = (int)_pixFmt;
            _frame->width = _width;
            _frame->height = _height;
            ret = ffmpeg.av_frame_get_buffer(_frame, 0);
            if (ret < 0) return FfmpegLoader.Error(ret);
            _packet = ffmpeg.av_packet_alloc();
            return null;
        }

        /// <summary>
        /// Encodes one BGRA picture. <paramref name="bgra"/> points at the top-left pixel; the source is
        /// fitted into the output with <paramref name="mode"/>. Returns the pictures the encoder finished (usually one).
        /// </summary>
        public List<EncodedPicture> Encode(IntPtr bgra, int width, int height, int stride, FitMode mode,
            long timestamp90k, bool forceKeyframe)
        {
            if (_ctx == null) throw new InvalidOperationException("The encoder is not open.");
            var (src, dst) = StreamProfile.Fit(width, height, _width, _height, mode);

            var ret = ffmpeg.av_frame_make_writable(_frame);
            if (ret < 0) throw new InvalidOperationException("av_frame_make_writable: " + FfmpegLoader.Error(ret));

            if (dst.Width != _width || dst.Height != _height) FillBlack();

            var key = (width, height, src, dst);
            if (_sws == null || !_swsKey.Equals(key))
            {
                if (_sws != null) ffmpeg.sws_freeContext(_sws);
                _sws = ffmpeg.sws_getContext(src.Width, src.Height, AVPixelFormat.AV_PIX_FMT_BGRA,
                    dst.Width, dst.Height, _pixFmt, (int)SwsFlags.SWS_BILINEAR, null, null, null);
                if (_sws == null) throw new InvalidOperationException("sws_getContext failed.");
                _swsKey = key;
            }

            var srcPtr = (byte*)bgra + (long)src.Y * stride + src.X * 4;
            var srcData = new[] { srcPtr };
            var srcStride = new[] { stride };
            var dstData = new byte*[4];
            var dstStride = new int[4];
            for (uint i = 0; i < 4; i++)
            {
                dstData[i] = _frame->data[i];
                dstStride[i] = _frame->linesize[i];
            }
            // Move the plane pointers to the target rectangle (even offsets, so chroma lines up).
            dstData[0] += (long)dst.Y * dstStride[0] + dst.X;
            if (_pixFmt == AVPixelFormat.AV_PIX_FMT_NV12)
            {
                dstData[1] += (long)(dst.Y / 2) * dstStride[1] + dst.X;
            }
            else
            {
                dstData[1] += (long)(dst.Y / 2) * dstStride[1] + dst.X / 2;
                dstData[2] += (long)(dst.Y / 2) * dstStride[2] + dst.X / 2;
            }
            ffmpeg.sws_scale(_sws, srcData, srcStride, 0, src.Height, dstData, dstStride);

            var pts = _frameIndex++;
            _frame->pts = pts;
            _frame->pict_type = forceKeyframe ? AVPictureType.AV_PICTURE_TYPE_I : AVPictureType.AV_PICTURE_TYPE_NONE;
            lock (_timestamps) _timestamps[pts] = timestamp90k;

            ret = ffmpeg.avcodec_send_frame(_ctx, _frame);
            if (ret < 0) throw new InvalidOperationException("avcodec_send_frame: " + FfmpegLoader.Error(ret));
            return Drain();
        }

        private List<EncodedPicture> Drain()
        {
            var result = new List<EncodedPicture>();
            while (true)
            {
                var ret = ffmpeg.avcodec_receive_packet(_ctx, _packet);
                if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF) break;
                if (ret < 0) throw new InvalidOperationException("avcodec_receive_packet: " + FfmpegLoader.Error(ret));

                var data = new byte[_packet->size];
                System.Runtime.InteropServices.Marshal.Copy((IntPtr)_packet->data, data, 0, data.Length);
                long ts;
                lock (_timestamps)
                {
                    if (!_timestamps.TryGetValue(_packet->pts, out ts)) ts = 0;
                    // Forget everything up to this picture; no B-frames, so output is in order.
                    var old = new List<long>();
                    foreach (var k in _timestamps.Keys) if (k <= _packet->pts) old.Add(k);
                    foreach (var k in old) _timestamps.Remove(k);
                }
                result.Add(new EncodedPicture { AnnexB = data, Timestamp90k = ts });
                ffmpeg.av_packet_unref(_packet);
            }
            return result;
        }

        private void FillBlack()
        {
            // Y = 16, U = V = 128 is black in limited-range YUV.
            int h = _height;
            for (int y = 0; y < h; y++)
                Fill(_frame->data[0] + (long)y * _frame->linesize[0], 16, _width);
            if (_pixFmt == AVPixelFormat.AV_PIX_FMT_NV12)
            {
                for (int y = 0; y < h / 2; y++)
                    Fill(_frame->data[1] + (long)y * _frame->linesize[1], 128, _width);
            }
            else
            {
                for (int y = 0; y < h / 2; y++)
                {
                    Fill(_frame->data[1] + (long)y * _frame->linesize[1], 128, _width / 2);
                    Fill(_frame->data[2] + (long)y * _frame->linesize[2], 128, _width / 2);
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "RtlFillMemory")]
        private static extern void FillMemory(IntPtr destination, UIntPtr length, byte fill);

        private static void Fill(byte* p, byte value, int count) => FillMemory((IntPtr)p, (UIntPtr)(uint)count, value);

        private void Close()
        {
            if (_sws != null) { ffmpeg.sws_freeContext(_sws); _sws = null; }
            if (_packet != null) { var p = _packet; ffmpeg.av_packet_free(&p); _packet = null; }
            if (_frame != null) { var f = _frame; ffmpeg.av_frame_free(&f); _frame = null; }
            if (_ctx != null) { var c = _ctx; ffmpeg.avcodec_free_context(&c); _ctx = null; }
        }

        public void Dispose() => Close();
    }
}
