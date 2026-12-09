using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ServerLogViewer.Victoria;

namespace ServerLogViewer.Admin
{
    // One filter field as a compact button ("User: all", "User: acs\admin",
    // "User: 3 selected"). Clicking opens a popup with a search box, a Clear link
    // and a checkbox list of values with counts; selected values are pinned on top.
    //
    // The list holds the most frequent values the page loaded (FacetValueLimit).
    // When a field has more, typing also asks the server for matching values, after
    // a pause, through the ServerSearch callback (each such request is audit-logged).
    internal sealed class FilterDropDown : Button
    {
        private const int MaxButtonValueLength = 24;

        private readonly string _field;
        private readonly string _label;
        private readonly HashSet<string> _selected;
        private readonly List<FacetValue> _values;
        private readonly bool _truncated;

        private Font _boldFont;
        private ToolStripDropDown _drop;
        private TextBox _search;
        private CheckedListBox _list;
        private Label _info;
        private bool _suppress;
        private List<FacetValue> _serverMatches;
        private string _serverMatchesFor;
        private CancellationTokenSource _searchCts;
        private readonly System.Windows.Forms.Timer _searchDebounce = new System.Windows.Forms.Timer { Interval = 450 };

        // Raised after the user ticks or unticks a value (or clears the field).
        public event EventHandler SelectionChanged;

        // (text, token) -> matching values from the server; null disables server search.
        public Func<string, CancellationToken, Task<List<FacetValue>>> ServerSearch { get; set; }

        public string Field => _field;

        public FilterDropDown(string field, string label, IEnumerable<FacetValue> values, HashSet<string> selected, bool truncated)
        {
            _field = field;
            _label = label;
            _selected = selected;
            _values = values.ToList();
            _truncated = truncated;

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(3, 2, 3, 2);
            Padding = new Padding(4, 0, 2, 0);
            TextAlign = ContentAlignment.MiddleLeft;
            UpdateText();

            _searchDebounce.Tick += async (s, e) => { _searchDebounce.Stop(); await SearchServerAsync(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _searchCts?.Cancel(); } catch { }
                _searchDebounce.Dispose();
                _drop?.Dispose();
                _boldFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void UpdateText()
        {
            string state;
            if (_selected.Count == 0) state = "all";
            else if (_selected.Count == 1)
            {
                var v = _selected.First();
                state = v.Length > MaxButtonValueLength ? v.Substring(0, MaxButtonValueLength - 3) + "..." : v;
            }
            else state = $"{_selected.Count} selected";

            Text = $"{_label}: {state} ▾";
            // Bold while the field filters something; null falls back to the parent's font.
            if (_selected.Count > 0)
            {
                if (_boldFont == null) _boldFont = new Font(Parent?.Font ?? Control.DefaultFont, FontStyle.Bold);
                Font = _boldFont;
            }
            else Font = null;
        }

        // ---- popup ---------------------------------------------------------------

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_drop == null) BuildPopup();
            _search.Text = "";
            Populate();
            SizePopup();
            _drop.Show(this, new Point(0, Height));
            _search.Focus();
        }

        private const int MaxVisibleRows = 12;
        private const int MinPopupWidth = 240, MaxPopupWidth = 420;
        private Panel _panel;
        private ToolStripControlHost _host;

        private void BuildPopup()
        {
            // Pin the font: a ToolStripDropDown otherwise hands its (larger) menu font to
            // the hosted controls after it is shown, so rows measured beforehand were too
            // short and the list got cut off.
            var font = Parent?.Font ?? Control.DefaultFont;
            _panel = new Panel { BackColor = SystemColors.Window, Padding = new Padding(8, 8, 8, 6), Font = font };

            _search = new TextBox { Dock = DockStyle.Top };
            SetCue(_search, "Search...");
            _search.TextChanged += (s, e) =>
            {
                Populate();
                _searchDebounce.Stop();
                if (_truncated && ServerSearch != null && _search.Text.Trim().Length > 0) _searchDebounce.Start();
            };
            _search.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) _drop.Close(); };

            // Compact header line: "Clear" on the left, grey info text after it.
            var small = new Font(font.FontFamily, Math.Max(7f, font.Size - 0.75f));
            var bar = new Panel { Dock = DockStyle.Top, Height = 24 };
            var clear = new LinkLabel
            {
                Text = "Clear",
                AutoSize = true,
                Font = small,
                Location = new Point(0, 6),
                LinkBehavior = LinkBehavior.HoverUnderline,
            };
            clear.LinkClicked += (s, e) =>
            {
                if (_selected.Count == 0) return;
                _selected.Clear();
                Populate();
                OnSelectionChanged();
            };
            _info = new Label { AutoSize = true, Font = small, Location = new Point(42, 6), ForeColor = SystemColors.GrayText };
            bar.Controls.Add(clear);
            bar.Controls.Add(_info);

            var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = SystemColors.ControlLight };
            var gap = new Panel { Dock = DockStyle.Top, Height = 4 };

            _list = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true,
                IntegralHeight = false,
                BorderStyle = BorderStyle.None,
            };
            _list.ItemCheck += OnItemCheck;

            // Fill first, then the top-docked parts in reverse visual order.
            _panel.Controls.Add(_list);
            _panel.Controls.Add(gap);
            _panel.Controls.Add(line);
            _panel.Controls.Add(bar);
            _panel.Controls.Add(_search);

            _host = new ToolStripControlHost(_panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
            _drop = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true, DropShadowEnabled = true, Font = font };
            _drop.Items.Add(_host);
            _drop.Closed += (s, e) =>
            {
                _searchDebounce.Stop();
                try { _searchCts?.Cancel(); } catch { }
            };
        }

        // Size the popup to its content when it opens: wide enough for the longest
        // value (and at least the button), tall enough for up to MaxVisibleRows rows.
        // It keeps that size while the user types, so it does not jump around.
        private void SizePopup()
        {
            var rows = Math.Max(1, Math.Min(_list.Items.Count, MaxVisibleRows));
            var longest = 0;
            foreach (var item in _list.Items)
                longest = Math.Max(longest, TextRenderer.MeasureText(item.ToString(), _list.Font).Width);
            var scroll = _list.Items.Count > MaxVisibleRows ? SystemInformation.VerticalScrollBarWidth : 0;
            var width = Math.Min(MaxPopupWidth, Math.Max(Math.Max(MinPopupWidth, Width), longest + 28 + scroll + _panel.Padding.Horizontal));

            // Measure the real space above the list instead of assuming control heights
            // (they change with font and DPI): lay out once, then add exactly the rows.
            _panel.Size = new Size(width, 400);
            _panel.PerformLayout();
            var overhead = _panel.Height - _list.Height;
            var listHeight = rows * _list.ItemHeight + 4;
            _panel.Size = new Size(width, overhead + listHeight);
            _host.Size = _panel.Size;
        }

        // Selected values first, then the loaded values (or the server's matches for
        // the current text), filtered by the search text, most frequent first.
        private void Populate()
        {
            var text = _search?.Text.Trim() ?? "";
            IEnumerable<FacetValue> pool = _values;
            if (text.Length > 0 && _serverMatches != null && _serverMatchesFor == text)
                pool = _values.Concat(_serverMatches);

            var matches = pool
                .Where(v => text.Length == 0 || v.Value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                .GroupBy(v => v.Value, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(v => v.Hits).First())
                .ToList();

            var selectedItems = _selected
                .Select(v => matches.FirstOrDefault(m => m.Value == v)
                             ?? _values.FirstOrDefault(m => m.Value == v)
                             ?? new FacetValue { Value = v, Hits = 0 })
                .OrderBy(v => v.Value, StringComparer.CurrentCultureIgnoreCase);
            var others = matches.Where(m => !_selected.Contains(m.Value)).OrderByDescending(m => m.Hits);

            _suppress = true;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (var v in selectedItems) _list.Items.Add(v, true);
                foreach (var v in others) _list.Items.Add(v, false);
            }
            finally
            {
                _list.EndUpdate();
                _suppress = false;
            }
            UpdateInfo(text);
        }

        private void UpdateInfo(string text)
        {
            if (_truncated && text.Length == 0)
                _info.Text = $"Top {_values.Count} values. Type to search all.";
            else if (_selected.Count > 0)
                _info.Text = $"{_selected.Count} selected";
            else
                _info.Text = "";
        }

        private async Task SearchServerAsync()
        {
            var text = _search.Text.Trim();
            if (text.Length == 0 || ServerSearch == null) return;
            try { _searchCts?.Cancel(); } catch { }
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;

            _info.Text = "Searching the server...";
            try
            {
                var found = await ServerSearch(text, ct);
                if (ct.IsCancellationRequested || IsDisposed || _search.Text.Trim() != text) return;
                _serverMatches = found;
                _serverMatchesFor = text;
                Populate();
                if (found.Count == 0) _info.Text = "No matching values on the server.";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (!ct.IsCancellationRequested && !IsDisposed)
            {
                _info.Text = "Server search failed.";
                ServerLogViewerDefinition.Log.Error($"Filter search on '{_field}' failed: {ex.Message}", ex);
            }
            catch { }
        }

        private void OnItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_suppress || !(_list.Items[e.Index] is FacetValue fv)) return;
            if (e.NewValue == CheckState.Checked) _selected.Add(fv.Value);
            else _selected.Remove(fv.Value);
            OnSelectionChanged();
        }

        private void OnSelectionChanged()
        {
            UpdateText();
            UpdateInfo(_search?.Text.Trim() ?? "");
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        // Grey placeholder text in a TextBox (EM_SETCUEBANNER).
        private static void SetCue(TextBox box, string cue)
        {
            box.HandleCreated += (s, e) =>
            {
                try { NativeMethods.SendMessage(box.Handle, 0x1501, (IntPtr)1, cue); } catch { }
            };
        }

        private static class NativeMethods
        {
            [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        }
    }
}
