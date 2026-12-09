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
            => field == LogFields.Time ? "Time (local)" : LogFields.Label(field);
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

        public void WriteRow(LogRow row) => _w.WriteLine(string.Join(",", _cols.Select(c => Q(row.Display(c)))));
        public void Finish(long count, bool cancelled) { }
        public void Dispose() => _w.Dispose();

        private static string Q(string v) => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
    }

    // Self-contained HTML report: summary header (log type, range, search, filters),
    // one table with errors/warnings highlighted, click a header to sort. No
    // external resources, so it opens offline and can be mailed as one file.
    internal sealed class HtmlWriter : ILogExportWriter
    {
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
table.log td{white-space:pre-wrap;word-break:break-word}
tr.err td{background:#fde2e2}
tr.warn td{background:#fff3cd}
#count{margin-top:10px;color:#666}
</style></head><body>");
            _w.WriteLine($"<h1>{E(info.Title)}</h1>");
            _w.WriteLine("<table class=\"meta\">");
            Meta("Time range", $"{Fmt(info.StartUtc)} to {Fmt(info.EndUtc)}");
            if (!string.IsNullOrWhiteSpace(info.Search)) Meta("Search", info.Search.Trim());
            foreach (var f in (info.Filters ?? new Dictionary<string, HashSet<string>>()).Where(kv => kv.Value.Count > 0))
                Meta(LogFields.Label(f.Key), string.Join(", ", f.Value.OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase)));
            Meta("Exported", Fmt(DateTime.UtcNow));
            _w.WriteLine("</table>");

            _w.WriteLine("<table class=\"log\" id=\"log\"><thead><tr>");
            foreach (var c in _cols) _w.Write($"<th>{E(LogExportWriters.ColumnTitle(c))}</th>");
            _w.WriteLine("</tr></thead><tbody>");
        }

        public void WriteRow(LogRow row)
        {
            var sev = row[LogFields.Severity];
            var denied = string.Equals(row["Access granted"], "Denied", StringComparison.OrdinalIgnoreCase);
            var cls = sev.StartsWith("Err", StringComparison.OrdinalIgnoreCase) || sev.StartsWith("Fatal", StringComparison.OrdinalIgnoreCase) || denied
                ? " class=\"err\""
                : sev.StartsWith("Warn", StringComparison.OrdinalIgnoreCase) ? " class=\"warn\"" : "";
            _w.Write($"<tr{cls}>");
            foreach (var c in _cols) _w.Write($"<td>{E(row.Display(c))}</td>");
            _w.WriteLine("</tr>");
        }

        public void Finish(long count, bool cancelled)
        {
            _w.WriteLine("</tbody></table>");
            _w.WriteLine(cancelled
                ? $"<p id=\"count\">Export cancelled after {count:N0} entries. This report is incomplete.</p>"
                : $"<p id=\"count\">{count:N0} entries.</p>");
            // Click a column header to sort (text compare; the time column sorts correctly as text).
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
            => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
    }
}
