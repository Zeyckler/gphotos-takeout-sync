using GPhotosSyncer.Core;
using Xunit;

namespace GPhotosSyncer.Core.Tests;

public sealed class ByteFormatTests
{
    [Theory]
    [InlineData(0, 0, "B")]
    [InlineData(512, 512, "B")]
    [InlineData(1024, 1, "KB")]
    [InlineData(1536, 1.5, "KB")]
    [InlineData(1024L * 1024, 1, "MB")]
    [InlineData(1024L * 1024 * 1024, 1, "GB")]
    [InlineData(1024L * 1024 * 1024 * 1024, 1, "TB")]
    public void Humanize_FormatsExpectedUnits(long bytes, double expectedValue, string expectedUnit)
    {
        var expected = $"{expectedValue:0.##} {expectedUnit}";
        Assert.Equal(expected, ByteFormat.Humanize(bytes));
    }
}
