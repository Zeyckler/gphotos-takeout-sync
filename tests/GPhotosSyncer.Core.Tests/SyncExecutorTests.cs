using GPhotosSyncer.Core;
using Xunit;

namespace GPhotosSyncer.Core.Tests;

public sealed class SyncExecutorTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gpsync_tests_exec_" + Guid.NewGuid().ToString("N"));
    readonly string _src;
    readonly string _dest;

    public SyncExecutorTests()
    {
        _src = Path.Combine(_root, "src");
        _dest = Path.Combine(_root, "dest");
        Directory.CreateDirectory(_src);
        Directory.CreateDirectory(_dest);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public async Task ExecuteAsync_CopiesFilesPreservesTimestampAndQuarantinesOrphans()
    {
        var ts = new DateTime(2023, 8, 15, 10, 30, 0, DateTimeKind.Utc);
        var relNew = Path.Combine("Fotos de 2023", "new.jpg");
        var srcFile = Path.Combine(_src, relNew);
        Directory.CreateDirectory(Path.GetDirectoryName(srcFile)!);
        await File.WriteAllTextAsync(srcFile, "hello-photo", TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(srcFile, ts);

        var relOrphan = Path.Combine("Fotos de 2023", "orphan.jpg");
        var destOrphan = Path.Combine(_dest, relOrphan);
        Directory.CreateDirectory(Path.GetDirectoryName(destOrphan)!);
        await File.WriteAllTextAsync(destOrphan, "old-orphan", TestContext.Current.CancellationToken);

        var relProtected = Path.Combine("Photos from 2020", "keep.jpg");
        var destProtected = Path.Combine(_dest, relProtected);
        Directory.CreateDirectory(Path.GetDirectoryName(destProtected)!);
        await File.WriteAllTextAsync(destProtected, "protected", TestContext.Current.CancellationToken);

        var opts = new SyncOptions { Deletion = DeletionMode.Quarantine, MaxParallelCopies = 2 };
        var plan = new SyncPlanner(opts).Build([_src], _dest, ct: TestContext.Current.CancellationToken);

        var result = await new SyncExecutor(opts).ExecuteAsync(plan, _dest, ct: TestContext.Current.CancellationToken);

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Copied);
        Assert.Equal(1, result.Quarantined);

        var copiedDest = Path.Combine(_dest, relNew);
        Assert.True(File.Exists(copiedDest));
        Assert.Equal("hello-photo", await File.ReadAllTextAsync(copiedDest, TestContext.Current.CancellationToken));
        Assert.Equal(ts, File.GetLastWriteTimeUtc(copiedDest));
        Assert.False(File.Exists(copiedDest + ".synctmp"));

        // Orphan moved to _SyncTrash_*, protected file untouched
        Assert.False(File.Exists(destOrphan));
        Assert.True(File.Exists(destProtected));
        var trashDirs = Directory.GetDirectories(_dest, "_SyncTrash_*");
        var trashDir = Assert.Single(trashDirs);
        Assert.True(File.Exists(Path.Combine(trashDir, relOrphan)));
    }

    [Fact]
    public async Task ExecuteAsync_RespectsCancellationToken()
    {
        var rel = Path.Combine("Fotos de 2024", "a.jpg");
        var srcFile = Path.Combine(_src, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(srcFile)!);
        await File.WriteAllTextAsync(srcFile, "data", TestContext.Current.CancellationToken);

        var plan = new SyncPlanner(new SyncOptions()).Build([_src], _dest, ct: TestContext.Current.CancellationToken);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SyncExecutor(new SyncOptions()).ExecuteAsync(plan, _dest, ct: cts.Token));
    }
}
