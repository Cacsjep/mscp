using System;

namespace SmartClientToRTSP.Core
{
    public enum OutputResolution { FullHd, Uhd4K }

    public enum StreamQuality { Low, Medium, High }

    /// <summary>How the selection is fitted into the fixed output picture.</summary>
    public enum FitMode
    {
        /// <summary>Keep the shape, fill the rest with black.</summary>
        BlackBars,
        /// <summary>Fill the picture; distorted when the shapes differ.</summary>
        Stretch,
        /// <summary>Fill the picture without distortion; the edges of the selection are cut off.</summary>
        CropToFill,
    }

    public struct IntRect : IEquatable<IntRect>
    {
        public int X, Y, Width, Height;

        public IntRect(int x, int y, int width, int height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public int Right => X + Width;
        public int Bottom => Y + Height;
        public long Area => (long)Width * Height;
        public bool IsEmpty => Width <= 0 || Height <= 0;

        public IntRect Intersect(IntRect o)
        {
            int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
            int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
            return r <= x || b <= y ? new IntRect(x, y, 0, 0) : new IntRect(x, y, r - x, b - y);
        }

        public bool Equals(IntRect o) => X == o.X && Y == o.Y && Width == o.Width && Height == o.Height;
        public override bool Equals(object obj) => obj is IntRect r && Equals(r);
        public override int GetHashCode() => ((X * 397 ^ Y) * 397 ^ Width) * 397 ^ Height;
        public override string ToString() => $"{X},{Y} {Width}x{Height}";
    }

    public static class StreamProfile
    {
        public const int MaxFps = 30;
        public const int DefaultFps = 15;

        public static (int width, int height) Size(OutputResolution r)
            => r == OutputResolution.Uhd4K ? (3840, 2160) : (1920, 1080);

        /// <summary>Constant bitrate in kbit/s: Low 3/8, Medium 6/15, High 10/25 Mbit/s (Full HD/4K).</summary>
        public static int BitrateKbps(OutputResolution r, StreamQuality q)
        {
            bool uhd = r == OutputResolution.Uhd4K;
            switch (q)
            {
                case StreamQuality.Low: return uhd ? 8000 : 3000;
                case StreamQuality.High: return uhd ? 25000 : 10000;
                default: return uhd ? 15000 : 6000;
            }
        }

        public static int ClampFps(int fps) => Math.Max(1, Math.Min(MaxFps, fps));

        /// <summary>
        /// Where the source goes in the output: the part of the source to read and the part of the
        /// output to fill. Output coordinates are even, as 4:2:0 chroma needs.
        /// </summary>
        public static (IntRect source, IntRect target) Fit(int srcW, int srcH, int dstW, int dstH, FitMode mode)
        {
            var full = new IntRect(0, 0, dstW, dstH);
            var src = new IntRect(0, 0, srcW, srcH);
            if (srcW <= 0 || srcH <= 0 || mode == FitMode.Stretch) return (src, full);

            double srcAspect = (double)srcW / srcH;
            double dstAspect = (double)dstW / dstH;

            if (mode == FitMode.BlackBars)
            {
                int w = dstW, h = dstH;
                if (srcAspect > dstAspect) h = Even(dstW / srcAspect);
                else w = Even(dstH * srcAspect);
                w = Math.Max(2, Math.Min(dstW, w));
                h = Math.Max(2, Math.Min(dstH, h));
                return (src, new IntRect(Even((dstW - w) / 2.0), Even((dstH - h) / 2.0), w, h));
            }

            // Crop to fill: read the centre part of the source that has the output's shape.
            int cw = srcW, ch = srcH;
            if (srcAspect > dstAspect) cw = Math.Max(1, (int)Math.Round(srcH * dstAspect));
            else ch = Math.Max(1, (int)Math.Round(srcW / dstAspect));
            return (new IntRect((srcW - cw) / 2, (srcH - ch) / 2, cw, ch), full);
        }

        private static int Even(double v) => (int)Math.Round(v / 2) * 2;
    }
}
