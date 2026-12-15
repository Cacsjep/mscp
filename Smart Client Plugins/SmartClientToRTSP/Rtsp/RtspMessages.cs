using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>An RTSP request as read from a client connection.</summary>
    public sealed class RtspRequest
    {
        public string Method { get; set; } = "";
        public string Uri { get; set; } = "";
        public string Version { get; set; } = "";
        public Dictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public byte[] Body { get; set; } = new byte[0];

        public string Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

        public string CSeq => Header("CSeq") ?? "0";

        /// <summary>The path of the request URI without a leading or trailing slash, e.g. "stream/trackID=0".</summary>
        public string Path
        {
            get
            {
                var u = Uri ?? "";
                if (u == "*") return "";
                var schemeEnd = u.IndexOf("://", StringComparison.Ordinal);
                if (schemeEnd >= 0)
                {
                    var pathStart = u.IndexOf('/', schemeEnd + 3);
                    u = pathStart < 0 ? "" : u.Substring(pathStart);
                }
                var q = u.IndexOf('?');
                if (q >= 0) u = u.Substring(0, q);
                return u.Trim('/');
            }
        }
    }

    /// <summary>An RTSP response; headers keep their insertion order.</summary>
    public sealed class RtspResponse
    {
        public int Status { get; }
        public string Reason { get; }
        public List<KeyValuePair<string, string>> Headers { get; } = new List<KeyValuePair<string, string>>();
        public byte[] Body { get; private set; } = new byte[0];

        public RtspResponse(int status, string reason)
        {
            Status = status;
            Reason = reason;
        }

        public RtspResponse Add(string name, string value)
        {
            Headers.Add(new KeyValuePair<string, string>(name, value));
            return this;
        }

        public RtspResponse WithBody(string contentType, string body)
        {
            Body = Encoding.UTF8.GetBytes(body);
            return Add("Content-Type", contentType);
        }

        public byte[] Serialize(string cseq)
        {
            var sb = new StringBuilder();
            sb.Append("RTSP/1.0 ").Append(Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Reason).Append("\r\n");
            sb.Append("CSeq: ").Append(cseq).Append("\r\n");
            foreach (var h in Headers)
                sb.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            if (Body.Length > 0)
                sb.Append("Content-Length: ").Append(Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("\r\n");
            var head = Encoding.UTF8.GetBytes(sb.ToString());
            if (Body.Length == 0) return head;
            var all = new byte[head.Length + Body.Length];
            Buffer.BlockCopy(head, 0, all, 0, head.Length);
            Buffer.BlockCopy(Body, 0, all, head.Length, Body.Length);
            return all;
        }
    }

    /// <summary>Thrown when a client sends something that is not RTSP; the connection is closed.</summary>
    public sealed class RtspProtocolException : Exception
    {
        public RtspProtocolException(string message) : base(message) { }
    }

    /// <summary>
    /// Reads RTSP requests from a stream. Interleaved binary frames ('$', channel, length, data),
    /// which clients send for RTCP over TCP, are reported through <see cref="InterleavedFrame"/> and skipped.
    /// </summary>
    public sealed class RtspReader
    {
        public const int MaxHeaderBytes = 16 * 1024;
        public const int MaxBodyBytes = 64 * 1024;

        private readonly Stream _stream;
        private readonly byte[] _buf = new byte[8192];
        private int _start;
        private int _end;

        /// <summary>Called with the channel of each interleaved frame the client sends.</summary>
        public Action<int> InterleavedFrame { get; set; }

        public RtspReader(Stream stream)
        {
            _stream = stream;
        }

        /// <summary>Returns the next request, or null when the client closed the connection.</summary>
        public RtspRequest ReadRequest()
        {
            while (true)
            {
                if (!Fill(1)) return null;
                if (_buf[_start] == (byte)'$')
                {
                    if (!Fill(4)) return null;
                    int channel = _buf[_start + 1];
                    int len = (_buf[_start + 2] << 8) | _buf[_start + 3];
                    _start += 4;
                    Skip(len);
                    InterleavedFrame?.Invoke(channel);
                    continue;
                }
                if (_buf[_start] == (byte)'\r' || _buf[_start] == (byte)'\n')
                {
                    _start++; // stray line ends between messages
                    continue;
                }
                return ReadMessage();
            }
        }

        private RtspRequest ReadMessage()
        {
            var lines = new List<string>();
            int total = 0;
            while (true)
            {
                var line = ReadLine(ref total);
                if (line == null) return null;
                if (line.Length == 0) break;
                lines.Add(line);
            }

            var parts = lines[0].Split(' ');
            if (parts.Length != 3 || !parts[2].StartsWith("RTSP/", StringComparison.Ordinal))
                throw new RtspProtocolException("Not an RTSP request line");

            var req = new RtspRequest { Method = parts[0].ToUpperInvariant(), Uri = parts[1], Version = parts[2] };
            for (int i = 1; i < lines.Count; i++)
            {
                var colon = lines[i].IndexOf(':');
                if (colon <= 0) throw new RtspProtocolException("Bad header line");
                var name = lines[i].Substring(0, colon).Trim();
                var value = lines[i].Substring(colon + 1).Trim();
                req.Headers[name] = value;
            }

            var cl = req.Header("Content-Length");
            if (cl != null)
            {
                if (!int.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out var len) || len > MaxBodyBytes)
                    throw new RtspProtocolException("Bad Content-Length");
                req.Body = ReadBytes(len);
                if (req.Body == null) return null;
            }
            return req;
        }

        private string ReadLine(ref int total)
        {
            var sb = new StringBuilder();
            while (true)
            {
                if (!Fill(1)) return null;
                var b = _buf[_start++];
                if (++total > MaxHeaderBytes) throw new RtspProtocolException("Header too large");
                if (b == (byte)'\n')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--;
                    return sb.ToString();
                }
                sb.Append((char)b);
            }
        }

        private byte[] ReadBytes(int len)
        {
            var result = new byte[len];
            int got = 0;
            while (got < len)
            {
                if (!Fill(1)) return null;
                var n = Math.Min(len - got, _end - _start);
                Buffer.BlockCopy(_buf, _start, result, got, n);
                _start += n;
                got += n;
            }
            return result;
        }

        private void Skip(int len)
        {
            while (len > 0)
            {
                if (!Fill(1)) return;
                var n = Math.Min(len, _end - _start);
                _start += n;
                len -= n;
            }
        }

        /// <summary>Ensures at least <paramref name="count"/> bytes are buffered; false at end of stream.</summary>
        private bool Fill(int count)
        {
            while (_end - _start < count)
            {
                if (_start > 0)
                {
                    Buffer.BlockCopy(_buf, _start, _buf, 0, _end - _start);
                    _end -= _start;
                    _start = 0;
                }
                var n = _stream.Read(_buf, _end, _buf.Length - _end);
                if (n <= 0) return false;
                _end += n;
            }
            return true;
        }
    }
}
