using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CommunitySDK;
using SmartClientToRTSP.Core;

namespace SmartClientToRTSP.Client
{
    /// <summary>
    /// A see-through window over one Smart Client window to pick what is streamed:
    /// the whole window, an area of it (drag), or a component (hover, mouse wheel for the parent or child, click).
    /// Only components with at least 30 % of the window's area can be picked. Esc closes it.
    /// </summary>
    internal sealed class SelectionOverlay : Window
    {
        private enum Mode { Component, Area, Window }

        private static readonly Brush Accent = SettingsTheme.Accent;
        // Frozen: a window on its own UI thread builds its own overlay and may use it too.
        private static readonly Brush Shade = Frozen(Color.FromArgb(0x40, 0x33, 0x99, 0xFF));

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private readonly Window _target;
        private readonly FrameworkElement _root;
        private readonly Action<SourceSpec, Window, FrameworkElement> _selected;
        private readonly Action _stopStreaming;

        private readonly Canvas _canvas = new Canvas { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        private readonly Rectangle _highlight = new Rectangle { Stroke = Accent, StrokeThickness = 3, Fill = Shade, IsHitTestVisible = false };
        private readonly Border _label = new Border { Background = Accent, Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(3), IsHitTestVisible = false };
        private readonly TextBlock _labelText = new TextBlock { Foreground = Brushes.White, FontFamily = SettingsTheme.Font, FontSize = 12, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _hint = new TextBlock { FontSize = 12, Foreground = SettingsTheme.Muted, TextWrapping = TextWrapping.Wrap };
        private readonly Dictionary<Mode, RadioButton> _modes = new Dictionary<Mode, RadioButton>();
        private readonly Border _toolbar;

        private Mode _mode = Mode.Component;
        private List<FrameworkElement> _candidates = new List<FrameworkElement>();
        private int _level;
        private Point? _dragStart;
        private Rect _areaRect;

        public SelectionOverlay(Window target, Action<SourceSpec, Window, FrameworkElement> selected, Action stopStreaming, bool streaming)
        {
            _target = target;
            _root = SourceTracker.ClientRoot(target);
            _selected = selected;
            _stopStreaming = stopStreaming;

            Owner = target;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Cursor = Cursors.Cross;
            Title = Ui.DisplayName + " selection";

            _label.Child = _labelText;
            _canvas.Children.Add(_highlight);
            _canvas.Children.Add(_label);

            // Toolbar: name, the three modes, actions; a hint line below. Shared look: CommunitySDK.SettingsTheme.
            SettingsTheme.Apply(this);
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            var name = new TextBlock { Text = Ui.DisplayName, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 14, 0) };
            top.Children.Add(name);
            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var m in new[] { Mode.Component, Mode.Area, Mode.Window })
            {
                var mode = m;
                var r = new RadioButton { Content = m.ToString(), GroupName = "RtspStreamerOverlayMode", MinWidth = 92 };
                r.SetResourceReference(StyleProperty, "Sdk.Segment");
                r.Checked += (_, __) => Safe(() => SetMode(mode));
                _modes[m] = r;
                modes.Children.Add(r);
            }
            var modeBar = new Border { Child = modes };
            modeBar.SetResourceReference(StyleProperty, "Sdk.SegmentBar");
            top.Children.Add(modeBar);
            top.Children.Add(new Border { Width = 1, Background = SettingsTheme.CardBorder, Margin = new Thickness(14, 4, 14, 4) });
            if (streaming)
            {
                var stop = new Button { Content = "Stop streaming", Margin = new Thickness(0, 0, 8, 0) };
                stop.SetResourceReference(StyleProperty, "Sdk.DangerButton");
                stop.Click += (_, __) => Safe(() => { _stopStreaming(); Close(); });
                top.Children.Add(stop);
            }
            var cancel = new Button { Content = "Cancel" };
            cancel.Click += (_, __) => Safe(Close);
            top.Children.Add(cancel);
            top.Children.Add(KeyCap("Esc"));

            _hint.Margin = new Thickness(2, 10, 0, 0);
            var bar = new StackPanel();
            bar.Children.Add(top);
            bar.Children.Add(_hint);

            _toolbar = new Border
            {
                Child = bar,
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1E, 0x1E, 0x1E)),
                BorderBrush = SettingsTheme.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Cursor = Cursors.Arrow,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black },
            };
            _canvas.Children.Add(_toolbar);
            Content = _canvas;

            // Every handler is guarded: an error closes the overlay and is logged, it never reaches the
            // Smart Client (an unhandled exception there closes the whole Smart Client).
            Loaded += (_, __) => Safe(() => { PlaceOverTarget(); SetMode(Mode.Component); Activate(); Focus(); });
            KeyDown += (_, e) => Safe(() => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } });
            _canvas.MouseMove += (s, e) => Safe(() => OnMouseMove(s, e));
            _canvas.MouseLeftButtonDown += (s, e) => Safe(() => OnMouseDown(s, e));
            _canvas.MouseLeftButtonUp += (s, e) => Safe(() => OnMouseUp(s, e));
            _canvas.MouseWheel += (s, e) => Safe(() => OnMouseWheel(s, e));
            Deactivated += (_, __) => { if (IsLoaded && !_closing) Close(); };
            Closing += (_, __) => _closing = true;
        }

        private bool _closing;

        /// <summary>A key shown as a small key cap, e.g. "Esc".</summary>
        private static Border KeyCap(string key) => new Border
        {
            BorderBrush = SettingsTheme.CardBorder,
            BorderThickness = new Thickness(1, 1, 1, 2),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 0, 5, 1),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = 11, Foreground = SettingsTheme.Muted },
        };

        /// <summary>Where overlay errors are logged; set by the plugin.</summary>
        public static Action<string, Exception> ErrorLog { get; set; }

        private void Safe(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                try { ErrorLog?.Invoke("Selection overlay error", ex); } catch { }
                try { if (!_closing) Close(); } catch { }
            }
        }

        /// <summary>Covers exactly the target's inner area (same thread and DPI, so WPF units line up).</summary>
        private void PlaceOverTarget()
        {
            var topLeft = _root.PointToScreen(new Point(0, 0));
            var source = PresentationSource.FromVisual(_root);
            var fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var p = fromDevice.Transform(topLeft);
            Left = p.X;
            Top = p.Y;
            Width = _root.ActualWidth;
            Height = _root.ActualHeight;
            _toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(_toolbar, Math.Max(0, (Width - _toolbar.DesiredSize.Width) / 2));
            Canvas.SetTop(_toolbar, 12);
        }

        private void SetMode(Mode mode)
        {
            _mode = mode;
            if (_modes[mode].IsChecked != true) _modes[mode].IsChecked = true;
            _dragStart = null;
            switch (mode)
            {
                case Mode.Component:
                    _hint.Text = "Point at a part of the window. Mouse wheel picks a larger or smaller part, click streams it.";
                    HideHighlight();
                    break;
                case Mode.Area:
                    _hint.Text = "Drag a rectangle over the part to stream.";
                    HideHighlight();
                    break;
                case Mode.Window:
                    _hint.Text = "Click anywhere to stream the whole window.";
                    ShowHighlight(new Rect(0, 0, _root.ActualWidth, _root.ActualHeight), "Window");
                    break;
            }
        }

        private bool OverToolbar(MouseEventArgs e) => _toolbar.IsMouseOver;

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (OverToolbar(e)) return;
            var pos = e.GetPosition(_canvas);
            if (_mode == Mode.Component)
            {
                _candidates = CandidatesAt(pos);
                _level = Math.Min(_level, Math.Max(0, _candidates.Count - 1));
                ShowCandidate();
            }
            else if (_mode == Mode.Area && _dragStart != null)
            {
                _areaRect = new Rect(_dragStart.Value, pos);
                ShowHighlight(_areaRect, $"{_areaRect.Width:0} × {_areaRect.Height:0} px");
            }
        }

        private void OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_mode != Mode.Component || _candidates.Count == 0) return;
            _level = Math.Max(0, Math.Min(_candidates.Count - 1, _level + (e.Delta > 0 ? 1 : -1)));
            ShowCandidate();
            e.Handled = true;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (OverToolbar(e)) return;
            if (_mode == Mode.Area)
            {
                _dragStart = e.GetPosition(_canvas);
                _canvas.CaptureMouse();
                e.Handled = true;
            }
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (OverToolbar(e) && _dragStart == null) return;
            var spec = new SourceSpec();
            SourceTracker.DescribeWindow(_target, spec);
            var where = spec.MainWindow ? "main window" : $"window \"{spec.WindowTitle}\"";
            FrameworkElement element = null;

            switch (_mode)
            {
                case Mode.Window:
                    spec.Kind = SourceKind.Window;
                    spec.Description = $"Whole {where}";
                    break;

                case Mode.Area:
                    if (_dragStart == null) return;
                    _canvas.ReleaseMouseCapture();
                    _dragStart = null;
                    if (_areaRect.Width < SelectionRules.MinAreaSize || _areaRect.Height < SelectionRules.MinAreaSize)
                    {
                        HideHighlight();
                        _hint.Text = "Too small. Drag a larger rectangle.";
                        return;
                    }
                    spec.Kind = SourceKind.Area;
                    spec.Area = RelRect.Of(_areaRect.X, _areaRect.Y, _areaRect.Width, _areaRect.Height, _root.ActualWidth, _root.ActualHeight);
                    spec.Description = $"Area of the {where}";
                    break;

                case Mode.Component:
                    if (_candidates.Count == 0) return;
                    element = _candidates[_level];
                    var path = ComponentPath.Build(WpfTree.Instance, _root, element, WpfTree.Parent);
                    if (path == null) return;
                    spec.Kind = SourceKind.Component;
                    spec.Path = path;
                    spec.Description = $"{Friendly(element)} in the {where}";
                    break;
            }

            Close();
            _selected(spec, _target, element);
        }

        /// <summary>
        /// The components under the point that may be picked, smallest first: elements with at least 30 % of the
        /// window's area, each with a different size than the one before (one step per visible change).
        /// </summary>
        private List<FrameworkElement> CandidatesAt(Point overlayPoint)
        {
            var result = new List<FrameworkElement>();
            DependencyObject hit = null;
            VisualTreeHelper.HitTest(_root,
                d => d is UIElement u && !u.IsVisible ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                r => { hit = r.VisualHit; return HitTestResultBehavior.Stop; },
                new PointHitTestParameters(overlayPoint));

            Rect? last = null;
            // Walk up to the root and no further: everything above it (the window itself) is outside the
            // area we measure in. The root is checked before any "continue", so the walk always ends there.
            for (var d = hit; d != null; d = ReferenceEquals(d, _root) ? null : WpfTree.Parent(d))
            {
                if (!(d is FrameworkElement fe) || fe.ActualWidth <= 0 || fe.ActualHeight <= 0) continue;
                if (!SelectionRules.IsSelectableComponent(fe.ActualWidth, fe.ActualHeight, _root.ActualWidth, _root.ActualHeight)) continue;
                if (!ReferenceEquals(fe, _root) && !_root.IsAncestorOf(fe)) continue;
                var r = BoundsInRoot(fe);
                if (last.HasValue && Near(last.Value, r)) continue;
                last = r;
                result.Add(fe);
            }
            return result;
        }

        private static bool Near(Rect a, Rect b)
            => Math.Abs(a.X - b.X) < 2 && Math.Abs(a.Y - b.Y) < 2 && Math.Abs(a.Width - b.Width) < 2 && Math.Abs(a.Height - b.Height) < 2;

        private Rect BoundsInRoot(FrameworkElement fe)
            => ReferenceEquals(fe, _root)
                ? new Rect(0, 0, fe.ActualWidth, fe.ActualHeight)
                : fe.TransformToAncestor(_root).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));

        private void ShowCandidate()
        {
            if (_candidates.Count == 0)
            {
                HideHighlight();
                _hint.Text = "Nothing here covers 30 % of the window. Point at a larger part.";
                return;
            }
            var fe = _candidates[_level];
            var share = fe.ActualWidth * fe.ActualHeight / (_root.ActualWidth * _root.ActualHeight);
            ShowHighlight(BoundsInRoot(fe), $"{Friendly(fe)}  ·  {share * 100:0} % of the window  ·  {_level + 1} of {_candidates.Count}");
            _hint.Text = "Mouse wheel picks a larger or smaller part, click streams it.";
        }

        private static string Friendly(FrameworkElement fe)
            => string.IsNullOrEmpty(fe.Name) ? fe.GetType().Name : $"{fe.GetType().Name} \"{fe.Name}\"";

        private void ShowHighlight(Rect r, string label)
        {
            Canvas.SetLeft(_highlight, r.X);
            Canvas.SetTop(_highlight, r.Y);
            _highlight.Width = Math.Max(1, r.Width);
            _highlight.Height = Math.Max(1, r.Height);
            _highlight.Visibility = Visibility.Visible;
            _labelText.Text = label;
            // Inside the frame at the bottom left: the toolbar covers the top of the window.
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(_label, r.X + 8);
            Canvas.SetTop(_label, Math.Max(r.Y + 8, r.Bottom - _label.DesiredSize.Height - 8));
            _label.Visibility = Visibility.Visible;
        }

        private void HideHighlight()
        {
            _highlight.Visibility = Visibility.Collapsed;
            _label.Visibility = Visibility.Collapsed;
        }
    }
}
