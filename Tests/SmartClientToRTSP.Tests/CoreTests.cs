using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using SmartClientToRTSP.Core;
using Xunit;

namespace SmartClientToRTSP.Tests
{
    public class SelectionTests
    {
        [Theory]
        [InlineData(1000, 1000, true)]   // whole window
        [InlineData(1000, 300, true)]    // 30 % exactly
        [InlineData(1000, 299, false)]
        [InlineData(500, 500, false)]    // a tile of a 2x2 view: 25 %
        [InlineData(200, 1000, false)]   // full-height sidebar, 20 % wide
        [InlineData(120, 30, false)]     // a button
        public void ThirtyPercentOfTheWindowArea(double w, double h, bool ok)
        {
            Assert.Equal(ok, SelectionRules.IsSelectableComponent(w, h, 1000, 1000));
        }

        [Fact]
        public void RelativeRectMapsOntoThePhysicalWindow()
        {
            var rel = RelRect.Of(100, 50, 400, 300, 1000, 500); // in window units
            // The same window on a 150 % monitor: 1500 x 750 pixels at 3000,200.
            Assert.Equal(new IntRect(3150, 275, 600, 450), rel.On(new IntRect(3000, 200, 1500, 750)));
            Assert.Equal(new IntRect(0, 0, 1920, 1080), RelRect.Full.On(new IntRect(0, 0, 1920, 1080)));
        }

        [Fact]
        public void RelativeRectIsKeptInsideTheWindow()
        {
            var r = RelRect.Of(-50, 900, 300, 300, 1000, 1000);
            Assert.Equal(0, r.X);
            Assert.Equal(0.25, r.Width, 6);
            Assert.Equal(0.1, r.Height, 6);
        }
    }

    public class ComponentPathTests
    {
        private sealed class Node
        {
            public string Type, Name;
            public Node Parent;
            public List<Node> Kids = new List<Node>();

            public Node Add(string type, string name = "")
            {
                var n = new Node { Type = type, Name = name, Parent = this };
                Kids.Add(n);
                return n;
            }
        }

        private sealed class Tree : ITreeNode<Node>
        {
            public string TypeName(Node n) => n.Type;
            public string Name(Node n) => n.Name;
            public IEnumerable<Node> Children(Node n) => n.Kids;
        }

        private static readonly Tree T = new Tree();

        private static (Node root, Node tile2) Sample()
        {
            var root = new Node { Type = "Window" };
            var grid = root.Add("Grid");
            grid.Add("Toolbar", "top");
            var views = grid.Add("ViewGrid", "views");
            views.Add("ViewItem");
            var tile2 = views.Add("ViewItem");
            views.Add("ViewItem");
            return (root, tile2);
        }

        [Fact]
        public void BuildsAndResolvesTheSameNode()
        {
            var (root, tile2) = Sample();
            var path = ComponentPath.Build(T, root, tile2, n => n.Parent);
            Assert.Equal("Grid[0]/ViewGrid#views[0]/ViewItem[1]", string.Join("/", path));
            Assert.Same(tile2, ComponentPath.Resolve(T, root, path));
        }

        [Fact]
        public void ResolvesInARebuiltTree()
        {
            var (root, tile2) = Sample();
            var path = ComponentPath.Build(T, root, tile2, n => n.Parent);
            // After a workspace switch the elements are new objects with the same structure.
            var (root2, tile2b) = Sample();
            Assert.Same(tile2b, ComponentPath.Resolve(T, root2, path));
        }

        [Fact]
        public void FallsBackToTheLastSiblingWhenThereAreFewer()
        {
            var (root, _) = Sample();
            var views = root.Kids[0].Kids[1];
            var path = ComponentPath.Build(T, root, views.Kids[2], n => n.Parent);
            views.Kids.RemoveAt(2);
            Assert.Same(views.Kids[1], ComponentPath.Resolve(T, root, path));
        }

        [Fact]
        public void FailsWhenTheStructureChanged()
        {
            var (root, tile2) = Sample();
            var path = ComponentPath.Build(T, root, tile2, n => n.Parent);
            root.Kids[0].Kids[1].Name = "other";
            Assert.Null(ComponentPath.Resolve(T, root, path));
        }

        [Fact]
        public void NullWhenNotBelowTheRoot()
        {
            var (root, _) = Sample();
            var (other, tile) = Sample();
            Assert.Null(ComponentPath.Build(T, root, tile, n => n.Parent));
        }
    }

    public class SettingsTests
    {
        [Fact]
        public void RoundTripsWithAnEncryptedPassword()
        {
            var path = Path.Combine(Path.GetTempPath(), "sctr-" + Guid.NewGuid().ToString("N"), "settings.xml");
            try
            {
                var s = new StreamSettings
                {
                    Port = 9554, Username = "viewer", Password = "pa55 wörd", AllowBasic = false,
                    Resolution = OutputResolution.Uhd4K, Quality = StreamQuality.High, Fps = 25, Fit = FitMode.CropToFill,
                    HotkeyKey = Key.R, HotkeyModifiers = ModifierKeys.Control | ModifierKeys.Shift,
                    Source = new SourceSpec
                    {
                        Kind = SourceKind.Component, MainWindow = false, WindowTitle = "Floating", WindowIndex = 1,
                        Area = new RelRect(0.1, 0.2, 0.5, 0.6), Description = "Component: ViewItem",
                        Path = new List<PathSegment> { new PathSegment { Type = "Grid", Name = "", Index = 0 } },
                    },
                };
                s.Save(path);
                Assert.DoesNotContain("pa55", File.ReadAllText(path));

                var l = StreamSettings.Load(path);
                Assert.Equal("pa55 wörd", l.Password);
                Assert.Equal(9554, l.Port);
                Assert.False(l.AllowBasic);
                Assert.Equal(OutputResolution.Uhd4K, l.Resolution);
                Assert.Equal(StreamQuality.High, l.Quality);
                Assert.Equal(25, l.Fps);
                Assert.Equal(FitMode.CropToFill, l.Fit);
                Assert.Equal("Ctrl+Shift+R", StreamSettings.FormatHotkey(l.HotkeyModifiers, l.HotkeyKey));
                Assert.Equal(SourceKind.Component, l.Source.Kind);
                Assert.False(l.Source.MainWindow);
                Assert.Equal(1, l.Source.WindowIndex);
                Assert.Equal(0.6, l.Source.Area.Height, 9);
                Assert.Equal("Grid", l.Source.Path.Single().Type);

                s.Fps = 10;
                s.Save(path); // replaces the existing file
                Assert.Equal(10, StreamSettings.Load(path).Fps);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), true);
            }
        }

        [Fact]
        public void DefaultsMatchTheAgreedValues()
        {
            var s = StreamSettings.Load(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid() + ".xml"));
            Assert.Equal(8554, s.Port);
            Assert.Equal(OutputResolution.FullHd, s.Resolution);
            Assert.Equal(StreamQuality.Medium, s.Quality);
            Assert.Equal(15, s.Fps);
            Assert.Equal(FitMode.BlackBars, s.Fit);
            Assert.Equal("Ctrl+S", StreamSettings.FormatHotkey(s.HotkeyModifiers, s.HotkeyKey));
            Assert.Equal(SourceKind.None, s.Source.Kind);
            Assert.NotNull(s.Problem()); // no password yet: the server must not start
        }

        [Fact]
        public void ProblemsAreFound()
        {
            var s = new StreamSettings { Username = "a", Password = "b" };
            Assert.Null(s.Problem());
            s.Username = "a:b";
            Assert.NotNull(s.Problem());
            s.Username = "a";
            s.Port = 50100;
            Assert.NotNull(s.Problem());
        }

        [Fact]
        public void DamagedFileGivesDefaults()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "<not xml");
                Assert.Equal(8554, StreamSettings.Load(path).Port);
            }
            finally { File.Delete(path); }
        }
    }
}
