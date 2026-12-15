using System;
using System.Collections.Generic;
using System.Globalization;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>One encoded picture: its NAL units (without start codes) and when it was captured.</summary>
    public sealed class AccessUnit
    {
        public IReadOnlyList<byte[]> Nals { get; }
        /// <summary>Capture time in 90 kHz units, from any fixed starting point.</summary>
        public long Timestamp90k { get; }
        public bool IsKeyframe { get; }

        public AccessUnit(IReadOnlyList<byte[]> nals, long timestamp90k)
        {
            Nals = nals;
            Timestamp90k = timestamp90k;
            foreach (var n in nals)
                if (n.Length > 0 && H264.NalType(n) == H264.NalIdr) IsKeyframe = true;
        }
    }

    public static class H264
    {
        public const int NalIdr = 5;
        public const int NalSei = 6;
        public const int NalSps = 7;
        public const int NalPps = 8;
        public const int NalAud = 9;

        public static int NalType(byte[] nal) => nal[0] & 0x1F;

        /// <summary>Splits an Annex B byte stream (00 00 01 / 00 00 00 01 start codes) into NAL units.</summary>
        public static List<byte[]> SplitAnnexB(byte[] data, int offset = 0, int count = -1)
        {
            if (count < 0) count = data.Length - offset;
            int end = offset + count;
            var nals = new List<byte[]>();
            int nalStart = -1;
            int i = offset;
            while (i + 2 < end)
            {
                if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
                {
                    if (nalStart >= 0) Add(nals, data, nalStart, TrimZeros(data, nalStart, i));
                    i += 3;
                    nalStart = i;
                    continue;
                }
                i++;
            }
            if (nalStart >= 0) Add(nals, data, nalStart, end);
            else if (count > 0) Add(nals, data, offset, end); // no start code: one bare NAL
            return nals;
        }

        // Zero bytes before a start code belong to the next start code (00 00 00 01), not to the NAL.
        private static int TrimZeros(byte[] data, int start, int end)
        {
            while (end > start && data[end - 1] == 0) end--;
            return end;
        }

        private static void Add(List<byte[]> nals, byte[] data, int start, int end)
        {
            if (end <= start) return;
            var nal = new byte[end - start];
            Buffer.BlockCopy(data, start, nal, 0, nal.Length);
            nals.Add(nal);
        }

        /// <summary>profile-level-id for SDP: profile_idc, constraint flags and level_idc from the SPS, as hex.</summary>
        public static string ProfileLevelId(byte[] sps)
        {
            if (sps == null || sps.Length < 4) return "42e01f";
            return sps[1].ToString("x2", CultureInfo.InvariantCulture)
                   + sps[2].ToString("x2", CultureInfo.InvariantCulture)
                   + sps[3].ToString("x2", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Packs H.264 access units into RTP packets (RFC 6184, packetization-mode=1):
    /// a NAL unit that fits goes into one packet, a larger one is split into FU-A fragments.
    /// The marker bit is set on the last packet of each access unit.
    /// </summary>
    public sealed class RtpH264Packetizer
    {
        public const int PayloadType = 96;
        public const int DefaultMaxPayload = 1400;

        private readonly int _maxPayload;
        private readonly long _timestampBase;

        public uint Ssrc { get; }
        public ushort NextSequence { get; private set; }
        public uint PacketCount { get; private set; }
        public uint OctetCount { get; private set; }
        public uint LastRtpTimestamp { get; private set; }

        public RtpH264Packetizer(uint ssrc, ushort firstSequence, uint timestampBase, int maxPayload = DefaultMaxPayload)
        {
            Ssrc = ssrc;
            NextSequence = firstSequence;
            _timestampBase = timestampBase;
            _maxPayload = maxPayload;
            LastRtpTimestamp = timestampBase;
        }

        public uint RtpTimestamp(long timestamp90k) => unchecked((uint)(_timestampBase + timestamp90k));

        public List<byte[]> Packetize(AccessUnit au)
        {
            var packets = new List<byte[]>();
            var ts = RtpTimestamp(au.Timestamp90k);
            LastRtpTimestamp = ts;
            for (int n = 0; n < au.Nals.Count; n++)
            {
                var nal = au.Nals[n];
                if (nal.Length == 0) continue;
                bool lastNal = n == au.Nals.Count - 1;

                if (nal.Length <= _maxPayload)
                {
                    var p = Header(ts, lastNal, nal.Length);
                    Buffer.BlockCopy(nal, 0, p, 12, nal.Length);
                    packets.Add(Count(p));
                    continue;
                }

                byte indicator = (byte)((nal[0] & 0xE0) | 28);
                byte type = (byte)(nal[0] & 0x1F);
                int offset = 1; // the NAL header is carried in the FU indicator and FU header
                int chunk = _maxPayload - 2;
                while (offset < nal.Length)
                {
                    int len = Math.Min(chunk, nal.Length - offset);
                    bool first = offset == 1;
                    bool last = offset + len == nal.Length;
                    var p = Header(ts, lastNal && last, len + 2);
                    p[12] = indicator;
                    p[13] = (byte)((first ? 0x80 : 0) | (last ? 0x40 : 0) | type);
                    Buffer.BlockCopy(nal, offset, p, 14, len);
                    packets.Add(Count(p));
                    offset += len;
                }
            }
            return packets;
        }

        private byte[] Header(uint ts, bool marker, int payloadLength)
        {
            var p = new byte[12 + payloadLength];
            p[0] = 0x80; // version 2
            p[1] = (byte)((marker ? 0x80 : 0) | PayloadType);
            var seq = NextSequence;
            NextSequence = unchecked((ushort)(seq + 1));
            p[2] = (byte)(seq >> 8);
            p[3] = (byte)seq;
            p[4] = (byte)(ts >> 24);
            p[5] = (byte)(ts >> 16);
            p[6] = (byte)(ts >> 8);
            p[7] = (byte)ts;
            p[8] = (byte)(Ssrc >> 24);
            p[9] = (byte)(Ssrc >> 16);
            p[10] = (byte)(Ssrc >> 8);
            p[11] = (byte)Ssrc;
            return p;
        }

        private byte[] Count(byte[] p)
        {
            PacketCount++;
            OctetCount += (uint)(p.Length - 12);
            return p;
        }

        /// <summary>An RTCP sender report (RFC 3550) for this stream.</summary>
        public byte[] SenderReport(DateTime utcNow, uint rtpTimestamp)
        {
            var p = new byte[28];
            p[0] = 0x80;
            p[1] = 200; // SR
            p[2] = 0;
            p[3] = 6; // length in 32-bit words minus one
            WriteUInt32(p, 4, Ssrc);
            var ntp = utcNow - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var seconds = (ulong)ntp.TotalSeconds;
            var fraction = (ulong)((ntp.Ticks % TimeSpan.TicksPerSecond) * 4294967296.0 / TimeSpan.TicksPerSecond);
            WriteUInt32(p, 8, (uint)seconds);
            WriteUInt32(p, 12, (uint)fraction);
            WriteUInt32(p, 16, rtpTimestamp);
            WriteUInt32(p, 20, PacketCount);
            WriteUInt32(p, 24, OctetCount);
            return p;
        }

        private static void WriteUInt32(byte[] p, int o, uint v)
        {
            p[o] = (byte)(v >> 24);
            p[o + 1] = (byte)(v >> 16);
            p[o + 2] = (byte)(v >> 8);
            p[o + 3] = (byte)v;
        }
    }

    public static class Sdp
    {
        /// <summary>The session description for the one H.264 track; sps/pps may be null.</summary>
        public static string Build(string serverAddress, ulong sessionId, byte[] sps, byte[] pps, string name = "SmartClientToRTSP")
        {
            var fmtp = "packetization-mode=1;profile-level-id=" + H264.ProfileLevelId(sps);
            if (sps != null && pps != null)
                fmtp += ";sprop-parameter-sets=" + Convert.ToBase64String(sps) + "," + Convert.ToBase64String(pps);
            var ipVersion = serverAddress.Contains(":") ? "IP6" : "IP4";
            return "v=0\r\n"
                   + $"o=- {sessionId} 1 IN {ipVersion} {serverAddress}\r\n"
                   + $"s={name}\r\n"
                   + $"c=IN {ipVersion} {(ipVersion == "IP6" ? "::" : "0.0.0.0")}\r\n"
                   + "t=0 0\r\n"
                   + "a=control:*\r\n"
                   + "a=range:npt=0-\r\n"
                   + $"m=video 0 RTP/AVP {RtpH264Packetizer.PayloadType}\r\n"
                   + $"a=rtpmap:{RtpH264Packetizer.PayloadType} H264/90000\r\n"
                   + $"a=fmtp:{RtpH264Packetizer.PayloadType} {fmtp}\r\n"
                   + "a=control:trackID=0\r\n";
        }
    }
}
