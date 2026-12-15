using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunitySDK;
using SmartClientToRTSP.Background;
using SmartClientToRTSP.Core;
using VideoOS.Platform.Client;

namespace SmartClientToRTSP.Client
{
    public class StreamSettingsPanel : SettingsPanelPlugin
    {
        private StreamSettingsControl _control;

        public override Guid Id => SmartClientToRTSPDefinition.SettingsPanelId;

        public override string Title => Ui.DisplayName;

        public override void Init() { }

        public override void Close() { }

        public override UserControl GenerateUserControl() => _control = new StreamSettingsControl();

        public override void CloseUserControl()
        {
            _control?.Stop();
            _control = null;
        }

        public override bool TrySaveChanges(out string errorMessage)
        {
            if (_control == null) { errorMessage = ""; return true; }
            return _control.Save(out errorMessage);
        }
    }

    /// <summary>
    /// The settings page, built in code with the shared look (CommunitySDK.SettingsTheme): a header, a switch
    /// between Status and Configuration, and on the configuration side a bar to save and restart the stream
    /// (the dialog's Close saves changes too). Fields that belong together share a row and wrap when narrow.
    /// </summary>
    internal sealed class StreamSettingsControl : UserControl
    {
        private const double Gap = 16;

        private readonly DispatcherTimer _timer;
        private readonly RadioButton _statusTab = Segment("Status"), _configTab = Segment("Configuration");
        private readonly ScrollViewer _statusView = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly ScrollViewer _configView = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly Border _actionBar = Styled(new Border(), "Sdk.ActionBar");

        // Status
        private readonly TextBlock _server = Text("Sdk.Value"), _viewers = Text("Sdk.Hint");
        private readonly TextBlock _encoder = Text("Sdk.Value"), _capture = Text("Sdk.Value"), _source = Text("Sdk.Value"), _fps = Text("Sdk.Value");
        private readonly StackPanel _urls = new StackPanel();
        private readonly Border _errorCard;
        private readonly TextBlock _error = Text("Sdk.Error");
        private string _shownUrls;

        // Configuration
        private readonly CheckBox _enabled = new CheckBox { Content = "Run the RTSP server" };
        private readonly TextBox _port = new TextBox { Width = 90 };
        private readonly TextBox _udpMin = new TextBox { Width = 80 }, _udpMax = new TextBox { Width = 80 };
        private readonly TextBox _username = new TextBox { Width = 220 };
        private readonly PasswordBox _password = new PasswordBox { Width = 220 };
        private readonly CheckBox _basic = new CheckBox { Content = "Also allow Basic authentication" };

        private readonly ComboBox _resolution = Combo(190, ("Full HD (1920 × 1080)", OutputResolution.FullHd), ("4K (3840 × 2160)", OutputResolution.Uhd4K));
        private readonly ComboBox _quality = Combo(110, ("Low", StreamQuality.Low), ("Medium", StreamQuality.Medium), ("High", StreamQuality.High));
        private readonly ComboBox _fpsBox = Combo(90, new[] { 5, 10, 15, 20, 25, 30 }.Select(f => (f.ToString(CultureInfo.InvariantCulture) + " fps", (object)f)).ToArray());
        private readonly ComboBox _fit = Combo(220, ("Black bars (keep the shape)", FitMode.BlackBars), ("Stretch (fill, may distort)", FitMode.Stretch), ("Crop to fill (cut the edges)", FitMode.CropToFill));
        private readonly TextBlock _bitrate = Text("Sdk.Hint");

        private readonly TextBox _hotkeyBox = new TextBox { Width = 190, IsReadOnly = true, IsReadOnlyCaretVisible = false, Cursor = Cursors.Hand };
        private Key _hotkey;
        private ModifierKeys _hotkeyMods;
        private bool _recording;

        private readonly TextBlock _sourceText = Text("Sdk.Value");
        private bool _clearSource;

        private readonly Button _saveButton = new Button { Content = "Save and restart stream", MinWidth = 190 };
        private readonly Button _undoButton = new Button { Content = "Undo changes", Margin = new Thickness(8, 0, 0, 0) };
        private readonly TextBlock _saveMessage = Text("Sdk.Hint");
        private bool _dirty, _loading;

        public StreamSettingsControl()
        {
            SettingsTheme.Apply(this);

            // Header
            var header = new StackPanel { Margin = new Thickness(24, 20, 24, 0) };
            header.Children.Add(Text("Sdk.PageTitle", Ui.DisplayName));
            header.Children.Add(Text("Sdk.PageDescription", "Streams a Smart Client window, an area of it or a part of a view as RTSP. Choose what is streamed with the hotkey."));
            var tabs = new StackPanel { Orientation = Orientation.Horizontal };
            tabs.Children.Add(_statusTab);
            tabs.Children.Add(_configTab);
            header.Children.Add(Styled(new Border { Child = tabs }, "Sdk.SegmentBar"));
            _statusTab.Checked += (_, __) => ShowTab(0);
            _configTab.Checked += (_, __) => ShowTab(1);

            // Status
            var status = Page();
            var serverCard = new StackPanel();
            _server.FontSize = 16;
            _server.FontWeight = FontWeights.SemiBold;
            serverCard.Children.Add(_server);
            serverCard.Children.Add(_viewers);
            status.Children.Add(Card("Server", serverCard));
            var stream = new Grid();
            stream.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            stream.ColumnDefinitions.Add(new ColumnDefinition());
            AddStatusRow(stream, "Source", _source);
            AddStatusRow(stream, "Encoder", _encoder);
            AddStatusRow(stream, "Capture", _capture);
            AddStatusRow(stream, "Frame rate", _fps);
            status.Children.Add(Card("Stream", stream));
            var addresses = new StackPanel();
            addresses.Children.Add(_urls);
            addresses.Children.Add(Text("Sdk.Hint", "Open one of these addresses in a player such as VLC. It asks for the username and password from the configuration."));
            status.Children.Add(Card("Addresses", addresses));
            _errorCard = Card("Problem", _error);
            _errorCard.BorderBrush = SettingsTheme.Danger;
            _errorCard.Visibility = Visibility.Collapsed;
            status.Children.Add(_errorCard);
            _statusView.Content = Wide(status);

            // Configuration
            var config = Page();

            var server = new StackPanel();
            server.Children.Add(_enabled);
            var udp = new StackPanel { Orientation = Orientation.Horizontal };
            udp.Children.Add(_udpMin);
            var to = Text("Sdk.Hint", "to");
            to.Margin = new Thickness(8, 0, 8, 0);
            to.VerticalAlignment = VerticalAlignment.Center;
            udp.Children.Add(to);
            udp.Children.Add(_udpMax);
            server.Children.Add(Fields(Field("Port", _port), Field("UDP ports", udp)));
            server.Children.Add(Fields(Field("Username", _username), Field("Password", _password)));
            _basic.Margin = new Thickness(0, 14, 0, 0);
            server.Children.Add(_basic);
            server.Children.Add(Text("Sdk.Hint", "Viewers use rtsp://<this PC>:<port>/stream. Digest authentication is always allowed; Basic sends the password readable over the network, so turn it on only for players that need it. For viewers on other computers, allow the port (TCP) and the UDP range in the Windows firewall."));
            config.Children.Add(Card("RTSP server", server));

            var picture = new StackPanel();
            var quality = new StackPanel { Orientation = Orientation.Horizontal };
            quality.Children.Add(_quality);
            _bitrate.Margin = new Thickness(10, 0, 0, 0);
            _bitrate.VerticalAlignment = VerticalAlignment.Center;
            quality.Children.Add(_bitrate);
            var pictureFields = Fields(Field("Size", _resolution), Field("Quality", quality), Field("Frame rate", _fpsBox), Field("Fit", _fit));
            pictureFields.Margin = new Thickness(0);
            picture.Children.Add(pictureFields);
            picture.Children.Add(Text("Sdk.Hint", "The graphics card's encoder (NVIDIA, Intel or AMD) is used when there is one, otherwise the CPU."));
            config.Children.Add(Card("Picture", picture));

            _hotkeyBox.GotKeyboardFocus += (_, __) => StartRecording();
            _hotkeyBox.LostKeyboardFocus += (_, __) => StopRecording(false);
            _hotkeyBox.PreviewKeyDown += OnRecordKey;
            var selection = new StackPanel();
            var src = new StackPanel { Orientation = Orientation.Horizontal };
            _sourceText.VerticalAlignment = VerticalAlignment.Center;
            _sourceText.TextWrapping = TextWrapping.NoWrap;
            src.Children.Add(_sourceText);
            var clear = new Button { Content = "Clear", Margin = new Thickness(12, 0, 0, 0) };
            clear.Click += (_, __) =>
            {
                _clearSource = true;
                _sourceText.Text = "Nothing (after saving)";
                MarkDirty();
            };
            src.Children.Add(clear);
            var selectionFields = Fields(Field("Hotkey", _hotkeyBox), Field("Streaming", src));
            selectionFields.Margin = new Thickness(0);
            selection.Children.Add(selectionFields);
            selection.Children.Add(Text("Sdk.Hint", "Click the hotkey box and press the keys (Ctrl or Alt with a key, or an F key). In any Smart Client window the hotkey opens the selection. Only parts that cover at least 30 % of the window can be chosen."));
            config.Children.Add(Card("Selection", selection));
            _configView.Content = Wide(config);

            // Action bar of the configuration
            _saveButton.Style = (Style)FindResource("Sdk.PrimaryButton");
            _saveButton.Click += (_, __) => SaveFromButton();
            _undoButton.Click += (_, __) => { LoadValues(StreamEngine.Instance.Settings); _saveMessage.Text = ""; };
            _saveMessage.Margin = new Thickness(16, 0, 0, 0);
            _saveMessage.VerticalAlignment = VerticalAlignment.Center;
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(_saveButton);
            actions.Children.Add(_undoButton);
            actions.Children.Add(_saveMessage);
            _actionBar.Child = actions;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(header);
            Grid.SetRow(_statusView, 1);
            Grid.SetRow(_configView, 1);
            Grid.SetRow(_actionBar, 2);
            root.Children.Add(_statusView);
            root.Children.Add(_configView);
            root.Children.Add(_actionBar);
            Content = root;

            LoadValues(StreamEngine.Instance.Settings);
            HookDirty();
            _resolution.SelectionChanged += (_, __) => UpdateBitrate();
            _quality.SelectionChanged += (_, __) => UpdateBitrate();
            UpdateBitrate();
            _statusTab.IsChecked = true;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, __) => { try { Refresh(); } catch (Exception ex) { SmartClientToRTSPDefinition.Log.Error("Settings refresh failed", ex); } };
            _timer.Start();
            Refresh();
        }

        public void Stop() => _timer.Stop();

        private void ShowTab(int index)
        {
            _statusView.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            _configView.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            _actionBar.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void LoadValues(StreamSettings s)
        {
            _loading = true;
            _enabled.IsChecked = s.Enabled;
            _port.Text = s.Port.ToString(CultureInfo.InvariantCulture);
            _username.Text = s.Username;
            _password.Password = s.Password;
            _basic.IsChecked = s.AllowBasic;
            _udpMin.Text = s.UdpPortMin.ToString(CultureInfo.InvariantCulture);
            _udpMax.Text = s.UdpPortMax.ToString(CultureInfo.InvariantCulture);
            Select(_resolution, s.Resolution);
            Select(_quality, s.Quality);
            Select(_fpsBox, s.Fps);
            Select(_fit, s.Fit);
            _hotkey = s.HotkeyKey;
            _hotkeyMods = s.HotkeyModifiers;
            _hotkeyBox.Text = StreamSettings.FormatHotkey(_hotkeyMods, _hotkey);
            _sourceText.Text = s.Source.Kind == SourceKind.None ? "Nothing selected" : s.Source.Description;
            _clearSource = false;
            _loading = false;
            SetDirty(false);
        }

        private void HookDirty()
        {
            foreach (var t in new[] { _port, _username, _udpMin, _udpMax }) t.TextChanged += (_, __) => MarkDirty();
            _password.PasswordChanged += (_, __) => MarkDirty();
            foreach (var c in new[] { _enabled, _basic }) { c.Checked += (_, __) => MarkDirty(); c.Unchecked += (_, __) => MarkDirty(); }
            foreach (var c in new[] { _resolution, _quality, _fpsBox, _fit }) c.SelectionChanged += (_, __) => MarkDirty();
        }

        private void MarkDirty()
        {
            if (_loading) return;
            SetDirty(true);
            _saveMessage.Foreground = SettingsTheme.Muted;
            _saveMessage.Text = "Unsaved changes";
        }

        private void SetDirty(bool dirty)
        {
            _dirty = dirty;
            _saveButton.IsEnabled = dirty;
            _undoButton.IsEnabled = dirty;
        }

        private void SaveFromButton()
        {
            if (Save(out var error))
            {
                _saveMessage.Foreground = SettingsTheme.Success;
                _saveMessage.Text = "Saved. The stream restarted with the new settings.";
            }
            else
            {
                _saveMessage.Foreground = SettingsTheme.Danger;
                _saveMessage.Text = error;
            }
        }

        private void Refresh()
        {
            var st = StreamEngine.Instance.Status;
            _server.Text = st.Server;
            _viewers.Text = st.Viewers == 1 ? "1 viewer connected" : st.Viewers.ToString(CultureInfo.InvariantCulture) + " viewers connected";
            var encoding = !string.IsNullOrEmpty(st.Encoder);
            _encoder.Text = encoding ? st.Encoder : "Idle, starts when a viewer connects";
            _capture.Text = encoding && !string.IsNullOrEmpty(st.Capture) ? st.Capture : "-";
            // The selection comes from the settings; whether it is visible is only known while encoding.
            var spec = StreamEngine.Instance.Settings.Source;
            _source.Text = spec.Kind == SourceKind.None ? "Nothing selected. Press " + StreamSettings.FormatHotkey(_hotkeyMods, _hotkey) + " in the Smart Client."
                : spec.Description + (!encoding || st.SourceVisible ? "" : " (not visible, viewers see a placeholder)");
            _fps.Text = st.Fps > 0 ? st.Fps.ToString("0.0", CultureInfo.InvariantCulture) + " fps" : "-";
            _error.Text = st.Error ?? "";
            _errorCard.Visibility = string.IsNullOrEmpty(st.Error) ? Visibility.Collapsed : Visibility.Visible;

            var urls = string.Join("\n", st.Urls);
            if (urls == _shownUrls) return;
            _shownUrls = urls;
            _urls.Children.Clear();
            if (st.Urls.Count == 0) _urls.Children.Add(Text("Sdk.Hint", "The server is off."));
            foreach (var url in st.Urls)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var copy = new Button { Content = "Copy", MinHeight = 24, Padding = new Thickness(10, 0, 10, 0) };
                copy.Click += (_, __) => { try { Clipboard.SetText(url); } catch { } };
                DockPanel.SetDock(copy, Dock.Right);
                row.Children.Add(copy);
                var text = Text("Sdk.Value", url);
                text.FontFamily = new FontFamily("Consolas");
                text.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(text);
                _urls.Children.Add(row);
            }
        }

        private void UpdateBitrate()
        {
            if (_resolution.SelectedItem is ComboBoxItem r && _quality.SelectedItem is ComboBoxItem q)
                _bitrate.Text = $"{StreamProfile.BitrateKbps((OutputResolution)r.Tag, (StreamQuality)q.Tag) / 1000.0:0.#} Mbit/s";
        }

        private void StartRecording()
        {
            _recording = true;
            _hotkeyBox.Text = "Press the keys...";
        }

        private void StopRecording(bool keep)
        {
            if (!_recording) return;
            _recording = false;
            if (!keep) _hotkeyBox.Text = StreamSettings.FormatHotkey(_hotkeyMods, _hotkey);
        }

        private void OnRecordKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return; // keep Tab for moving on
            if (!_recording) StartRecording();
            e.Handled = true;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LeftAlt || key == Key.RightAlt || key == Key.LWin || key == Key.RWin)
                return;
            var mods = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift);
            if (key == Key.Escape && mods == ModifierKeys.None) { StopRecording(false); return; }
            // Without Ctrl or Alt the key would take a letter, digit or Enter away from the Smart Client.
            if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && !(key >= Key.F1 && key <= Key.F24))
            {
                _hotkeyBox.Text = "Use Ctrl or Alt, or an F key";
                return;
            }
            _hotkey = key;
            _hotkeyMods = mods;
            StopRecording(true);
            _hotkeyBox.Text = StreamSettings.FormatHotkey(mods, key);
            MarkDirty();
        }

        public bool Save(out string error)
        {
            if (!_dirty) { error = ""; return true; }
            var s = StreamEngine.Instance.Settings;
            s.Enabled = _enabled.IsChecked == true;
            if (!int.TryParse(_port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out s.Port) ||
                !int.TryParse(_udpMin.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out s.UdpPortMin) ||
                !int.TryParse(_udpMax.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out s.UdpPortMax))
            {
                error = "The ports must be numbers.";
                return false;
            }
            s.Username = _username.Text.Trim();
            s.Password = _password.Password;
            s.AllowBasic = _basic.IsChecked == true;
            s.Resolution = (OutputResolution)((ComboBoxItem)_resolution.SelectedItem).Tag;
            s.Quality = (StreamQuality)((ComboBoxItem)_quality.SelectedItem).Tag;
            s.Fps = (int)((ComboBoxItem)_fpsBox.SelectedItem).Tag;
            s.Fit = (FitMode)((ComboBoxItem)_fit.SelectedItem).Tag;
            s.HotkeyKey = _hotkey;
            s.HotkeyModifiers = _hotkeyMods;
            if (_clearSource) s.Source = new SourceSpec();

            if (s.Enabled && (error = s.Problem()) != null) return false;
            try
            {
                s.Save();
            }
            catch (Exception ex)
            {
                error = "The settings could not be saved: " + ex.Message;
                return false;
            }
            if (_clearSource) StreamEngine.Instance.SetSource(new SourceSpec(), null, null);
            _clearSource = false;
            StreamEngine.Instance.Apply(s);
            SetDirty(false);
            _shownUrls = null;
            error = "";
            return true;
        }

        // ---- small builders ----------------------------------------------------------------------

        private static StackPanel Page() => new StackPanel();

        /// <summary>Cards fill the width up to 760 and stay left aligned.</summary>
        private static Grid Wide(UIElement page)
        {
            var g = new Grid { Margin = new Thickness(24, 16, 24, 24) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 760 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            g.Children.Add(page);
            return g;
        }

        private static T Styled<T>(T element, string key) where T : FrameworkElement
        {
            element.SetResourceReference(StyleProperty, key);
            return element;
        }

        private static TextBlock Text(string style, string text = "") => Styled(new TextBlock { Text = text }, style);

        private static RadioButton Segment(string text)
            => Styled(new RadioButton { Content = text, GroupName = "RtspStreamerTabs", MinWidth = 130 }, "Sdk.Segment");

        private static Border Card(string title, UIElement content)
        {
            var panel = new StackPanel();
            panel.Children.Add(Text("Sdk.CardTitle", title));
            panel.Children.Add(content);
            return Styled(new Border { Child = panel }, "Sdk.Card");
        }

        /// <summary>A label above its field.</summary>
        private static FrameworkElement Field(string label, UIElement field)
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, Gap, 0), VerticalAlignment = VerticalAlignment.Top };
            p.Children.Add(Text("Sdk.FieldLabel", label));
            if (field is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(field);
            return p;
        }

        /// <summary>Fields side by side; they wrap onto the next line when the page is narrow.</summary>
        private static WrapPanel Fields(params FrameworkElement[] fields)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (var f in fields)
            {
                f.Margin = new Thickness(0, 0, Gap, 8);
                w.Children.Add(f);
            }
            return w;
        }

        private static void AddStatusRow(Grid grid, string label, TextBlock value)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Text("Sdk.FieldLabel", label);
            l.FontSize = 13;
            l.Margin = new Thickness(0, 0, 12, 8);
            value.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(l, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            grid.Children.Add(l);
            grid.Children.Add(value);
        }

        private static ComboBox Combo(double width, params (string text, object tag)[] items)
        {
            var c = new ComboBox { Width = width };
            foreach (var (text, tag) in items) c.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
            c.SelectedIndex = 0;
            return c;
        }

        private static ComboBox Combo<T>(double width, params (string text, T tag)[] items)
            => Combo(width, items.Select(i => (i.text, (object)i.tag)).ToArray());

        private static void Select(ComboBox c, object tag)
        {
            foreach (ComboBoxItem i in c.Items)
                if (Equals(i.Tag, tag)) { c.SelectedItem = i; return; }
        }
    }
}
