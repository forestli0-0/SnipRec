using SnipRec.Native;

namespace SnipRec.Tests;

public class PhysicalRectTests
{
    [Theory]
    [InlineData(101, 53, 16, 100, 52)]
    [InlineData(6, 1, 17, 18, 18)]
    [InlineData(16, 32, 16, 16, 32)]
    public void VideoAlignmentPreservesOrigin(int width, int height, int minimum, int w, int h)
    {
        var rect = new PhysicalRect(-1901, -27, width, height);
        Assert.Equal(new PhysicalRect(-1901, -27, w, h), rect.AlignEvenForVideo(minimum));
    }

    [Fact]
    public void ClampIntersectsAcrossMonitorOrigins()
    {
        var bounds = new PhysicalRect(-1920, -100, 3840, 1180);
        Assert.Equal(new PhysicalRect(-1920, -100, 2020, 1180),
            new PhysicalRect(-2000, -200, 2100, 1500).ClampTo(bounds));
        Assert.True(new PhysicalRect(1920, 0, 10, 10).ClampTo(bounds).IsEmpty);
    }

    [Fact]
    public void ContainmentUsesHalfOpenEdges()
    {
        var rect = new PhysicalRect(-3, -2, 5, 4);
        Assert.True(rect.Contains(-3, -2));
        Assert.True(rect.Contains(1, 1));
        Assert.False(rect.Contains(2, 1));
        Assert.False(rect.Contains(-3, 2));
        Assert.False(rect.Contains(-4, 0));
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(8, 0)]
    [InlineData(-1, 8)]
    public void EmptyRectanglesRemainEmpty(int width, int height)
    {
        var rect = new PhysicalRect(0, 0, width, height);
        Assert.True(rect.IsEmpty);
        Assert.False(rect.Contains(0, 0));
        Assert.Equal(rect, rect.AlignEvenForVideo());
    }
}
