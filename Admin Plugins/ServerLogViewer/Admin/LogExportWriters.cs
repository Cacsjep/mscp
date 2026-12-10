using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;

namespace ServerLogViewer.Admin
{
    // What an export file describes, for the HTML report header.
    internal sealed class ExportInfo
    {
        public string Title;            // e.g. "System logs"
        public DateTime StartUtc, EndUtc;
        public string Search;           // free text, may be empty
        public IDictionary<string, HashSet<string>> Filters;
        public List<string> Columns;    // field names, in grid order
        public string User, Server, Computer; // who exported, from where; null = unknown
    }

    internal interface ILogExportWriter : IDisposable
    {
        void WriteRow(LogRow row);
        void Finish(long count, bool cancelled);
    }

    internal static class LogExportWriters
    {
        public static ILogExportWriter Create(string path, ExportInfo info)
        {
            var ext = Path.GetExtension(path) ?? "";
            var w = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
            if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase))
                return new HtmlWriter(w, info);
            return new CsvWriter(w, info);
        }

        internal static string ColumnTitle(string field)
            => LogFields.Label(field);

        internal static string Cell(LogRow row, string field)
            => field == LogFields.Time ? FormatTime(row.TimeUtc, TimeZoneInfo.Local, true) : row.Display(field);

        // Local time with the UTC offset valid at that moment, so a file stays
        // unambiguous in other time zones and around the daylight saving change.
        internal static string FormatTime(DateTime utc, TimeZoneInfo zone, bool milliseconds)
        {
            if (utc == DateTime.MinValue) return "";
            var t = TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone);
            return t.ToString(milliseconds ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        }

        // Suggested file name without extension: audit-logs-server-DOMAIN-user-20261210-091500
        internal static string FileName(string kind, string host, string user, DateTime now)
            => string.Join("-", new[] { kind + "-logs", Safe(host), Safe(user), now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) }
                .Where(p => p.Length > 0));

        // Dots are replaced too: the save dialog would take "server.local" for an extension.
        private static string Safe(string s)
        {
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string((s ?? "").Select(c => c == '.' || char.IsWhiteSpace(c) || bad.Contains(c) ? '-' : c).ToArray()).Trim('-');
            return clean.Length > 60 ? clean.Substring(0, 60) : clean;
        }
    }

    // RFC 4180: always quoted, inner quotes doubled. Commas and line breaks in
    // messages stay inside one cell (the old Server Logs export broke on these).
    internal sealed class CsvWriter : ILogExportWriter
    {
        private readonly StreamWriter _w;
        private readonly List<string> _cols;

        public CsvWriter(StreamWriter w, ExportInfo info)
        {
            _w = w;
            _cols = info.Columns;
            _w.WriteLine(string.Join(",", _cols.Select(c => Q(LogExportWriters.ColumnTitle(c)))));
        }

        public void WriteRow(LogRow row) => _w.WriteLine(string.Join(",", _cols.Select(c => Q(LogExportWriters.Cell(row, c)))));
        public void Finish(long count, bool cancelled) { }
        public void Dispose() => _w.Dispose();

        private static string Q(string v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
    }

    // Self-contained HTML report: summary header (log type, range, search, filters),
    // one table with errors/warnings highlighted, click a header to sort. No
    // external resources, so it opens offline and can be mailed as one file.
    internal sealed class HtmlWriter : ILogExportWriter
    {
        // Columns that can hold long text without spaces (URLs, paths, IPv6): these may
        // break anywhere so the table fits the page, all others only break between words.
        private static readonly HashSet<string> BreakAnywhere = new HashSet<string>(StringComparer.Ordinal)
        {
            LogFields.Description, "Resource name", "Location IP address", "Rule name",
        };

        private readonly StreamWriter _w;
        private readonly List<string> _cols;

        public HtmlWriter(StreamWriter w, ExportInfo info)
        {
            _w = w;
            _cols = info.Columns;
            var title = $"{info.Title} {Fmt(info.StartUtc)} to {Fmt(info.EndUtc)}";

            _w.WriteLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
            _w.WriteLine($"<title>{E(title)}</title>");
            _w.WriteLine(@"<style>
body{font-family:Segoe UI,Arial,sans-serif;font-size:13px;margin:20px;color:#222}
h1{font-size:20px;margin:0 0 8px}
table.meta td{padding:2px 12px 2px 0;vertical-align:top}
table.meta td:first-child{color:#666}
table.log{border-collapse:collapse;margin-top:14px;width:100%}
table.log th,table.log td{border:1px solid #ddd;padding:4px 6px;text-align:left;vertical-align:top}
table.log th{background:#f3f3f3;position:sticky;top:0;cursor:pointer;white-space:nowrap}
table.log th:hover{background:#e8e8e8}
table.log td{white-space:pre-wrap}
table.log td.w{overflow-wrap:anywhere}
tr.err td{background:#fde2e2}
tr.warn td{background:#fff3cd}
#count{margin-top:10px;color:#666}
@page{size:A4 landscape;margin:10mm}
@media print{
body{margin:0;font-size:7pt;-webkit-print-color-adjust:exact;print-color-adjust:exact}
h1{font-size:14pt}
table.log thead{display:table-header-group}
table.log th{position:static;white-space:normal}
table.log th,table.log td{padding:2px 4px}
table.log tr{break-inside:avoid;page-break-inside:avoid}
}
</style></head><body>");
            _w.WriteLine($"<h1>{E(info.Title)}</h1>");
            _w.WriteLine("<table class=\"meta\">");
            Meta("Time range", $"{Fmt(info.StartUtc)} to {Fmt(info.EndUtc)}");
            if (!string.IsNullOrWhiteSpace(info.Search)) Meta("Search", info.Search.Trim());
            foreach (var f in (info.Filters ?? new Dictionary<string, HashSet<string>>()).Where(kv => kv.Value.Count > 0))
                Meta("Filter: " + LogFields.Label(f.Key), string.Join(", ", f.Value.OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase)));
            Meta("Exported", Fmt(DateTime.UtcNow));
            Meta("Exported by", info.User ?? "unknown");
            Meta("Management server", info.Server ?? "unknown");
            Meta("Exported on", info.Computer ?? "unknown");
            _w.WriteLine("</table>");

            _w.WriteLine("<table class=\"log\" id=\"log\"><thead><tr>");
            foreach (var c in _cols) _w.Write($"<th>{E(LogExportWriters.ColumnTitle(c))}</th>");
            _w.WriteLine("</tr></thead><tbody>");
        }

        public void WriteRow(LogRow row)
        {
            var sev = row[LogFields.Severity];
            var denied = FieldNames.IsDenied(row["Access granted"]);
            var cls = sev.StartsWith("Err", StringComparison.OrdinalIgnoreCase) || sev.StartsWith("Fatal", StringComparison.OrdinalIgnoreCase) || denied
                ? " class=\"err\""
                : sev.StartsWith("Warn", StringComparison.OrdinalIgnoreCase) ? " class=\"warn\"" : "";
            _w.Write($"<tr{cls}>");
            foreach (var c in _cols) _w.Write($"<td{(BreakAnywhere.Contains(c) ? " class=\"w\"" : "")}>{E(LogExportWriters.Cell(row, c))}</td>");
            _w.WriteLine("</tr>");
        }

        public void Finish(long count, bool cancelled)
        {
            _w.WriteLine("</tbody></table>");
            _w.WriteLine(cancelled
                ? $"<p id=\"count\">Export cancelled after {count:N0} entries. This report is incomplete.</p>"
                : $"<p id=\"count\">{count:N0} entries.</p>");
            // Click a column header to sort (text compare; works for the time column too).
            _w.WriteLine(@"<script>
(function(){var t=document.getElementById('log');var dir={};
t.querySelectorAll('th').forEach(function(th,i){th.addEventListener('click',function(){
var b=t.tBodies[0],rows=Array.prototype.slice.call(b.rows),d=dir[i]=!dir[i];
rows.sort(function(x,y){var a=x.cells[i].textContent,c=y.cells[i].textContent;return (d?1:-1)*a.localeCompare(c,undefined,{numeric:true});});
rows.forEach(function(r){b.appendChild(r);});});});})();
</script></body></html>");
        }

        public void Dispose() => _w.Dispose();

        private void Meta(string k, string v) => _w.WriteLine($"<tr><td>{E(k)}</td><td>{E(v)}</td></tr>");
        private static string E(string s) => WebUtility.HtmlEncode(s ?? "");
        private static string Fmt(DateTime utc)
            => LogExportWriters.FormatTime(utc, TimeZoneInfo.Local, false);
    }
}
