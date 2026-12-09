using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;

namespace ServerLogViewer.Admin
{
    // Milestone writes the log fields under display names in the server's language
    // ("Beschreibung" instead of "Description" on a German server). The names come
    // from VideoOS.Common.ServerLog, which the Management Client ships with a
    // satellite assembly per language. This reads the same resources and maps every
    // localized name back to the English one, so the rest of the viewer only deals
    // with English names. Without the assembly everything stays as it is (English).
    internal static class FieldNames
    {
        private const string AssemblyName = "VideoOS.Common.ServerLog";
        private const string ResourceBase = "VideoOS.Common.ServerLog.Properties.LogResources";
        private const string DeniedKey = "Enum_AccessGranted_Denied";

        private sealed class Tables
        {
            public readonly Dictionary<string, string> ToEnglish = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<string>> Names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public readonly HashSet<string> Denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Denied" };
            public readonly List<string> Cultures = new List<string>();
        }

        private static readonly Lazy<Tables> _tables = new Lazy<Tables>(Load);

        // English name for a field name as stored on the server; unknown names unchanged.
        public static string English(string name)
            => name != null && _tables.Value.ToEnglish.TryGetValue(name, out var en) ? en : name;

        // Every known name of a field (English first), for queries that must match
        // whatever language the server writes in.
        public static IReadOnlyList<string> AllNames(string english)
            => _tables.Value.Names.TryGetValue(english, out var list) ? (IReadOnlyList<string>)list : new[] { english };

        // "Denied" in any language, for highlighting refused access.
        public static bool IsDenied(string value)
            => !string.IsNullOrEmpty(value) && _tables.Value.Denied.Contains(value);

        // For diagnostics: languages found, e.g. "de-DE, fr-FR".
        public static string LoadedCultures => string.Join(", ", _tables.Value.Cultures);

        private static Tables Load()
        {
            var t = new Tables();
            try
            {
                var asm = FindAssembly();
                if (asm == null)
                {
                    ServerLogViewerDefinition.Log.Info($"{AssemblyName} not found, using English field names only");
                    return t;
                }

                var rm = new ResourceManager(ResourceBase, asm);
                var neutral = rm.GetResourceSet(CultureInfo.InvariantCulture, true, true);
                if (neutral == null) return t;

                // English (neutral) values define the canonical names.
                var fieldKeys = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (DictionaryEntry e in neutral)
                    if (e.Key is string k && k.StartsWith("Field_", StringComparison.Ordinal) && e.Value is string v && v.Length > 0)
                        fieldKeys[k] = v;
                foreach (var en in fieldKeys.Values)
                    Add(t, en, en);

                foreach (var culture in InstalledCultures(asm))
                {
                    ResourceSet set;
                    try { set = rm.GetResourceSet(culture, true, false); }
                    catch { continue; }
                    if (set == null) continue;
                    t.Cultures.Add(culture.Name);

                    foreach (var kv in fieldKeys)
                    {
                        var local = set.GetString(kv.Key);
                        if (!string.IsNullOrEmpty(local)) Add(t, kv.Value, local);
                    }
                    var denied = set.GetString(DeniedKey);
                    if (!string.IsNullOrEmpty(denied)) t.Denied.Add(denied);
                }

                ServerLogViewerDefinition.Log.Info(
                    $"Field names loaded: {fieldKeys.Count} fields, languages: {(t.Cultures.Count == 0 ? "none" : string.Join(", ", t.Cultures))}");
            }
            catch (Exception ex)
            {
                ServerLogViewerDefinition.Log.Error($"Loading localized field names failed, using English only: {ex.Message}");
            }
            return t;
        }

        private static void Add(Tables t, string english, string name)
        {
            // First mapping wins: a name can only stand for one field.
            if (!t.ToEnglish.ContainsKey(name)) t.ToEnglish[name] = english;
            if (!t.Names.TryGetValue(english, out var list)) t.Names[english] = list = new List<string> { english };
            if (!list.Contains(name)) list.Add(name);
        }

        private static Assembly FindAssembly()
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, AssemblyName, StringComparison.OrdinalIgnoreCase));
            if (loaded != null) return loaded;

            try { return Assembly.Load(AssemblyName); } catch { }

            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AssemblyName + ".dll");
            if (File.Exists(path))
                try { return Assembly.LoadFrom(path); } catch { }
            return null;
        }

        // Culture folders next to the assembly that hold its satellite resources.
        private static IEnumerable<CultureInfo> InstalledCultures(Assembly asm)
        {
            string dir;
            try { dir = Path.GetDirectoryName(asm.Location); }
            catch { yield break; }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) yield break;

            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (!File.Exists(Path.Combine(sub, AssemblyName + ".resources.dll"))) continue;
                CultureInfo ci = null;
                try { ci = CultureInfo.GetCultureInfo(Path.GetFileName(sub)); } catch { }
                if (ci != null) yield return ci;
            }
        }
    }
}
