using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace SmartClientToRTSP.Media
{
    /// <summary>
    /// Points FFmpeg.AutoGen at our renamed FFmpeg DLLs in x64\. They have private names because the
    /// Smart Client and other plugins may load their own FFmpeg, see PrivateFFmpeg.targets.
    /// </summary>
    public static class FfmpegLoader
    {
        // Same value as FFmpegPrivateId in SmartClientToRTSP.csproj.
        public const int PrivateId = 2;

        private static bool _done;

        public static void Setup()
        {
            if (_done) return;
            var asm = typeof(FfmpegLoader).Assembly;
            var dir = Path.Combine(Path.GetDirectoryName(asm.Location), "x64");
            // A shadow-copied assembly (test runners) runs from a temp folder: use where it came from.
            if (!Directory.Exists(dir))
                dir = Path.Combine(Path.GetDirectoryName(new System.Uri(asm.CodeBase).LocalPath), "x64");
            ffmpeg.RootPath = dir;
            var versions = ffmpeg.LibraryVersionMap;
            versions["avcodec"] = 90 + PrivateId;
            versions["avformat"] = 90 + PrivateId;
            versions["avutil"] = 90 + PrivateId;
            versions["swresample"] = PrivateId;
            versions["swscale"] = PrivateId;
            _done = true;
        }

        public static unsafe string Error(int error)
        {
            const int size = 1024;
            var buf = stackalloc byte[size];
            ffmpeg.av_strerror(error, buf, (ulong)size);
            return Marshal.PtrToStringAnsi((System.IntPtr)buf);
        }
    }
}
