using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ServerLogViewer.Victoria;

namespace ServerLogViewer.Admin
{
    // One log type: time range + search on top, click-to-toggle filter lists on the
    // left (values with counts, like the old Server Logs filters), results grid on the
    // right with paging, details on double-click and CSV export.
    //
    // Request budget: every gateway request is written to the audit log, so a full
    // refresh is 3 requests (rows, count, filter values) and toggling a filter value
    // is 2 (rows, count). Nothing polls.
    internal sealed class LogTypePage : UserControl
    {
        private const int PageSize = 500;
        private const int ExportConfirmThreshold = 100000;
        private const int ExportSortLimit = 500000; // above this the server streams unsorted

        private static readonly (string Label, TimeSpan Span)[] Presets =
        {
            ("Last 15 minutes", TimeSpan.FromMinutes(15)),
            ("Last hour", TimeSpan.FromHours(1)),
            ("Last 6 hours", TimeSpan.FromHours(6)),
            ("Last 24 hours", TimeSpan.FromHours(24)),
            ("Last 7 days", TimeSpan.FromDays(7)),
            ("Last 30 days", TimeSpan.FromDays(30)),
        };
        private const string CustomLabel = "Custom range";

        private readonly LogKind _kind;
        private VictoriaLogsClient _client;

        // Query state of what the grid currently shows (paging must reuse it exactly).
        private DateTime _startUtc, _endUtc;
        private string _query = "*";
        private string _extraFilters;
        private long _total;
        private bool _loadedOnce;

        private readonly List<LogRow> _rows = new List<LogRow>();
        private readonly List<string> _columnFields = new List<string>();
        private readonly Dictionary<string, HashSet<string>> _selected = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private List<Facet> _facets = new List<Facet>();

        private CancellationTokenSource _cts;
        private CancellationTokenSource _exportCts;

        // UI
        private ComboBox _cmbRange;
        private DateTimePicker _dtFrom, _dtTo;
        private TextBox _txtSearch;
        private Button _btnRefresh, _btnClear, _btnExport, _btnMore;
        private Label _lblStatus, _lblCount, _lblHint;
        private FlowLayoutPanel _filterRow;
        private DataGridView _grid;
        private Panel _busy;
        private bool _filterPending;
        private string _sortField;          // null = server order
        private bool _serverOldestFirst;    // page order requested from the server
        private const int LargeResultHint = 10000;
        private bool _sortAscending;
        private int _busyCount;
        private readonly System.Windows.Forms.Timer _filterDebounce = new System.Windows.Forms.Timer { Interval = 600 };
        // From/To fire ValueChanged per edited part (day, hour, minute), so a custom
        // range is applied 1 s after the last change, as one request set.
        private readonly System.Windows.Forms.Timer _rangeDebounce = new System.Windows.Forms.Timer { Interval = 1000 };
        private bool _rangePending;

        public LogTypePage(LogKind kind)
        {
            _kind = kind;
            BuildUi();
            _rangeDebounce.Tick += async (s, e) =>
            {
                _rangeDebounce.Stop();
                try { await LoadAsync(reloadFacets: true); }
                finally
                {
                    if (_rangePending) { _rangePending = false; EndBusy(); }
                }
            };
            _filterDebounce.Tick += async (s, e) =>
            {
                _filterDebounce.Stop();
                try { await LoadAsync(reloadFacets: false); }
                finally
                {
                    if (_filterPending) { _filterPending = false; EndBusy(); }
                }
            };
        }

        // ---- lifecycle -------------------------------------------------------

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            EnsureLoaded();
        }

        internal void EnsureLoaded()
        {
            if (_loadedOnce) return;
            _loadedOnce = true;
            _ = LoadAsync(reloadFacets: true);
        }

        internal void CancelWork()
        {
            _filterDebounce.Stop();
            _filterPending = false;
            _rangeDebounce.Stop();
            _rangePending = false;
            try { _cts?.Cancel(); } catch { }
            try { _exportCts?.Cancel(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelWork();
                _filterDebounce.Dispose();
                _rangeDebounce.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---- UI construction ---------------------------------------------------

        private void BuildUi()
        {
            SuspendLayout();

            // One toolbar row: time range, search and actions. Refresh also applies the search.
            var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(4, 4, 4, 0) };
            _cmbRange = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            foreach (var p in Presets) _cmbRange.Items.Add(p.Label);
            _cmbRange.Items.Add(CustomLabel);
            _cmbRange.SelectedIndex = 3; // Last 24 hours
            _cmbRange.SelectedIndexChanged += async (s, e) =>
            {
                var custom = IsCustomRange;
                _dtFrom.Enabled = _dtTo.Enabled = custom;
                if (!custom) await LoadAsync(reloadFacets: true);
            };

            _dtFrom = NewPicker(DateTime.Now.AddHours(-24));
            _dtTo = NewPicker(DateTime.Now);
            _dtFrom.Enabled = _dtTo.Enabled = false;
            _dtFrom.ValueChanged += OnCustomRangeChanged;
            _dtTo.ValueChanged += OnCustomRangeChanged;

            _txtSearch = new TextBox { Width = 220, Margin = new Padding(3, 4, 3, 0) };
            _txtSearch.KeyDown += async (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await LoadAsync(reloadFacets: true);
            };

            _btnRefresh = new Button { Text = "Refresh", Width = 75 };
            _btnRefresh.Click += async (s, e) => await LoadAsync(reloadFacets: true);
            _btnClear = new Button { Text = "Clear filters", Width = 85 };
            _btnClear.Click += async (s, e) => await ClearFiltersAsync();
            _btnExport = new Button { Text = "Export...", Width = 95 };
            _btnExport.Click += async (s, e) => await ExportOrCancelAsync();

            toolbar.Controls.Add(_cmbRange);
            toolbar.Controls.Add(Caption("From:"));
            toolbar.Controls.Add(_dtFrom);
            toolbar.Controls.Add(Caption("To:"));
            toolbar.Controls.Add(_dtTo);
            toolbar.Controls.Add(Caption("Search:"));
            toolbar.Controls.Add(_txtSearch);

            // Action buttons stay pinned to the right edge, the inputs flow from the left.
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Padding = new Padding(0, 4, 4, 0),
            };
            actions.Controls.Add(_btnRefresh);
            actions.Controls.Add(_btnClear);
            actions.Controls.Add(_btnExport);

            // Filter row under the toolbar: one dropdown per field, wraps when needed.
            _filterRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = new Padding(4, 0, 4, 4),
            };

            // Grid + paging bar
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                VirtualMode = true,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToOrderColumns = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            };
            EnableDoubleBuffer(_grid);
            _grid.CellValueNeeded += OnCellValueNeeded;
            _grid.CellFormatting += OnCellFormatting;
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ShowDetails(e.RowIndex); };
            _grid.ColumnHeaderMouseClick += OnColumnHeaderClick;
            _grid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && _grid.CurrentRow != null) { ShowDetails(_grid.CurrentRow.Index); e.Handled = true; }
            };

            var pagingBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34, WrapContents = false, Padding = new Padding(4, 3, 4, 0) };
            _btnMore = new Button { Text = $"Load {PageSize} more", Width = 110, Enabled = false };
            _btnMore.Click += async (s, e) => await LoadMoreAsync();
            _lblCount = new Label { AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
            _lblStatus = new Label { AutoSize = true, Margin = new Padding(6, 8, 0, 0), ForeColor = SystemColors.GrayText };
            pagingBar.Controls.Add(_btnMore);
            pagingBar.Controls.Add(_lblCount);
            pagingBar.Controls.Add(_lblStatus);

            _lblHint = new Label
            {
                Dock = DockStyle.Top,
                Height = 40,
                Padding = new Padding(8, 4, 8, 4),
                BackColor = Color.FromArgb(255, 248, 225),
                ForeColor = Color.FromArgb(102, 77, 3),
                Visible = false,
            };
            var gridSide = new Panel { Dock = DockStyle.Fill };
            gridSide.Controls.Add(_grid);
            gridSide.Controls.Add(_lblHint);
            gridSide.Controls.Add(pagingBar);

            // Loader centered over the results while a request runs.
            _busy = BuildLoader();
            gridSide.Controls.Add(_busy);
            _busy.BringToFront();
            gridSide.Resize += (s, e) => CenterLoader();

            var toolbarRow = new Panel { Dock = DockStyle.Top, Height = 34 };
            toolbarRow.Controls.Add(toolbar);   // fill: added first so it docks last
            toolbarRow.Controls.Add(actions);

            // Docking runs in reverse add order: toolbar, filter row, then the grid fills.
            Controls.Add(gridSide);
            Controls.Add(_filterRow);
            Controls.Add(toolbarRow);
            ResumeLayout(true);
        }

        private static Panel BuildLoader()
        {
            var panel = new Panel
            {
                Size = new Size(220, 70),
                BackColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false,
            };
            var text = new Label
            {
                Text = "Loading logs...",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 10f),
                Bounds = new Rectangle(0, 10, 218, 24),
            };
            var bar = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30,
                Bounds = new Rectangle(30, 40, 158, 14),
            };
            panel.Controls.Add(text);
            panel.Controls.Add(bar);
            return panel;
        }

        private void CenterLoader()
        {
            var host = _busy.Parent;
            if (host == null) return;
            _busy.Location = new Point(
                Math.Max(0, (host.ClientSize.Width - _busy.Width) / 2),
                Math.Max(0, (host.ClientSize.Height - _busy.Height) / 2));
        }

        private static DateTimePicker NewPicker(DateTime value) => new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd HH:mm",
            Width = 135,
            Value = value,
        };

        private static Label Caption(string text)
            => new Label { Text = text, AutoSize = true, Margin = new Padding(6, 7, 2, 0) };

        private static void EnableDoubleBuffer(Control c)
        {
            try
            {
                typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(c, true, null);
            }
            catch { }
        }

        private void OnCustomRangeChanged(object sender, EventArgs e)
        {
            if (!IsCustomRange) return;
            if (!_rangePending) { _rangePending = true; BeginBusy(); }
            _rangeDebounce.Stop();
            _rangeDebounce.Start();
        }

        private bool IsCustomRange => (_cmbRange.SelectedItem as string) == CustomLabel;

        // ---- loading -----------------------------------------------------------

        private bool EnsureClient()
        {
            if (_client != null) return true;
            try
            {
                _client = new VictoriaLogsClient();
                return true;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message, true);
                return false;
            }
        }

        private void ResolveRange()
        {
            if (IsCustomRange)
            {
                _startUtc = _dtFrom.Value.ToUniversalTime();
                _endUtc = _dtTo.Value.ToUniversalTime();
            }
            else
            {
                var span = Presets[Math.Max(0, _cmbRange.SelectedIndex)].Span;
                _endUtc = DateTime.UtcNow;
                _startUtc = _endUtc - span;
            }
        }

        private CancellationToken NewToken()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = new CancellationTokenSource();
            return _cts.Token;
        }

        private async Task LoadAsync(bool reloadFacets)
        {
            _loadedOnce = true;
            if (!EnsureClient()) return;

            ResolveRange();
            if (_endUtc <= _startUtc)
            {
                SetStatus("The 'From' time must be before the 'To' time.", true);
                return;
            }

            _query = LogsQl.SearchQuery(_txtSearch.Text, LogFields.SearchFieldNames());
            _extraFilters = LogsQl.ExtraFiltersJson(_selected.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
            var ct = NewToken();

            SetStatus("Loading logs...", false);
            _btnMore.Enabled = false;
            BeginBusy();
            try
            {
                var rowsTask = _client.QueryAsync(_kind, _query, _startUtc, _endUtc, _extraFilters, PageSize, 0, _serverOldestFirst, ct);
                var countTask = _client.CountAsync(_kind, _query, _startUtc, _endUtc, _extraFilters, ct);
                // Filter values ignore the current selections so the user can widen
                // a selection without clearing it first.
                var facetsTask = reloadFacets
                    ? _client.FacetsAsync(_kind, _query, _startUtc, _endUtc, ct)
                    : Task.FromResult<List<Facet>>(null);

                await Task.WhenAll(rowsTask, countTask, facetsTask);
                if (ct.IsCancellationRequested) return;

                _total = countTask.Result;
                _rows.Clear();
                AppendRows(rowsTask.Result);
                if (facetsTask.Result != null) RebuildFacets(facetsTask.Result);
                RebuildColumns();
                ApplySort();
                RefreshGrid(scrollToTop: true);
                SetStatus($"Updated {DateTime.Now:HH:mm:ss}", false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                ReportError(ex);
            }
            catch { }
            finally { EndBusy(); }
        }

        private async Task LoadMoreAsync()
        {
            if (_client == null || _rows.Count >= _total) return;
            var ct = NewToken();
            _btnMore.Enabled = false;
            SetStatus("Loading more...", false);
            BeginBusy();
            try
            {
                var page = await _client.QueryAsync(_kind, _query, _startUtc, _endUtc, _extraFilters, PageSize, _rows.Count, _serverOldestFirst, ct);
                if (ct.IsCancellationRequested) return;
                AppendRows(page);
                RebuildColumns();
                ApplySort();
                RefreshGrid(scrollToTop: false);
                SetStatus($"Updated {DateTime.Now:HH:mm:ss}", false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                ReportError(ex);
                UpdateCountLabel();
            }
            catch { }
            finally { EndBusy(); }
        }

        private void AppendRows(List<Dictionary<string, string>> page)
        {
            var rows = page.Select(f => new LogRow { Fields = LogFields.Normalize(f), TimeUtc = LogFields.ParseTime(VictoriaLogsClient.Get(f, LogFields.Time)) });
            rows = _serverOldestFirst ? rows.OrderBy(r => r.TimeUtc) : rows.OrderByDescending(r => r.TimeUtc);
            _rows.AddRange(rows.ToList());
        }

        private void ReportError(Exception ex)
        {
            var msg = ex is VictoriaLogsException ? ex.Message : $"Could not load logs: {ex.Message}";
            ServerLogViewerDefinition.Log.Error($"[{VictoriaLogsClient.PathFor(_kind)}] {msg}", ex);
            SetStatus(msg, true);
        }

        // Loading indicator: marquee bar + wait cursor while any request is running.
        private void BeginBusy()
        {
            if (_busyCount++ == 0)
            {
                CenterLoader();
                _busy.Visible = true;
                _busy.BringToFront();
                _grid.Cursor = Cursors.AppStarting;
                _btnRefresh.Enabled = false;
            }
        }

        private void EndBusy()
        {
            if (_busyCount == 0 || --_busyCount > 0) return;
            _busy.Visible = false;
            _grid.Cursor = Cursors.Default;
            _btnRefresh.Enabled = true;
        }

        private void SetStatus(string text, bool error)
        {
            _lblStatus.Text = text;
            _lblStatus.ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
        }

        // ---- grid ----------------------------------------------------------------

        private void RebuildColumns()
        {
            var present = new HashSet<string>(_rows.SelectMany(r => r.Fields.Keys), StringComparer.Ordinal);
            var wanted = LogFields.ColumnOrder.Where(f => f == LogFields.Time || present.Contains(f)).ToList();
            if (wanted.SequenceEqual(_columnFields)) return;

            // Keep the user's widths for columns that survive the rebuild.
            var widths = _grid.Columns.Cast<DataGridViewColumn>().ToDictionary(c => c.Name, c => c.Width);
            _grid.Columns.Clear();
            _columnFields.Clear();
            foreach (var f in wanted)
            {
                var col = new DataGridViewTextBoxColumn
                {
                    Name = f,
                    HeaderText = LogFields.Label(f),
                    SortMode = DataGridViewColumnSortMode.Programmatic,
                    Width = widths.TryGetValue(f, out var w) ? w : DefaultWidth(f),
                };
                _grid.Columns.Add(col);
                _columnFields.Add(f);
            }
        }

        // Header click. Same column again toggles the direction; the sort is kept
        // across Refresh and Load more.
        //  - Time is sorted on the server: when not everything is loaded, the first
        //    page is fetched again newest-first or oldest-first, so it is always exact.
        //  - Other columns sort the loaded entries only (the server has no cheap sort
        //    for them); the hint bar says so while not everything is loaded.
        private async void OnColumnHeaderClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || e.ColumnIndex < 0 || e.ColumnIndex >= _columnFields.Count) return;
            var field = _columnFields[e.ColumnIndex];
            if (_sortField == field) _sortAscending = !_sortAscending;
            else
            {
                _sortField = field;
                _sortAscending = field != LogFields.Time; // time starts newest first
            }

            if (field == LogFields.Time && _sortAscending != _serverOldestFirst)
            {
                _serverOldestFirst = _sortAscending;
                if (_rows.Count < _total)
                {
                    await LoadAsync(reloadFacets: false);
                    return;
                }
            }
            ApplySort();
            RefreshGrid(scrollToTop: true);
        }

        private void ApplySort()
        {
            foreach (DataGridViewColumn c in _grid.Columns)
                c.HeaderCell.SortGlyphDirection = c.Name == _sortField
                    ? (_sortAscending ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            if (_sortField == null) return;

            var field = _sortField;
            var dir = _sortAscending ? 1 : -1;
            Comparison<LogRow> cmp = field == LogFields.Time
                ? (a, b) => dir * a.TimeUtc.CompareTo(b.TimeUtc)
                : (Comparison<LogRow>)((a, b) =>
                {
                    var c = dir * string.Compare(a[field], b[field], StringComparison.CurrentCultureIgnoreCase);
                    return c != 0 ? c : b.TimeUtc.CompareTo(a.TimeUtc); // ties: newest first
                });
            // List.Sort is unstable; the time tie-breaker keeps the order predictable.
            _rows.Sort(cmp);
        }

        private static int DefaultWidth(string field)
        {
            switch (field)
            {
                case LogFields.Time: return 170;
                case LogFields.Severity: return 85;
                case LogFields.Description: return 460;
                default: return 140;
            }
        }

        private void RefreshGrid(bool scrollToTop)
        {
            _grid.RowCount = 0;
            _grid.RowCount = _rows.Count;
            if (scrollToTop && _rows.Count > 0) _grid.FirstDisplayedScrollingRowIndex = 0;
            _grid.Invalidate();
            UpdateCountLabel();
        }

        private void UpdateCountLabel()
        {
            var order = _serverOldestFirst ? "oldest first" : "newest first";
            _lblCount.Text = _rows.Count == 0
                ? "No entries match the current time range and filters."
                : $"Showing {_rows.Count:N0} of {_total:N0} entries ({order}). Double-click an entry for details.";
            _btnMore.Enabled = _rows.Count < _total;
            UpdateHint();
        }

        // Yellow bar above the grid for the two cases where the user could be misled:
        // a very large result, and a column sort that only covers the loaded pages.
        private void UpdateHint()
        {
            var partial = _rows.Count < _total;
            var parts = new List<string>();
            if (partial && _total > LargeResultHint)
                parts.Add($"{_total:N0} entries match. Narrow the time range or add filters / search to find entries faster, or use Export to get all of them.");
            if (partial && _sortField != null && _sortField != LogFields.Time)
                parts.Add($"Sorted by {LogFields.Label(_sortField)} within the {_rows.Count:N0} loaded entries only, not all {_total:N0}. Load more or narrow the filters for a complete sort.");
            _lblHint.Text = string.Join("  ", parts);
            _lblHint.Visible = parts.Count > 0;
        }

        private void OnCellValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count || e.ColumnIndex < 0 || e.ColumnIndex >= _columnFields.Count) return;
            e.Value = _rows[e.RowIndex].Display(_columnFields[e.ColumnIndex]);
        }

        private void OnCellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
            var sev = _rows[e.RowIndex][LogFields.Severity];
            var denied = FieldNames.IsDenied(_rows[e.RowIndex]["Access granted"]);
            if (sev.StartsWith("Err", StringComparison.OrdinalIgnoreCase) || sev.StartsWith("Fatal", StringComparison.OrdinalIgnoreCase) || denied)
                e.CellStyle.BackColor = Color.FromArgb(253, 226, 226);
            else if (sev.StartsWith("Warn", StringComparison.OrdinalIgnoreCase))
                e.CellStyle.BackColor = Color.FromArgb(255, 243, 205);
        }

        private void ShowDetails(int index)
        {
            if (index < 0 || index >= _rows.Count) return;
            using (var f = new LogDetailsForm(_rows[index]))
                f.ShowDialog(FindForm());
        }

        // ---- filters -------------------------------------------------------------

        private void RebuildFacets(List<Facet> facets)
        {
            _facets = facets
                .Where(f => LogFields.IsFacetVisible(f.Field) && f.Values.Count > 0)
                .OrderBy(f => LogFields.FacetRank(f.Field))
                .ThenBy(f => LogFields.Label(f.Field), StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Keep fields with a selection even if they no longer occur, so the
            // selection stays visible and can be cleared.
            foreach (var kv in _selected.Where(kv => kv.Value.Count > 0))
                if (_facets.All(f => f.Field != kv.Key))
                    _facets.Add(new Facet { Field = kv.Key });

            _filterRow.SuspendLayout();
            try
            {
                foreach (Control c in _filterRow.Controls) c.Dispose();
                _filterRow.Controls.Clear();

                foreach (var facet in _facets)
                {
                    if (!_selected.TryGetValue(facet.Field, out var set))
                        _selected[facet.Field] = set = new HashSet<string>(StringComparer.Ordinal);

                    var field = facet.Field;
                    var dd = new FilterDropDown(field, LogFields.Label(field), facet.Values, set,
                        truncated: facet.Values.Count >= VictoriaLogsClient.FacetValueLimit);
                    // Searches the values of this field within the current time range and
                    // text search (not the other filters, like the loaded list).
                    dd.ServerSearch = (text, ct) => _client.FieldValuesAsync(_kind,
                        LogsQl.AndFieldContains(_query, field, text), field, _startUtc, _endUtc, ct);
                    dd.SelectionChanged += (s, e) => OnFilterChanged();
                    _filterRow.Controls.Add(dd);
                }

                if (_facets.Count == 0)
                    _filterRow.Controls.Add(new Label
                    {
                        Text = "No filter values in this time range.",
                        AutoSize = true,
                        Margin = new Padding(3, 6, 3, 2),
                        ForeColor = SystemColors.GrayText,
                    });
            }
            finally
            {
                _filterRow.ResumeLayout(true);
            }
        }

        private void OnFilterChanged()
        {
            // Debounced so ticking several values costs one round trip, not one per click.
            // Show the loader right away, not only after the debounce pause.
            if (!_filterPending) { _filterPending = true; BeginBusy(); }
            _filterDebounce.Stop();
            _filterDebounce.Start();
        }

        private async Task ClearFiltersAsync()
        {
            _selected.Clear();
            _txtSearch.Text = "";
            await LoadAsync(reloadFacets: true);
        }

        // ---- export ----------------------------------------------------------------

        private async Task ExportOrCancelAsync()
        {
            if (_exportCts != null)
            {
                _exportCts.Cancel();
                return;
            }
            if (!EnsureClient()) return;
            if (!_loadedOnce || _rows.Count == 0)
            {
                MessageBox.Show(this, "Nothing to export. Load entries first.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_total > ExportConfirmThreshold &&
                MessageBox.Show(this, $"The current filters match {_total:N0} entries. Export all of them?", "Export",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var user = VictoriaLogsClient.CurrentUser();
            string path;
            using (var dlg = new SaveFileDialog
            {
                // The chosen file type decides the format (see LogExportWriters.Create).
                Filter = "CSV file (*.csv)|*.csv|HTML report (*.html)|*.html",
                FileName = LogExportWriters.FileName(VictoriaLogsClient.PathFor(_kind), _client.ApiUri.Host, user, DateTime.Now),
                AddExtension = true,
                DefaultExt = "csv",
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            // Export exactly what the grid shows: same range, search, filters and columns.
            var info = new ExportInfo
            {
                Title = KindTitle(_kind),
                StartUtc = _startUtc,
                EndUtc = _endUtc,
                Search = _txtSearch.Text,
                Filters = _selected.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)),
                Columns = _columnFields.ToList(),
                User = user,
                Server = VictoriaLogsClient.CurrentServer(),
                Computer = Environment.MachineName,
            };
            // Same time order as the grid, unless the result is too large to sort on the server.
            var sorted = _total <= ExportSortLimit;
            var oldestFirst = _serverOldestFirst;
            var start = _startUtc;
            var end = _endUtc;
            var query = _query;
            var extra = _extraFilters;

            _exportCts = new CancellationTokenSource();
            var ct = _exportCts.Token;
            _btnExport.Text = "Cancel export";
            BeginBusy();
            long written = 0;
            try
            {
                await Task.Run(async () =>
                {
                    using (var w = LogExportWriters.Create(path, info))
                    {
                        try
                        {
                            await _client.StreamAllAsync(_kind, query, start, end, extra, sorted, oldestFirst, fields =>
                            {
                                w.WriteRow(new LogRow { Fields = LogFields.Normalize(fields), TimeUtc = LogFields.ParseTime(VictoriaLogsClient.Get(fields, LogFields.Time)) });
                                var n = Interlocked.Increment(ref written);
                                if (n % 2000 == 0)
                                    BeginInvoke((Action)(() => SetStatus($"Exporting... {n:N0} entries", false)));
                            }, ct).ConfigureAwait(false);
                            w.Finish(Interlocked.Read(ref written), cancelled: false);
                        }
                        catch (Exception) when (ct.IsCancellationRequested)
                        {
                            // Cancelling closes the HTTP stream, which can surface as an
                            // I/O error instead of OperationCanceledException.
                            w.Finish(Interlocked.Read(ref written), cancelled: true);
                            throw new OperationCanceledException(ct);
                        }
                    }
                }, ct);
                SetStatus($"Exported {written:N0} entries to {path}", false);
            }
            catch (OperationCanceledException)
            {
                SetStatus($"Export cancelled after {written:N0} entries. The file is incomplete.", true);
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
            finally
            {
                EndBusy();
                _exportCts.Dispose();
                _exportCts = null;
                _btnExport.Text = "Export...";
            }
        }

        private static string KindTitle(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Audit: return "Audit logs";
                case LogKind.Rule: return "Rule-triggered logs";
                default: return "System logs";
            }
        }
    }
}
