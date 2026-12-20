using GPhotosSyncer.Core;
using Xunit;

namespace GPhotosSyncer.Core.Tests;

public sealed class TakeoutLocatorTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gpsync_tests_locator_" + Guid.NewGuid().ToString("N"));

    public TakeoutLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("Google Fotos")]
    [InlineData("Google Photos")]
    public void FindPhotoBase_DetectsNestedTakeoutFolder(string photoDirName)
    {
        var part = Path.Combine(_root, "takeout-001");
        var expected = Path.Combine(part, "Takeout", photoDirName);
        Directory.CreateDirectory(expected);

        Assert.Equal(expected, TakeoutLocator.FindPhotoBase(part + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void FindPhotoBase_DetectsDirectPhotoFolderAndSelf()
    {
        var direct = Path.Combine(_root, "direct");
        var photos = Path.Combine(direct, "Google Fotos");
        Directory.CreateDirectory(photos);

        Assert.Equal(photos, TakeoutLocator.FindPhotoBase(direct));
        Assert.Equal(photos, TakeoutLocator.FindPhotoBase(photos));
    }

    [Fact]
    public void FindPhotoBase_ReturnsNullForUnrecognizedFolder()
    {
        var custom = Path.Combine(_root, "custom");
        Directory.CreateDirectory(custom);

        Assert.Null(TakeoutLocator.FindPhotoBase(custom));
    }

    [Fact]
    public void Resolve_ReturnsInputForCustomLayoutAndNullWhenMissing()
    {
        var custom = Path.Combine(_root, "custom");
        Directory.CreateDirectory(custom);

        Assert.Equal(custom, TakeoutLocator.Resolve(custom + Path.DirectorySeparatorChar));
        Assert.Null(TakeoutLocator.Resolve(Path.Combine(_root, "does-not-exist")));
    }
}
