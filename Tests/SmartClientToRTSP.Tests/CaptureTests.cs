using SmartClientToRTSP.Core;
using SmartClientToRTSP.Media;
using Xunit;
using Xunit.Abstractions;

namespace SmartClientToRTSP.Tests
{
    /// <summary>Needs a desktop: runs in an interactive session (not on a build agent without one).</summary>
    public class CaptureTests
    {
        private readonly ITestOutputHelper _out;
        public CaptureTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void CapturesARegionOfTheScreenRepeatedly()
        {
            var monitor = RegionCapture.MonitorFor(new IntRect(10, 10, 2, 2));
            Assert.False(monitor.IsEmpty);
            using (var cap = new RegionCapture(_out.WriteLine))
            {
                var region = new IntRect(monitor.X + 100, monitor.Y + 50, 640, 360);
                for (int i = 0; i < 5; i++)
                {
                    Assert.True(cap.Capture(region, out var frame));
                    Assert.Equal(640, frame.Width);
                    Assert.Equal(360, frame.Height);
                    Assert.True(frame.Stride >= 640 * 4);
                }
                _out.WriteLine("Method: " + cap.Method);

                // Moving the region, and a region hanging over the monitor's edge (cut to the monitor).
                Assert.True(cap.Capture(new IntRect(monitor.X + 200, monitor.Y + 80, 640, 360), out _));
                Assert.True(cap.Capture(new IntRect(monitor.Right - 100, monitor.Y, 300, 200), out var cut));
                Assert.Equal(100, cut.Width);
            }
        }

        [Fact]
        public void NothingOffScreen()
        {
            using (var cap = new RegionCapture(null))
                Assert.False(cap.Capture(new IntRect(-100000, -100000, 100, 100), out _));
        }
    }
}
