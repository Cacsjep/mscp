using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace SmartClientToRTSP.Core
{
    public enum SourceKind { None, Window, Area, Component }

    /// <summary>A rectangle as fractions (0..1) of a window's inner area, so it survives moves, resizes and DPI changes.</summary>
    public struct RelRect
    {
        public double X, Y, Width, Height;

        public RelRect(double x, double y, double w, double h)
        {
            X = x; Y = y; Width = w; Height = h;
        }

        public static readonly RelRect Full = new RelRect(0, 0, 1, 1);

        public double Area => Width * Height;

        public static RelRect Of(double x, double y, double w, double h, double totalW, double totalH)
        {
            if (totalW <= 0 || totalH <= 0) return default;
            return new RelRect(x / totalW, y / totalH, w / totalW, h / totalH).Clamp();
        }

        public RelRect Clamp()
        {
            double x = Math.Max(0, Math.Min(1, X)), y = Math.Max(0, Math.Min(1, Y));
            double r = Math.Max(x, Math.Min(1, X + Width)), b = Math.Max(y, Math.Min(1, Y + Height));
            return new RelRect(x, y, r - x, b - y);
        }

        /// <summary>Maps onto a pixel rectangle (e.g. the window's inner area on screen).</summary>
        public IntRect On(IntRect outer)
        {
            int l = outer.X + (int)Math.Round(X * outer.Width);
            int t = outer.Y + (int)Math.Round(Y * outer.Height);
            int r = outer.X + (int)Math.Round((X + Width) * outer.Width);
            int b = outer.Y + (int)Math.Round((Y + Height) * outer.Height);
            return new IntRect(l, t, r - l, b - t);
        }
    }

    public static class SelectionRules
    {
        /// <summary>A component must cover at least this share of its window's area (no buttons and small controls).</summary>
        public const double MinComponentShare = 0.30;

        /// <summary>An area must be at least this many window units wide and high.</summary>
        public const double MinAreaSize = 32;

        public static bool IsSelectableComponent(double width, double height, double windowWidth, double windowHeight)
        {
            if (width <= 0 || height <= 0 || windowWidth <= 0 || windowHeight <= 0) return false;
            return width * height >= MinComponentShare * windowWidth * windowHeight - 0.5;
        }
    }

    /// <summary>One step in the path from a window's root to a component.</summary>
    public sealed class PathSegment
    {
        public string Type;
        public string Name;
        /// <summary>Position among the siblings with the same type and name.</summary>
        public int Index;

        public override string ToString() => $"{Type}{(string.IsNullOrEmpty(Name) ? "" : "#" + Name)}[{Index}]";
    }

    /// <summary>A node of a UI tree, so the path logic can be tested without WPF.</summary>
    public interface ITreeNode<T> where T : class
    {
        string TypeName(T node);
        string Name(T node);
        IEnumerable<T> Children(T node);
    }

    public static class ComponentPath
    {
        /// <summary>The path from <paramref name="root"/> down to <paramref name="target"/>; null if it isn't below the root.</summary>
        public static List<PathSegment> Build<T>(ITreeNode<T> tree, T root, T target, Func<T, T> parent) where T : class
        {
            var chain = new List<T>();
            for (var n = target; n != null; n = parent(n))
            {
                chain.Add(n);
                if (ReferenceEquals(n, root)) break;
            }
            if (chain.Count == 0 || !ReferenceEquals(chain[chain.Count - 1], root)) return null;
            chain.Reverse();

            var path = new List<PathSegment>();
            for (int i = 1; i < chain.Count; i++)
            {
                var node = chain[i];
                var type = tree.TypeName(node);
                var name = tree.Name(node) ?? "";
                int index = 0;
                foreach (var sibling in tree.Children(chain[i - 1]))
                {
                    if (ReferenceEquals(sibling, node)) break;
                    if (tree.TypeName(sibling) == type && (tree.Name(sibling) ?? "") == name) index++;
                }
                path.Add(new PathSegment { Type = type, Name = name, Index = index });
            }
            return path;
        }

        /// <summary>
        /// Finds the node at <paramref name="path"/> below <paramref name="root"/>. Each step needs the same type
        /// and name; when the exact position is gone (fewer siblings than before), the last one with that type
        /// and name is taken. Returns null when a step can't be matched.
        /// </summary>
        public static T Resolve<T>(ITreeNode<T> tree, T root, IReadOnlyList<PathSegment> path) where T : class
        {
            var node = root;
            foreach (var seg in path)
            {
                T exact = null, last = null;
                int index = 0;
                foreach (var child in tree.Children(node))
                {
                    if (tree.TypeName(child) != seg.Type || (tree.Name(child) ?? "") != (seg.Name ?? "")) continue;
                    if (index == seg.Index) exact = child;
                    last = child;
                    index++;
                }
                node = exact ?? last;
                if (node == null) return null;
            }
            return node;
        }

        public static XElement ToXml(IEnumerable<PathSegment> path)
            => new XElement("Path", path.Select(s => new XElement("Step",
                new XAttribute("type", s.Type ?? ""),
                new XAttribute("name", s.Name ?? ""),
                new XAttribute("index", s.Index.ToString(CultureInfo.InvariantCulture)))));

        public static List<PathSegment> FromXml(XElement e)
            => e?.Elements("Step").Select(s => new PathSegment
            {
                Type = (string)s.Attribute("type") ?? "",
                Name = (string)s.Attribute("name") ?? "",
                Index = int.TryParse((string)s.Attribute("index"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : 0,
            }).ToList() ?? new List<PathSegment>();
    }

    /// <summary>What is streamed: a Smart Client window, an area of it, or a component in it.</summary>
    public sealed class SourceSpec
    {
        public SourceKind Kind = SourceKind.None;
        /// <summary>The window: the main window, or a floating window found by its title and position among windows with that title.</summary>
        public bool MainWindow = true;
        public string WindowTitle = "";
        public int WindowIndex;
        /// <summary>For an area: its place in the window.</summary>
        public RelRect Area = RelRect.Full;
        /// <summary>For a component: its path from the window's root.</summary>
        public List<PathSegment> Path = new List<PathSegment>();
        /// <summary>Shown to the user, e.g. "Component: ViewItem in Main window".</summary>
        public string Description = "";

        public XElement ToXml()
        {
            var inv = CultureInfo.InvariantCulture;
            return new XElement("Source",
                new XAttribute("kind", Kind.ToString()),
                new XElement("MainWindow", MainWindow),
                new XElement("WindowTitle", WindowTitle ?? ""),
                new XElement("WindowIndex", WindowIndex),
                new XElement("Area",
                    new XAttribute("x", Area.X.ToString("R", inv)), new XAttribute("y", Area.Y.ToString("R", inv)),
                    new XAttribute("w", Area.Width.ToString("R", inv)), new XAttribute("h", Area.Height.ToString("R", inv))),
                ComponentPath.ToXml(Path),
                new XElement("Description", Description ?? ""));
        }

        public static SourceSpec FromXml(XElement e)
        {
            var s = new SourceSpec();
            if (e == null) return s;
            Enum.TryParse((string)e.Attribute("kind"), out s.Kind);
            s.MainWindow = (bool?)e.Element("MainWindow") ?? true;
            s.WindowTitle = (string)e.Element("WindowTitle") ?? "";
            s.WindowIndex = (int?)e.Element("WindowIndex") ?? 0;
            var a = e.Element("Area");
            if (a != null)
            {
                double D(string n) => double.TryParse((string)a.Attribute(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
                s.Area = new RelRect(D("x"), D("y"), D("w"), D("h")).Clamp();
                if (s.Area.Area <= 0) s.Area = RelRect.Full;
            }
            s.Path = ComponentPath.FromXml(e.Element("Path"));
            s.Description = (string)e.Element("Description") ?? "";
            return s;
        }
    }
}
