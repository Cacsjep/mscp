using System;
using System.Globalization;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>The parts of a SETUP Transport header that we support: unicast RTP over UDP or over the RTSP TCP connection.</summary>
    public sealed class RtspTransport
    {
        public bool Tcp { get; private set; }
        public int ClientRtpPort { get; private set; }
        public int ClientRtcpPort { get; private set; }
        public int RtpChannel { get; private set; }
        public int RtcpChannel { get; private set; }

        /// <summary>
        /// Picks the first transport in the header we can serve. Returns null when none is supported
        /// (multicast, RTP/SAVP, missing ports). A "destination" parameter is ignored on purpose: UDP is
        /// only ever sent to the address of the RTSP connection, so the server can't be used to flood others.
        /// </summary>
        public static RtspTransport Parse(string header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            foreach (var spec in header.Split(','))
            {
                var t = ParseOne(spec.Trim());
                if (t != null) return t;
            }
            return null;
        }

        private static RtspTransport ParseOne(string spec)
        {
            var parts = spec.Split(';');
            var protocol = parts[0].Trim().ToUpperInvariant();
            bool tcp;
            if (protocol == "RTP/AVP" || protocol == "RTP/AVP/UDP") tcp = false;
            else if (protocol == "RTP/AVP/TCP") tcp = true;
            else return null;

            var t = new RtspTransport { Tcp = tcp, RtpChannel = 0, RtcpChannel = 1 };
            bool havePorts = false;
            for (int i = 1; i < parts.Length; i++)
            {
                var p = parts[i].Trim();
                if (p.Equals("multicast", StringComparison.OrdinalIgnoreCase)) return null;
                var eq = p.IndexOf('=');
                if (eq < 0) continue;
                var key = p.Substring(0, eq).Trim().ToLowerInvariant();
                var value = p.Substring(eq + 1).Trim();
                if (key == "client_port" && TryRange(value, 1, 65535, out var a, out var b))
                {
                    t.ClientRtpPort = a;
                    t.ClientRtcpPort = b;
                    havePorts = true;
                }
                else if (key == "interleaved" && TryRange(value, 0, 255, out var c, out var d))
                {
                    t.RtpChannel = c;
                    t.RtcpChannel = d;
                }
            }
            if (!tcp && !havePorts) return null;
            return t;
        }

        private static bool TryRange(string value, int min, int max, out int first, out int second)
        {
            first = second = 0;
            var dash = value.IndexOf('-');
            var a = dash < 0 ? value : value.Substring(0, dash);
            if (!int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out first)) return false;
            if (dash < 0) second = first + 1;
            else if (!int.TryParse(value.Substring(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out second)) return false;
            return first >= min && first <= max && second >= min && second <= max;
        }

        public string Reply(uint ssrc, int serverRtpPort, int serverRtcpPort)
        {
            var s = ssrc.ToString("X8", CultureInfo.InvariantCulture);
            return Tcp
                ? $"RTP/AVP/TCP;unicast;interleaved={RtpChannel}-{RtcpChannel};ssrc={s}"
                : $"RTP/AVP;unicast;client_port={ClientRtpPort}-{ClientRtcpPort};server_port={serverRtpPort}-{serverRtcpPort};ssrc={s}";
        }
    }
}
