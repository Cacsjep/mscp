using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using ServerLogViewer.Victoria;
using VideoOS.Platform.Admin;

namespace ServerLogViewer.Admin
{
    // Read-only view of the server log settings (GET /API/rest/v1/serverLogsSettings),
    // shown on the plugin node. The log viewers are the System / Audit / Rule-triggered
    // Logs nodes in the Management Client's Server Logs section.
    internal sealed class LogSettingsUserControl : ItemNodeUserControl
    {
        // Known keys, in display order: (key, label, unit suffix).
        private static readonly (string Key, string Label, string Unit)[] Known =
        {
            ("systemLogRetentionInDays", "System log retention", "days"),
            ("auditLogRetentionInDays", "Audit log retention", "days"),
            ("ruleLogRetentionInDays", "Rule-triggered log retention", "days"),
            ("logLevel", "System log level", null),
            ("culture", "Log language", null),
            ("logServerType", "Log backend", null),
            ("auditUserAccessLogging", "User access logging", null),
            ("auditPlaybackSequenceLogLengthInSeconds", "Playback sequence length", "seconds"),
            ("auditRecordsSeenBeforeLoggingInRecords", "Records seen before logging", "records"),
        };

        private readonly DataGridView _grid;
        private readonly Label _status;
        private CancellationTokenSource _cts;

        public LogSettingsUserControl()
        {
            Dock = DockStyle.Fill;

            var header = new Label
            {
                Dock = DockStyle.Top,
                Height = 48,
                Padding = new Padding(8, 8, 8, 0),
                Text = "Browse the logs with the System Logs, Audit Logs and Rule-triggered Logs nodes in the Server Logs section. "
                     + "Below are the current server log settings, read-only.",
            };

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Setting", Width = 240 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(6, 4, 6, 0) };
            var refresh = new Button { Text = "Refresh", Width = 80 };
            refresh.Click += (s, e) => LoadSettings();
            _status = new Label { AutoSize = true, Margin = new Padding(8, 8, 0, 0), ForeColor = SystemColors.GrayText };
            bar.Controls.Add(refresh);
            bar.Controls.Add(_status);

            Controls.Add(_grid);
            Controls.Add(bar);
            Controls.Add(header);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LoadSettings();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) try { _cts?.Cancel(); } catch { }
            base.Dispose(disposing);
        }

        private async void LoadSettings()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _status.ForeColor = SystemColors.GrayText;
            _status.Text = "Loading...";
            try
            {
                var settings = await new VictoriaLogsClient().GetSettingsAsync(ct);
                if (ct.IsCancellationRequested || IsDisposed) return;
                Fill(settings);
                _status.Text = $"Updated {DateTime.Now:HH:mm:ss}";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && !IsDisposed)
            {
                ServerLogViewerDefinition.Log.Error($"Log settings: {ex.Message}", ex);
                _status.ForeColor = Color.Firebrick;
                _status.Text = ex.Message;
            }
            catch { }
        }

        private void Fill(Dictionary<string, object> settings)
        {
            _grid.Rows.Clear();
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var k in Known)
            {
                if (!settings.TryGetValue(k.Key, out var v)) continue;
                shown.Add(k.Key);
                _grid.Rows.Add(k.Label, Format(v, k.Unit));
            }
            // Keys added by future versions are still shown, under their raw name.
            foreach (var kv in settings)
                if (!shown.Contains(kv.Key))
                    _grid.Rows.Add(kv.Key, Format(kv.Value, null));
        }

        private static string Format(object value, string unit)
        {
            if (value is bool b) return b ? "Enabled" : "Disabled";
            var s = Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
            return string.IsNullOrEmpty(unit) || s.Length == 0 ? s : $"{s} {unit}";
        }
    }
}
