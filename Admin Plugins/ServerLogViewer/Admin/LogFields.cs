using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ServerLogViewer.Admin
{
    // Field knowledge for the Milestone log records stored in VictoriaLogs
    // (2026 R2: field names are display-style and may contain spaces). Anything
    // not listed here is still shown in the details window, so new fields from
    // future releases are never lost, they just don't get a grid column.
    internal static class LogFields
    {
        public const string Time = "_time";
        public const string Severity = "severity";
        public const string Description = "Description";

        // Grid columns, in display order. Only fields that occur in the loaded rows are shown.
        public static readonly string[] ColumnOrder =
        {
            Time, Severity, Description,
            "Event type", "Audit type", "Access granted", "User name", "Location IP address",
            "Source type", "Resource type", "Resource name", "Rule name", "Service name",
            "Log entry ID",
        };

        // Filter lists, in display order. Other low-cardinality fields follow alphabetically.
        public static readonly string[] FacetOrder =
        {
            Severity, "Event type", "Audit type", "Access granted", "User name", "Location IP address",
            "Source type", "Resource type", "Resource name", "Rule name", "Service name",
            "Log entry ID", "service.name",
        };

        // Fields the free-text search looks in (case-insensitive substring).
        public static readonly string[] SearchFields =
        {
            Description, "Resource name", "User name", "Event type", "Rule name", "Log entry ID",
        };

        private static readonly HashSet<string> HiddenFacets = new HashSet<string>(StringComparer.Ordinal)
        {
            Description, "Resource ID", "Event type ID", "OriginalTimestamp", "Log type", "FilterLogType",
            "trace_id", "span_id", "scope.name", "scope.version", "service.instance.id",
        };

        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Time] = "Time",
            [Severity] = "Level",
            [Description] = "Message",
            ["Access granted"] = "Permission",
            ["User name"] = "User",
            ["Location IP address"] = "User location",
            ["service.name"] = "Component",
        };

        public static string Label(string field) => Labels.TryGetValue(field, out var l) ? l : field;

        public static bool IsFacetVisible(string field)
            => !string.IsNullOrEmpty(field)
               && !field.StartsWith("_", StringComparison.Ordinal)
               && !field.StartsWith("telemetry.", StringComparison.Ordinal)
               && !HiddenFacets.Contains(field);

        public static int FacetRank(string field)
        {
            var i = Array.IndexOf(FacetOrder, field);
            return i < 0 ? int.MaxValue : i;
        }

        public static DateTime ParseTime(string value)
        {
            return DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
                ? t : DateTime.MinValue;
        }

        public static string FormatLocal(DateTime utc)
            => utc == DateTime.MinValue ? "" : utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.CurrentCulture);

        // Details window order: known columns first, then everything else alphabetically.
        public static IEnumerable<string> DetailOrder(IEnumerable<string> fields)
        {
            var list = fields.ToList();
            return ColumnOrder.Where(list.Contains)
                .Concat(list.Where(f => Array.IndexOf(ColumnOrder, f) < 0).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }
    }

    internal sealed class LogRow
    {
        public DateTime TimeUtc;
        public Dictionary<string, string> Fields;

        public string this[string field] => Fields.TryGetValue(field, out var v) ? v : "";

        public string Display(string field)
            => field == LogFields.Time ? LogFields.FormatLocal(TimeUtc) : this[field];
    }
}
