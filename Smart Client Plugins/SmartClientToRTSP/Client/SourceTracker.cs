using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SmartClientToRTSP.Core;

namespace SmartClientToRTSP.Client
{
    /// <summary>The WPF visual tree for <see cref="ComponentPath"/>.</summary>
    internal sealed class WpfTree : ITreeNode<DependencyObject>
    {
        public static readonly WpfTree Instance = new WpfTree();

        public string TypeName(DependencyObject node) => node.GetType().FullName;

        public string Name(DependencyObject node) => (node as FrameworkElement)?.Name ?? "";

        public IEnumerable<DependencyObject> Children(DependencyObject node)
        {
            if (!(node is Visual) && !(node is System.Windows.Media.Media3D.Visual3D)) yield break;
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++) yield return VisualTreeHelper.GetChild(node, i);
        }

        public static DependencyObject Parent(DependencyObject node)
            => node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : null;
    }

    /// <summary>
    /// Follows the selected source and tells, for every picture, where it is on screen in physical pixels,
    /// or that it is not visible (window minimized, other workspace, component gone). A component that was
    /// rebuilt (workspace switch, Smart Client restart) is found again by its path.
    /// </summary>
    internal sealed class SourceTracker
    {
        private static readonly TimeSpan ResolveInterval = TimeSpan.FromSeconds(1);

        private readonly object _lock = new object();
        private SourceSpec _spec = new SourceSpec();
        private WeakReference<Window> _window;
        private WeakReference<FrameworkElement> _element;
        private DateTime _nextResolve = DateTime.MinValue;

        public SourceSpec Spec
        {
            get { lock (_lock) return _spec; }
        }

        /// <summary>Sets a new source. <paramref name="window"/> and <paramref name="element"/> are known when the user just picked it.</summary>
        public void SetSource(SourceSpec spec, Window window = null, FrameworkElement element = null)
        {
            lock (_lock)
            {
                _spec = spec ?? new SourceSpec();
                _window = window != null ? new WeakReference<Window>(window) : null;
                _element = element != null ? new WeakReference<FrameworkElement>(element) : null;
                _nextResolve = DateTime.MinValue;
            }
        }

        /// <summary>Where the source is on screen now; null when nothing is selected or it is not visible.</summary>
        public IntRect? CurrentRegion()
        {
            SourceSpec spec;
            lock (_lock) spec = _spec;
            if (spec.Kind == SourceKind.None) return null;

            var window = FindWindow(spec);
            if (window == null) return null;
            try
            {
                var op = window.Dispatcher.InvokeAsync(() => RegionOnUiThread(spec, window), DispatcherPriority.Send);
                if (op.Wait(TimeSpan.FromMilliseconds(300)) != DispatcherOperationStatus.Completed) return null;
                return op.Result;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private IntRect? RegionOnUiThread(SourceSpec spec, Window window)
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) return null;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (NativeWindows.IsMinimized(hwnd)) return null;
            var client = NativeWindows.PhysicalClientRect(hwnd);
            if (client.IsEmpty) return null;
            var root = ClientRoot(window);
            if (root == null || root.ActualWidth <= 0 || root.ActualHeight <= 0) return null;

            switch (spec.Kind)
            {
                case SourceKind.Window:
                    return client;
                case SourceKind.Area:
                    return spec.Area.On(client);
                case SourceKind.Component:
                    var element = FindElement(spec, root);
                    if (element == null) return null;
                    var rel = RelativeTo(element, root);
                    if (rel == null) return null;
                    return rel.Value.On(client);
                default:
                    return null;
            }
        }

        /// <summary>The element that fills the window's inner area (the window's first visual child).</summary>
        public static FrameworkElement ClientRoot(Window window)
            => VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;

        /// <summary>The element's place as fractions of the root; null when it is not shown.</summary>
        public static RelRect? RelativeTo(FrameworkElement element, FrameworkElement root)
        {
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return null;
            if (!root.IsAncestorOf(element) && !ReferenceEquals(root, element)) return null;
            var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            var rel = RelRect.Of(bounds.X, bounds.Y, bounds.Width, bounds.Height, root.ActualWidth, root.ActualHeight);
            return rel.Area > 0 ? rel : (RelRect?)null;
        }

        private FrameworkElement FindElement(SourceSpec spec, FrameworkElement root)
        {
            FrameworkElement element = null;
            lock (_lock) _element?.TryGetTarget(out element);
            if (element != null && element.IsVisible && root.IsAncestorOf(element)) return element;

            // Gone or hidden: look for it again by its path, at most once a second.
            lock (_lock)
            {
                if (DateTime.UtcNow < _nextResolve) return null;
                _nextResolve = DateTime.UtcNow + ResolveInterval;
            }
            var found = ComponentPath.Resolve(WpfTree.Instance, root, spec.Path) as FrameworkElement;
            if (found == null || !found.IsVisible) return null;
            lock (_lock) _element = new WeakReference<FrameworkElement>(found);
            return found;
        }

        private Window FindWindow(SourceSpec spec)
        {
            Window w = null;
            lock (_lock) _window?.TryGetTarget(out w);
            if (w != null && IsOpen(w)) return w;

            var app = Application.Current;
            if (app == null) return null;
            try
            {
                w = app.Dispatcher.Invoke(() =>
                {
                    if (spec.MainWindow) return app.MainWindow;
                    return app.Windows.OfType<Window>()
                        .Where(x => x != app.MainWindow && (x.Title ?? "") == (spec.WindowTitle ?? ""))
                        .Skip(spec.WindowIndex).FirstOrDefault();
                }, DispatcherPriority.Send, System.Threading.CancellationToken.None, TimeSpan.FromMilliseconds(300));
            }
            catch (Exception)
            {
                return null;
            }
            if (w != null)
                lock (_lock) _window = new WeakReference<Window>(w);
            return w;
        }

        private static bool IsOpen(Window w)
        {
            try
            {
                return w.Dispatcher.Invoke(() => PresentationSource.FromVisual(w) != null,
                    DispatcherPriority.Send, System.Threading.CancellationToken.None, TimeSpan.FromMilliseconds(300));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Builds the description of a window for the settings: main window, or a floating one by title and position.</summary>
        public static void DescribeWindow(Window window, SourceSpec spec)
        {
            var app = Application.Current;
            // MainWindow belongs to the application's thread; the window may run on its own thread.
            var main = app == null ? null : app.Dispatcher.CheckAccess() ? app.MainWindow : app.Dispatcher.Invoke(() => app.MainWindow);
            spec.MainWindow = app != null && ReferenceEquals(window, main);
            spec.WindowTitle = spec.MainWindow ? "" : (window.Title ?? "");
            spec.WindowIndex = 0;
            if (!spec.MainWindow && app != null && app.Dispatcher.CheckAccess())
            {
                var same = app.Windows.OfType<Window>().Where(x => x != app.MainWindow && (x.Title ?? "") == spec.WindowTitle).ToList();
                spec.WindowIndex = Math.Max(0, same.IndexOf(window));
            }
        }
    }
}
