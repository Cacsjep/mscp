using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using VideoOS.Platform;
using VideoOS.Platform.Login;

namespace ServerLogViewer.Victoria
{
    internal enum LogKind { System, Audit, Rule }

    internal sealed class FacetValue
    {
        public string Value;
        public long Hits;
        public override string ToString() => Hits > 0 ? $"{Value} ({Hits:N0})" : Value;
    }

    internal sealed class Facet
    {
        public string Field;
        public List<FacetValue> Values = new List<FacetValue>();
    }

    internal sealed class VictoriaLogsException : Exception
    {
        public HttpStatusCode Status { get; }
        public VictoriaLogsException(HttpStatusCode status, string message) : base(message) { Status = status; }
    }

    // Talks to VictoriaLogs through the management server's API Gateway:
    //   {scheme}://{mgmt}/API/logs/v1/{system|audit|rule}/select/logsql/...
    // Auth is the Management Client's own IDP bearer token. Every request is
    // audit-logged by the gateway ("User accessed logs"), so callers should keep
    // the request count per user action small and must not retry auth failures.
    internal sealed class VictoriaLogsClient
    {
        private static readonly HttpClient Http = CreateHttp();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private static HttpClient CreateHttp()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        }

        public static string PathFor(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Audit: return "audit";
                case LogKind.Rule: return "rule";
                default: return "system";
            }
        }

        // Max values returned per filter list.
        public const int FacetValueLimit = 200;

        public Uri ApiUri { get; }
        public Uri BaseUri { get; }

        public VictoriaLogsClient()
        {
            var ls = GetLoginSettings();
            var src = ls?.Uri ?? throw new InvalidOperationException("Not logged in to a management server.");
            ApiUri = new UriBuilder(src.Scheme, src.Host, src.Port, "/API/").Uri;
            BaseUri = new Uri(ApiUri, "logs/v1/");
        }

        // Server log settings (retention, log level, audit options) from the
        // management server REST API, proxied by the API Gateway. Not a log read,
        // so it does not create "User accessed logs" audit entries.
        public async Task<Dictionary<string, object>> GetSettingsAsync(CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, new Uri(ApiUri, "rest/v1/serverLogsSettings"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GetToken());
            using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new VictoriaLogsException(resp.StatusCode, resp.StatusCode == HttpStatusCode.Forbidden
                        ? "Your role does not have permission to read the server log settings (403)."
                        : $"Reading the server log settings failed ({(int)resp.StatusCode}): {body.Trim()}");
                var obj = Json.DeserializeObject(body);
                if (obj is object[] arr && arr.Length > 0) obj = arr[0];
                return obj as Dictionary<string, object> ?? new Dictionary<string, object>();
            }
        }

        private static LoginSettings GetLoginSettings()
            => LoginSettingsCache.GetLoginSettings(EnvironmentManager.Instance.MasterSite);

        // Logged-in user as DOMAIN\user (or the basic user name); null if not available.
        public static string CurrentUser()
        {
            try
            {
                var ls = GetLoginSettings();
                return !string.IsNullOrWhiteSpace(ls?.FullyQualifiedUserName) ? ls.FullyQualifiedUserName
                    : !string.IsNullOrWhiteSpace(ls?.UserName) ? ls.UserName : null;
            }
            catch { return null; }
        }

        // Management server as "Name (https://host)"; null if not available.
        public static string CurrentServer()
        {
            try
            {
                var ls = GetLoginSettings();
                var address = ls?.Uri?.GetLeftPart(UriPartial.Authority);
                if (string.IsNullOrWhiteSpace(ls?.Name)) return address;
                return address == null ? ls.Name : $"{ls.Name} ({address})";
            }
            catch { return null; }
        }

        private static string GetToken()
        {
            var ls = GetLoginSettings();
            var token = ls?.IdentityTokenCache?.Token;
            if (string.IsNullOrEmpty(token)) token = ls?.Token;
            if (string.IsNullOrEmpty(token))
                throw new InvalidOperationException("No login token is available for the current session.");
            return token;
        }

        // ---- endpoints -------------------------------------------------------

        // One page of `limit` rows in [start, end) after skipping `offset`: the newest
        // ones, or the oldest ones when oldestFirst is set. The rows inside one
        // response are not ordered; the caller sorts them by _time.
        public async Task<List<Dictionary<string, string>>> QueryAsync(LogKind kind, string query,
            DateTime startUtc, DateTime endUtc, string extraFilters, int limit, int offset, bool oldestFirst, CancellationToken ct)
        {
            Dictionary<string, string> args;
            if (oldestFirst)
            {
                // The limit/offset args always pick the newest rows (sort_direction needs
                // VictoriaLogs v1.54+), so oldest-first paging uses the sort pipe instead.
                args = TimeArgs(query + string.Format(CultureInfo.InvariantCulture,
                    " | sort by (_time) offset {0} limit {1}", offset, limit), startUtc, endUtc, extraFilters);
            }
            else
            {
                args = TimeArgs(query, startUtc, endUtc, extraFilters);
                args["limit"] = limit.ToString(CultureInfo.InvariantCulture);
                if (offset > 0) args["offset"] = offset.ToString(CultureInfo.InvariantCulture);
            }

            var rows = new List<Dictionary<string, string>>();
            await StreamLinesAsync(kind, "select/logsql/query", args, line => rows.Add(ParseRow(line)), ct).ConfigureAwait(false);
            return rows;
        }

        // Streams every matching row (no limit) to the callback, for export. Rows only
        // come in time order with a sort pipe, which the server has to do in memory:
        // sorted = false skips it for very large results.
        public Task StreamAllAsync(LogKind kind, string query, DateTime startUtc, DateTime endUtc,
            string extraFilters, bool sorted, bool oldestFirst, Action<Dictionary<string, string>> onRow, CancellationToken ct)
        {
            if (sorted) query += oldestFirst ? " | sort by (_time)" : " | sort by (_time desc)";
            var args = TimeArgs(query, startUtc, endUtc, extraFilters);
            return StreamLinesAsync(kind, "select/logsql/query", args, line => onRow(ParseRow(line)), ct);
        }

        public async Task<long> CountAsync(LogKind kind, string query, DateTime startUtc, DateTime endUtc,
            string extraFilters, CancellationToken ct)
        {
            var args = TimeArgs(query + " | stats count() as c", startUtc, endUtc, extraFilters);
            long count = 0;
            await StreamLinesAsync(kind, "select/logsql/query", args, line =>
            {
                var row = ParseRow(line);
                long.TryParse(Get(row, "c"), NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
            }, ct).ConfigureAwait(false);
            return count;
        }

        // Distinct values with hit counts per field, for the filter lists.
        public async Task<List<Facet>> FacetsAsync(LogKind kind, string query, DateTime startUtc, DateTime endUtc,
            CancellationToken ct)
        {
            var args = TimeArgs(query, startUtc, endUtc, null);
            args["limit"] = FacetValueLimit.ToString(CultureInfo.InvariantCulture);
            // Fields with more distinct values than this are left out entirely. Set high so
            // every field gets a filter dropdown; the dropdown's search covers the rest.
            args["max_values_per_field"] = "1000000";
            args["max_value_len"] = "300";
            args["keep_const_fields"] = "1";         // otherwise e.g. Level vanishes when all entries share it

            var body = await PostAsync(kind, "select/logsql/facets", args, ct).ConfigureAwait(false);
            var result = new List<Facet>();
            if (!(Json.DeserializeObject(body) is Dictionary<string, object> root)) return result;
            if (!(root.TryGetValue("facets", out var fo) && fo is object[] facets)) return result;

            foreach (var f in facets)
            {
                if (!(f is Dictionary<string, object> fd)) continue;
                var facet = new Facet { Field = Convert.ToString(fd.TryGetValue("field_name", out var n) ? n : "", CultureInfo.InvariantCulture) };
                if (fd.TryGetValue("values", out var vo) && vo is object[] values)
                {
                    foreach (var v in values)
                    {
                        if (!(v is Dictionary<string, object> vd)) continue;
                        facet.Values.Add(new FacetValue
                        {
                            Value = Convert.ToString(vd.TryGetValue("field_value", out var fv) ? fv : "", CultureInfo.InvariantCulture),
                            Hits = vd.TryGetValue("hits", out var h) ? Convert.ToInt64(h, CultureInfo.InvariantCulture) : 0
                        });
                    }
                }
                result.Add(facet);
            }
            return result;
        }

        // Values of one field (with hit counts) among the entries matching `query`.
        // Used by the filter dropdown's search when a field has more values than the
        // filter list holds.
        public async Task<List<FacetValue>> FieldValuesAsync(LogKind kind, string query, string field,
            DateTime startUtc, DateTime endUtc, CancellationToken ct)
        {
            var args = TimeArgs(query, startUtc, endUtc, null);
            args["field"] = field;
            args["limit"] = FacetValueLimit.ToString(CultureInfo.InvariantCulture);

            var body = await PostAsync(kind, "select/logsql/field_values", args, ct).ConfigureAwait(false);
            var result = new List<FacetValue>();
            if (Json.DeserializeObject(body) is Dictionary<string, object> root
                && root.TryGetValue("values", out var vo) && vo is object[] values)
            {
                foreach (var v in values)
                {
                    if (!(v is Dictionary<string, object> vd)) continue;
                    result.Add(new FacetValue
                    {
                        Value = Convert.ToString(vd.TryGetValue("value", out var fv) ? fv : "", CultureInfo.InvariantCulture),
                        Hits = vd.TryGetValue("hits", out var h) ? Convert.ToInt64(h, CultureInfo.InvariantCulture) : 0
                    });
                }
            }
            result.Sort((a, b) => b.Hits.CompareTo(a.Hits));
            return result;
        }

        // ---- plumbing --------------------------------------------------------

        private static Dictionary<string, string> TimeArgs(string query, DateTime startUtc, DateTime endUtc, string extraFilters)
        {
            var args = new Dictionary<string, string>
            {
                ["query"] = query,
                ["start"] = LogsQl.Rfc3339(startUtc),
                ["end"] = LogsQl.Rfc3339(endUtc),
            };
            if (!string.IsNullOrEmpty(extraFilters)) args["extra_filters"] = extraFilters;
            return args;
        }

        private async Task<HttpResponseMessage> SendAsync(LogKind kind, string endpoint,
            Dictionary<string, string> args, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, PathFor(kind) + "/" + endpoint))
            {
                Content = new FormUrlEncodedContent(args)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GetToken());

            var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode) return resp;

            string body;
            try { body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false); } catch { body = ""; }
            var status = resp.StatusCode;
            resp.Dispose();
            throw new VictoriaLogsException(status, DescribeError(kind, status, body));
        }

        private async Task<string> PostAsync(LogKind kind, string endpoint, Dictionary<string, string> args, CancellationToken ct)
        {
            using (var resp = await SendAsync(kind, endpoint, args, ct).ConfigureAwait(false))
                return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        private async Task StreamLinesAsync(LogKind kind, string endpoint, Dictionary<string, string> args,
            Action<string> onLine, CancellationToken ct)
        {
            using (var resp = await SendAsync(kind, endpoint, args, ct).ConfigureAwait(false))
            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (ct.Register(() => { try { stream.Dispose(); } catch { } }))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                {
                    ct.ThrowIfCancellationRequested();
                    if (line.Length > 0) onLine(line);
                }
            }
        }

        private static Dictionary<string, string> ParseRow(string line)
        {
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            if (Json.DeserializeObject(line) is Dictionary<string, object> obj)
                foreach (var kv in obj)
                    row[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? "";
            return row;
        }

        public static string Get(Dictionary<string, string> row, string field)
            => row != null && row.TryGetValue(field, out var v) ? v : "";

        private static string DescribeError(LogKind kind, HttpStatusCode status, string body)
        {
            var name = PathFor(kind);
            switch (status)
            {
                case HttpStatusCode.Unauthorized:
                    return "The API Gateway rejected the login token (401). Try logging in to the Management Client again.";
                case HttpStatusCode.Forbidden:
                    return $"Your role does not have permission to view {name} logs (403).";
                case HttpStatusCode.NotFound:
                    return "The log route was not found on the API Gateway (404). This viewer needs XProtect 2026 R1 or newer with the API Gateway installed on the management server.";
                case HttpStatusCode.BadGateway:
                case HttpStatusCode.ServiceUnavailable:
                case HttpStatusCode.GatewayTimeout:
                    return $"The {name} log service is not reachable behind the API Gateway ({(int)status}). Check the VictoriaLogs services on the management server.";
                default:
                    body = (body ?? "").Trim();
                    if (body.Length > 500) body = body.Substring(0, 500) + "...";
                    return $"Log query failed ({(int)status}): {body}";
            }
        }
    }
}
