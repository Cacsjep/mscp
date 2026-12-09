using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ServerLogViewer.Victoria
{
    // Builds the small LogsQL subset the viewer needs. User input never reaches the
    // query unquoted: field names and values are always double-quoted and escaped,
    // and dropdown selections travel as the extra_filters JSON (no LogsQL at all).
    internal static class LogsQl
    {
        // Double-quoted LogsQL string literal. Backslash and quote are escaped,
        // control characters become Go-style escapes.
        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // Escapes RE2 metacharacters so the text matches literally. Unlike
        // Regex.Escape this never escapes spaces or letters, which RE2 rejects.
        public static string RegexEscape(string s)
        {
            const string meta = "\\.+*?()|[]{}^$";
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
            {
                if (meta.IndexOf(c) >= 0) sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        // Case-insensitive substring search over the given text fields, OR-combined.
        // Returns "*" (match all) for empty input.
        public static string SearchQuery(string text, IEnumerable<string> fields)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return "*";
            var pattern = Quote("(?i)" + RegexEscape(text));
            var parts = fields.Select(f => Quote(f) + ":~" + pattern).ToList();
            return parts.Count == 1 ? parts[0] : "(" + string.Join(" OR ", parts) + ")";
        }

        // Case-insensitive "field contains text" filter, AND-ed onto a base query.
        public static string AndFieldContains(string baseQuery, string field, string text)
        {
            var cond = Quote(field) + ":~" + Quote("(?i)" + RegexEscape(text.Trim()));
            return string.IsNullOrEmpty(baseQuery) || baseQuery == "*" ? cond : baseQuery + " " + cond;
        }

        // {"field":["a","b"], ...} for the extra_filters argument; null when empty.
        public static string ExtraFiltersJson(IDictionary<string, List<string>> selections)
        {
            var nonEmpty = selections
                .Where(kv => kv.Value != null && kv.Value.Count > 0)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            if (nonEmpty.Count == 0) return null;
            return new JavaScriptSerializer().Serialize(nonEmpty);
        }

        public static string Rfc3339(DateTime utc)
            => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }
}
