using GPhotosSyncer.Core;
using Xunit;

namespace GPhotosSyncer.Core.Tests;

public sealed class SyncPlannerTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "gpsync_tests_planner_" + Guid.NewGuid().ToString("N"));
    readonly string _part1;
    readonly string _part2;
    readonly string _dest;

    public SyncPlannerTests()
    {
        _part1 = Path.Combine(_root, "part1");
        _part2 = Path.Combine(_root, "part2");
        _dest = Path.Combine(_root, "dest");
        Directory.CreateDirectory(_part1);
        Directory.CreateDirectory(_part2);
        Directory.CreateDirectory(_dest);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    static string WriteFile(string baseDir, string relPath, string content, DateTime? lastWriteUtc = null)
    {
        var full = Path.Combine(baseDir, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        if (lastWriteUtc.HasValue)
            File.SetLastWriteTimeUtc(full, lastWriteUtc.Value);
        return full;
    }

    [Fact]
    public void Build_MergesPartsSkipsJsonAndTrashAndDetectsConflicts()
    {
        WriteFile(_part1, Path.Combine("Fotos de 2024", "a.jpg"), "photo-a");
        WriteFile(_part1, Path.Combine("Fotos de 2024", "a.jpg.json"), "{}");
        WriteFile(_part1, Path.Combine("Papelera", "deleted.jpg"), "trash");

        WriteFile(_part2, Path.Combine("Fotos de 2024", "b.jpg"), "photo-b");
        WriteFile(_part2, Path.Combine("Fotos de 2024", "a.jpg"), "photo-a-different-size");

        var events = new List<PlanProgressKind>();
        var progress = new Progress<PlanProgress>(p => events.Add(p.Kind));

        var plan = new SyncPlanner(new SyncOptions()).Build([_part1, _part2], _dest, progress, TestContext.Current.CancellationToken);

        Assert.Equal(2, plan.CopyCount);
        Assert.Contains(plan.ToCopy, c => c.Source.RelPath == Path.Combine("Fotos de 2024", "a.jpg"));
        Assert.Contains(plan.ToCopy, c => c.Source.RelPath == Path.Combine("Fotos de 2024", "b.jpg"));
        Assert.Single(plan.Conflicts);
        Assert.Equal(Path.Combine("Fotos de 2024", "a.jpg"), plan.Conflicts[0].RelPath);
    }

    [Fact]
    public void Build_ComparisonModes_WorkAsExpected()
    {
        var rel = Path.Combine("Fotos de 2024", "pic.jpg");
        var t1 = new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var t2 = t1.AddSeconds(10);

        WriteFile(_part1, rel, "12345", t1);
        WriteFile(_dest, rel, "99999", t2); // same size (5), different content & timestamp

        var nameSize = new SyncPlanner(new SyncOptions { Comparison = ComparisonMode.NameSize }).Build([_part1], _dest, ct: TestContext.Current.CancellationToken);
        Assert.Empty(nameSize.ToCopy);
        Assert.Single(nameSize.Unchanged);

        var nameSizeDate = new SyncPlanner(new SyncOptions { Comparison = ComparisonMode.NameSizeDate }).Build([_part1], _dest, ct: TestContext.Current.CancellationToken);
        Assert.Single(nameSizeDate.ToCopy);
        Assert.Equal(CopyReason.Changed, nameSizeDate.ToCopy[0].Reason);

        var hash = new SyncPlanner(new SyncOptions { Comparison = ComparisonMode.Hash }).Build([_part1], _dest, ct: TestContext.Current.CancellationToken);
        Assert.Single(hash.ToCopy);
        Assert.Equal(CopyReason.Changed, hash.ToCopy[0].Reason);
    }

    [Fact]
    public void Build_OrphanProtectionAndMirrorSafetyGate()
    {
        // part1 contributes media to "Fotos de 2024" and only .json to "AlbumOnlyJson"
        WriteFile(_part1, Path.Combine("Fotos de 2024", "keep.jpg"), "keep");
        WriteFile(_part1, Path.Combine("AlbumOnlyJson", "meta.json"), "{}");

        // dest has an orphan in Fotos de 2024, an orphan in AlbumOnlyJson, a dest-only folder,
        // plus _SyncTrash_* and *.synctmp which must always be ignored.
        WriteFile(_dest, Path.Combine("Fotos de 2024", "keep.jpg"), "keep");
        WriteFile(_dest, Path.Combine("Fotos de 2024", "orphan.jpg"), "orphan");
        WriteFile(_dest, Path.Combine("AlbumOnlyJson", "real.jpg"), "protected-album");
        WriteFile(_dest, Path.Combine("Photos from 2020", "old.jpg"), "protected-legacy");
        WriteFile(_dest, Path.Combine("_SyncTrash_20250101_000000", "Fotos de 2024", "rescued.jpg"), "rescued");
        WriteFile(_dest, Path.Combine("Fotos de 2024", "temp.jpg.synctmp"), "partial");

        // Mirror WITHOUT AllPartsPresent -> degrades zone orphan to Report
        var mirrorUnsafe = new SyncPlanner(new SyncOptions
        {
            Deletion = DeletionMode.Mirror,
            AllPartsPresent = false
        }).Build([_part1], _dest, ct: TestContext.Current.CancellationToken);

        var zoneOrphanUnsafe = Assert.Single(mirrorUnsafe.Orphans, o => o.RelPath.EndsWith("orphan.jpg"));
        Assert.Equal(OrphanAction.Report, zoneOrphanUnsafe.Action);
        Assert.Equal(OrphanReason.MirrorRequiresAllParts, zoneOrphanUnsafe.Reason);

        var albumProtected = Assert.Single(mirrorUnsafe.Orphans, o => o.RelPath.EndsWith("real.jpg"));
        Assert.Equal(OrphanAction.Protected, albumProtected.Action);
        Assert.Equal(OrphanReason.ProtectedDestOnly, albumProtected.Reason);

        var legacyProtected = Assert.Single(mirrorUnsafe.Orphans, o => o.RelPath.EndsWith("old.jpg"));
        Assert.Equal(OrphanAction.Protected, legacyProtected.Action);

        Assert.DoesNotContain(mirrorUnsafe.Orphans, o => o.RelPath.Contains("_SyncTrash"));
        Assert.DoesNotContain(mirrorUnsafe.Orphans, o => o.RelPath.EndsWith(".synctmp"));

        // Mirror WITH AllPartsPresent + DeleteDestOnlyFolders -> all 3 orphans quarantined
        var mirrorFull = new SyncPlanner(new SyncOptions
        {
            Deletion = DeletionMode.Mirror,
            AllPartsPresent = true,
            DeleteDestOnlyFolders = true
        }).Build([_part1], _dest, ct: TestContext.Current.CancellationToken);

        Assert.Equal(3, mirrorFull.Orphans.Count);
        Assert.All(mirrorFull.Orphans, o => Assert.Equal(OrphanAction.Quarantine, o.Action));
    }

    [Fact]
    public void Build_ThrowsPathOverlapExceptionWhenDestOverlapsSource()
    {
        Assert.Throws<PathOverlapException>(() =>
            new SyncPlanner(new SyncOptions()).Build([_part1], Path.Combine(_part1, "nested-dest"), ct: TestContext.Current.CancellationToken));
    }
}
