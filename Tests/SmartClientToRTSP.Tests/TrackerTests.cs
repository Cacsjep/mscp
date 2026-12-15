using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SmartClientToRTSP.Client;
using SmartClientToRTSP.Core;
using SmartClientToRTSP.Media;
using Xunit;
using Xunit.Abstractions;

namespace SmartClientToRTSP.Tests
{
    /// <summary>
    /// The tracker against a real WPF window on its own UI thread, like a Smart Client window:
    /// positions in physical pixels, finding a rebuilt component by its path, and hiding.
    /// Needs a desktop session.
    /// </summary>
    public sealed class TrackerTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly Thread _ui;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
        private Window _window;
        private Grid _views;
        private Dispatcher _dispatcher;

        public TrackerTests(ITestOutputHelper output)
        {
            _out = output;
            _ui = new Thread(() =>
            {
                _window = new Window
                {
                    Width = 800, Height = 600, Left = 100, Top = 100, Title = "Tracker test",
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                };
                BuildContent();
                _window.Show();
                _dispatcher = Dispatcher.CurrentDispatcher;
                _ready.Set();
                Dispatcher.Run();
            });
            _ui.SetApartmentState(ApartmentState.STA);
            _ui.IsBackground = true;
            _ui.Start();
            Assert.True(_ready.Wait(10000));
            Ui(() => _window.UpdateLayout());
        }

        // A toolbar on top (60 high) and a 2 x 1 view grid below it, like a Smart Client view.
        private void BuildContent()
        {
            var root = new DockPanel();
            var bar = new Border { Height = 60, Background = Brushes.DimGray };
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            _views = new Grid { Name = "views" };
            _views.ColumnDefinitions.Add(new ColumnDefinition());
            _views.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new Border { Background = Brushes.Red };
            var right = new Border { Background = Brushes.Blue };
            Grid.SetColumn(right, 1);
            _views.Children.Add(left);
            _views.Children.Add(right);
            root.Children.Add(_views);
            _window.Content = root;
        }

        private T Ui<T>(Func<T> f) => _dispatcher.Invoke(f);
        private void Ui(Action a) => _dispatcher.Invoke(a);

        public void Dispose()
        {
            _dispatcher?.Invoke(() => _window.Close());
            _dispatcher?.InvokeShutdown();
            _ui.Join(5000);
        }

        [Fact]
        public void FollowsAComponentAndFindsItAgainAfterARebuild()
        {
            var tracker = new SourceTracker();
            var spec = Ui(() =>
            {
                var root = SourceTracker.ClientRoot(_window);
                var right = (FrameworkElement)_views.Children[1];
                return new SourceSpec { Kind = SourceKind.Component, Path = ComponentPath.Build(WpfTree.Instance, root, right, WpfTree.Parent) };
            });
            var right0 = Ui(() => (FrameworkElement)_views.Children[1]);
            tracker.SetSource(spec, _window, right0);

            var r = tracker.CurrentRegion();
            Assert.True(r.HasValue);
            var client = Ui(() => NativeWindows.PhysicalClientRect(new System.Windows.Interop.WindowInteropHelper(_window).Handle));
            _out.WriteLine($"client {client}, component {r}");
            // The right half below the 60-unit toolbar, in physical pixels (any DPI).
            double scale = client.Width / 800.0;
            Assert.InRange(r.Value.X - client.X, 400 * scale - 2, 400 * scale + 2);
            Assert.InRange(r.Value.Y - client.Y, 60 * scale - 2, 60 * scale + 2);
            Assert.InRange(r.Value.Width, 400 * scale - 2, 400 * scale + 2);

            // Moving the window moves the region.
            Ui(() => { _window.Left = 300; _window.UpdateLayout(); });
            var moved = tracker.CurrentRegion();
            Assert.True(moved.Value.X > r.Value.X);

            // A workspace switch rebuilds the content: the old element is gone, the path finds the new one.
            Ui(() => { BuildContent(); _window.UpdateLayout(); });
            Thread.Sleep(1100); // the path is searched at most once a second
            var again = tracker.CurrentRegion();
            Assert.True(again.HasValue);
            Assert.Equal(moved.Value.Width, again.Value.Width);

            // Minimized: not visible.
            Ui(() => _window.WindowState = WindowState.Minimized);
            Assert.Null(tracker.CurrentRegion());
            Ui(() => _window.WindowState = WindowState.Normal);
            Assert.NotNull(tracker.CurrentRegion());

            // Hidden component (collapsed, like an inactive workspace).
            Ui(() => { _views.Visibility = Visibility.Collapsed; _window.UpdateLayout(); });
            Assert.Null(tracker.CurrentRegion());
        }

        [Fact]
        public void OverlayCandidatesStopAtTheRootAndNeverThrow()
        {
            // The window's root (its template border) is as large as the content below it: the case that
            // walked past the root to the window and crashed the Smart Client.
            var result = Ui(() =>
            {
                var overlay = new SelectionOverlay(_window, (a, b, c) => { }, () => { }, false);
                var root = SourceTracker.ClientRoot(_window);
                var m = typeof(SelectionOverlay).GetMethod("CandidatesAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var lists = new System.Collections.Generic.List<System.Collections.Generic.List<FrameworkElement>>();
                foreach (var p in new[] { new Point(600, 300), new Point(200, 300), new Point(400, 30), new Point(1, 1), new Point(799, 599) })
                    lists.Add((System.Collections.Generic.List<FrameworkElement>)m.Invoke(overlay, new object[] { p }));
                return (root, lists);
            });
            foreach (var list in result.lists)
            {
                Assert.NotEmpty(list);
                // Never above the root; the last one covers the whole window (the root or a child of the same size).
                Assert.DoesNotContain(list, fe => fe is Window);
                Assert.All(list, fe => Assert.True(ReferenceEquals(fe, result.root) || Ui(() => result.root.IsAncestorOf(fe))));
                var last = list[list.Count - 1];
                Assert.Equal(Ui(() => result.root.ActualWidth), Ui(() => last.ActualWidth), 1);
                Assert.Equal(Ui(() => result.root.ActualHeight), Ui(() => last.ActualHeight), 1);
            }
            // Over the right half: the half itself (50 %), the view grid, then the root.
            var right = Ui(() => (FrameworkElement)_views.Children[1]);
            Assert.Same(right, result.lists[0][0]);
        }

        [Fact]
        public void AreaAndWindowFollowTheWindow()
        {
            var tracker = new SourceTracker();
            tracker.SetSource(new SourceSpec { Kind = SourceKind.Area, Area = new RelRect(0.5, 0.5, 0.25, 0.25) }, _window);
            var client = Ui(() => NativeWindows.PhysicalClientRect(new System.Windows.Interop.WindowInteropHelper(_window).Handle));
            var area = tracker.CurrentRegion().Value;
            Assert.InRange(area.X, client.X + client.Width / 2 - 1, client.X + client.Width / 2 + 1);
            Assert.InRange(area.Width, client.Width / 4 - 1, client.Width / 4 + 1);

            tracker.SetSource(new SourceSpec { Kind = SourceKind.Window }, _window);
            Assert.Equal(client, tracker.CurrentRegion().Value);
        }

        [Fact]
        public void CapturedComponentShowsItsOwnColour()
        {
            var tracker = new SourceTracker();
            var right = Ui(() => (FrameworkElement)_views.Children[1]);
            var spec = Ui(() => new SourceSpec { Kind = SourceKind.Component, Path = ComponentPath.Build(WpfTree.Instance, SourceTracker.ClientRoot(_window), right, WpfTree.Parent) });
            tracker.SetSource(spec, _window, right);
            Ui(() => { _window.Topmost = true; _window.Activate(); });
            Thread.Sleep(300);

            var region = tracker.CurrentRegion().Value;
            using (var cap = new RegionCapture(_out.WriteLine))
            {
                CapturedFrame f = default;
                // DXGI may need a moment for the first picture after the window appeared.
                for (int i = 0; i < 10 && !cap.Capture(region, out f); i++) Thread.Sleep(100);
                Assert.True(f.Width > 0);
                unsafe
                {
                    var p = (byte*)f.Pixels + (f.Height / 2) * f.Stride + (f.Width / 2) * 4;
                    _out.WriteLine($"centre BGRA {p[0]} {p[1]} {p[2]} via {cap.Method}");
                    Assert.True(p[0] > 200 && p[1] < 50 && p[2] < 50, "the centre of the right part is blue");
                }
            }
        }
    }
}
