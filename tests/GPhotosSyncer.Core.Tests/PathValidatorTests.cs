using GPhotosSyncer.Core;
using Xunit;

namespace GPhotosSyncer.Core.Tests;

public sealed class PathValidatorTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gpsync_tests_paths_" + Guid.NewGuid().ToString("N"));

    public PathValidatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void FindOverlap_DetectsSameDirectory()
    {
        var dir = Path.Combine(_root, "Photos");
        var result = PathValidator.FindOverlap([dir], dir + Path.DirectorySeparatorChar);

        Assert.NotNull(result);
        Assert.Equal(PathOverlapKind.SameDirectory, result.Kind);
    }

    [Fact]
    public void FindOverlap_DetectsDestinationInsideSource()
    {
        var src = Path.Combine(_root, "Takeout");
        var dest = Path.Combine(src, "Sub", "Dest");
        var result = PathValidator.FindOverlap([src], dest);

        Assert.NotNull(result);
        Assert.Equal(PathOverlapKind.DestinationInsideSource, result.Kind);
    }

    [Fact]
    public void FindOverlap_DetectsSourceInsideDestination()
    {
        var dest = Path.Combine(_root, "Backup");
        var src = Path.Combine(dest, "Takeout");
        var result = PathValidator.FindOverlap([src], dest);

        Assert.NotNull(result);
        Assert.Equal(PathOverlapKind.SourceInsideDestination, result.Kind);
    }

    [Fact]
    public void FindOverlap_DoesNotFalsePositiveOnSiblingPrefix()
    {
        var src = Path.Combine(_root, "Photos");
        var dest = Path.Combine(_root, "Photos2");

        Assert.Null(PathValidator.FindOverlap([src], dest));
    }

    [Fact]
    public void ThrowIfOverlapping_ThrowsPathOverlapException()
    {
        var dir = Path.Combine(_root, "Photos");
        var ex = Assert.Throws<PathOverlapException>(() => PathValidator.ThrowIfOverlapping([dir], dir));
        Assert.Equal(PathOverlapKind.SameDirectory, ex.Overlap.Kind);
    }
}
