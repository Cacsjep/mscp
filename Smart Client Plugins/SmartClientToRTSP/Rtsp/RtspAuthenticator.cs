using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SmartClientToRTSP.Rtsp
{
    /// <summary>
    /// Classic RTSP authentication: Digest (RFC 2617, MD5, with or without qop=auth) and Basic.
    /// A username and a password are always required. Nonces are stateless: a timestamp signed
    /// with a per-server secret, valid for <see cref="NonceLifetime"/>.
    /// </summary>
    public sealed class RtspAuthenticator
    {
        public static readonly TimeSpan NonceLifetime = TimeSpan.FromMinutes(10);

        private readonly string _username;
        private readonly string _password;
        private readonly byte[] _secret = new byte[32];
        private readonly Func<DateTime> _clock;

        public string Realm { get; }
        public bool AllowBasic { get; }
        public bool AllowDigest { get; }

        public RtspAuthenticator(string username, string password, string realm = "SmartClientToRTSP",
            bool allowBasic = true, bool allowDigest = true, Func<DateTime> clock = null)
        {
            if (string.IsNullOrEmpty(username)) throw new ArgumentException("A username is required.", nameof(username));
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("A password is required.", nameof(password));
            if (!allowBasic && !allowDigest) throw new ArgumentException("At least one of Basic and Digest must be allowed.");
            _username = username;
            _password = password;
            Realm = realm;
            AllowBasic = allowBasic;
            AllowDigest = allowDigest;
            _clock = clock ?? (() => DateTime.UtcNow);
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(_secret);
        }

        public enum Result { Ok, Missing, Failed, StaleNonce }

        /// <summary>Checks the Authorization header of a request.</summary>
        public Result Check(string method, string authorization)
        {
            if (string.IsNullOrWhiteSpace(authorization)) return Result.Missing;
            authorization = authorization.Trim();

            if (AllowBasic && authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                string decoded;
                try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization.Substring(6).Trim())); }
                catch (FormatException) { return Result.Failed; }
                var colon = decoded.IndexOf(':');
                if (colon < 0) return Result.Failed;
                var ok = FixedTimeEquals(decoded.Substring(0, colon), _username)
                         & FixedTimeEquals(decoded.Substring(colon + 1), _password);
                return ok ? Result.Ok : Result.Failed;
            }

            if (AllowDigest && authorization.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase))
            {
                var p = ParseParams(authorization.Substring(7));
                if (!p.TryGetValue("username", out var user) || !p.TryGetValue("realm", out var realm) ||
                    !p.TryGetValue("nonce", out var nonce) || !p.TryGetValue("uri", out var uri) ||
                    !p.TryGetValue("response", out var response))
                    return Result.Failed;
                if (!FixedTimeEquals(user, _username) || realm != Realm) return Result.Failed;

                var nonceState = CheckNonce(nonce);
                if (nonceState == Result.Failed) return Result.Failed;

                var expected = DigestResponse(_username, Realm, _password, method, uri, nonce,
                    p.TryGetValue("qop", out var qop) ? qop : null,
                    p.TryGetValue("nc", out var nc) ? nc : null,
                    p.TryGetValue("cnonce", out var cnonce) ? cnonce : null);
                if (!FixedTimeEquals(expected, response.ToLowerInvariant())) return Result.Failed;
                // Right password with an old nonce: the client retries with the new one silently.
                return nonceState;
            }

            return Result.Failed;
        }

        /// <summary>The WWW-Authenticate header values for a 401 response, Digest first.</summary>
        public IEnumerable<string> Challenges(bool stale = false)
        {
            if (AllowDigest)
                yield return $"Digest realm=\"{Realm}\", nonce=\"{NewNonce()}\", algorithm=MD5" + (stale ? ", stale=TRUE" : "");
            if (AllowBasic)
                yield return $"Basic realm=\"{Realm}\"";
        }

        public string NewNonce()
        {
            var ticks = _clock().Ticks.ToString("x16", CultureInfo.InvariantCulture);
            return ticks + Sign(ticks);
        }

        private Result CheckNonce(string nonce)
        {
            if (nonce == null || nonce.Length != 16 + 32) return Result.Failed;
            var ticksHex = nonce.Substring(0, 16);
            if (!FixedTimeEquals(nonce.Substring(16), Sign(ticksHex))) return Result.Failed;
            if (!long.TryParse(ticksHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ticks)) return Result.Failed;
            var age = _clock() - new DateTime(ticks, DateTimeKind.Utc);
            if (age < TimeSpan.FromMinutes(-1)) return Result.Failed; // from the future
            return age > NonceLifetime ? Result.StaleNonce : Result.Ok;
        }

        private string Sign(string value)
        {
            using (var h = new HMACSHA256(_secret))
                return Hex(h.ComputeHash(Encoding.ASCII.GetBytes(value))).Substring(0, 32);
        }

        /// <summary>RFC 2617 request-digest. Without qop: MD5(HA1:nonce:HA2).</summary>
        public static string DigestResponse(string user, string realm, string password, string method, string uri,
            string nonce, string qop = null, string nc = null, string cnonce = null)
        {
            var ha1 = Md5Hex($"{user}:{realm}:{password}");
            var ha2 = Md5Hex($"{method}:{uri}");
            return string.IsNullOrEmpty(qop)
                ? Md5Hex($"{ha1}:{nonce}:{ha2}")
                : Md5Hex($"{ha1}:{nonce}:{nc}:{cnonce}:{qop}:{ha2}");
        }

        /// <summary>Parses key=value and key="value" pairs separated by commas.</summary>
        public static Dictionary<string, string> ParseParams(string s)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < s.Length)
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == ',' || s[i] == '\t')) i++;
                int eq = s.IndexOf('=', i);
                if (eq < 0) break;
                var key = s.Substring(i, eq - i).Trim();
                i = eq + 1;
                string value;
                if (i < s.Length && s[i] == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < s.Length && s[i] != '"')
                    {
                        if (s[i] == '\\' && i + 1 < s.Length) i++;
                        sb.Append(s[i++]);
                    }
                    i++; // closing quote
                    value = sb.ToString();
                }
                else
                {
                    int end = s.IndexOf(',', i);
                    if (end < 0) end = s.Length;
                    value = s.Substring(i, end - i).Trim();
                    i = end;
                }
                if (key.Length > 0) result[key] = value;
            }
            return result;
        }

        private static string Md5Hex(string s)
        {
            using (var md5 = MD5.Create())
                return Hex(md5.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        private static string Hex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            var x = Encoding.UTF8.GetBytes(a ?? "");
            var y = Encoding.UTF8.GetBytes(b ?? "");
            int diff = x.Length ^ y.Length;
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
                diff |= (i < x.Length ? x[i] : 0) ^ (i < y.Length ? y[i] : 0);
            return diff == 0;
        }
    }
}
