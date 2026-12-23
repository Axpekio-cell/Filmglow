using OpenRevelare.Core;
using OpenRevelare.Gui.Services;
using OpenRevelare.Gui.ViewModels;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class ZoomWorkflowTests
{
    [Theory]
    [InlineData(0, -0.01, -0.01)]
    [InlineData(1.21, 0.1, 1.31)]
    [InlineData(-1.21, 1, -0.21)]
    [InlineData(14.99, 0.1, 15)]
    [InlineData(-15, -0.01, -15)]
    [InlineData(1.23, 0, 0)]
    public void Straightening_preserves_hundredths_and_limits(double start, double delta, double expected)
    {
        Assert.Equal(expected, MainViewModel.SteppedAngle(start, delta));
    }

    [Fact]
    public void Fine_steps_cancel_without_residual_rotation()
    {
        double angle = 0;
        for (int i = 0; i < 100; i++) angle = MainViewModel.SteppedAngle(angle, .01);
        Assert.Equal(1, angle);
        for (int i = 0; i < 10; i++) angle = MainViewModel.SteppedAngle(angle, -.1);
        Assert.Equal(0, angle);
    }

    [Fact]
    public void Only_the_same_view_of_an_unchanged_frame_can_share_a_request()
    {
        string path = Path.Combine(TestDataIsolation.Root, $"zoom-{Guid.NewGuid():N}.tif");
        File.WriteAllText(path, "stamp");
        try
        {
            var roi = new RegionRender.Roi(.25, .25, .5, .5);
            var request = new MainViewModel.DetailRequest(3, roi, SourceStamp.Capture(path));
            Assert.True(request.Matches(3, roi, path));
            Assert.False(request.Matches(4, roi, path));
            Assert.False(request.Matches(3, roi with { X = .2 }, path));
            File.AppendAllText(path, "changed");
            Assert.False(request.Matches(3, roi, path));
        }
        finally { File.Delete(path); }
    }
}
