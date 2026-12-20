namespace GPhotosSyncer.Core;

public enum PathOverlapKind
{
    SameDirectory,
    DestinationInsideSource,
    SourceInsideDestination
}

public sealed record PathOverlapResult(string SourcePath, string DestPath, PathOverlapKind Kind);

public sealed class PathOverlapException : InvalidOperationException
{
    public PathOverlapResult Overlap { get; }

    public PathOverlapException(PathOverlapResult overlap)
        : base(FormatMessage(overlap))
    {
        Overlap = overlap;
    }

    static string FormatMessage(PathOverlapResult overlap) => overlap.Kind switch
    {
        PathOverlapKind.SameDirectory =>
            $"Source and destination cannot be the same folder ({overlap.DestPath}).",
        PathOverlapKind.DestinationInsideSource =>
            $"Destination cannot be inside a source folder ({overlap.SourcePath}).",
        PathOverlapKind.SourceInsideDestination =>
            $"A source folder cannot be inside the destination folder ({overlap.SourcePath}).",
        _ => "Source and destination folders cannot overlap."
    };
}

public static class PathValidator
{
    static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    public static PathOverlapResult? FindOverlap(IEnumerable<string> sourceBases, string destBase)
    {
        if (string.IsNullOrWhiteSpace(destBase)) return null;

        var normDest = NormalizeDirectory(destBase);
        foreach (var src in sourceBases)
        {
            if (string.IsNullOrWhiteSpace(src)) continue;
            var normSrc = NormalizeDirectory(src);

            if (string.Equals(normDest, normSrc, PathComparison))
                return new PathOverlapResult(src, destBase, PathOverlapKind.SameDirectory);

            if (normDest.StartsWith(normSrc, PathComparison))
                return new PathOverlapResult(src, destBase, PathOverlapKind.DestinationInsideSource);

            if (normSrc.StartsWith(normDest, PathComparison))
                return new PathOverlapResult(src, destBase, PathOverlapKind.SourceInsideDestination);
        }

        return null;
    }

    public static void ThrowIfOverlapping(IEnumerable<string> sourceBases, string destBase)
    {
        var overlap = FindOverlap(sourceBases, destBase);
        if (overlap is not null)
            throw new PathOverlapException(overlap);
    }

    static string NormalizeDirectory(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full + Path.DirectorySeparatorChar;
    }
}
