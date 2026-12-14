namespace Everywhere.Server.Tools;

/// <summary>
/// Resolves relative paths inside a workspace root without following escape symlinks.
/// </summary>
public static class WorkspacePathPolicy
{
    /// <summary>
    /// Resolves <paramref name="relativePath"/> to an absolute path contained in <paramref name="workspaceRoot"/>.
    /// </summary>
    public static string ResolvePath(string workspaceRoot, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException("Path must be relative to the workspace root.");
        }

        if (relativePath.IndexOf('\0') >= 0)
        {
            throw new InvalidOperationException("Path contains invalid characters.");
        }

        var normalizedRelative = relativePath.Replace('\\', '/');
        var segments = normalizedRelative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment is "." or "..")
            {
                throw new InvalidOperationException("Path must not contain '.' or '..' segments.");
            }
        }

        var root = Path.GetFullPath(workspaceRoot);
        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root);
        }

        root = Path.GetFullPath(root);
        var rootWithSeparator = EnsureTrailingSeparator(root);

        var current = root;
        foreach (var segment in segments)
        {
            var candidate = Path.Combine(current, segment);
            if (PathExists(candidate) && IsSymbolicLink(candidate))
            {
                throw new InvalidOperationException("Symbolic links are not allowed inside the workspace path.");
            }

            current = Path.GetFullPath(candidate);
            if (!IsPathUnderRoot(current, rootWithSeparator))
            {
                throw new InvalidOperationException("Path escapes the workspace root.");
            }
        }

        if (PathExists(current) && IsSymbolicLink(current))
        {
            throw new InvalidOperationException("Target path must not be a symbolic link.");
        }

        return current;
    }

    /// <summary>
    /// Returns whether <paramref name="fullPath"/> is equal to or under <paramref name="workspaceRoot"/>.
    /// </summary>
    public static bool IsContained(string workspaceRoot, string fullPath)
    {
        var root = Path.GetFullPath(workspaceRoot);
        var rootWithSeparator = EnsureTrailingSeparator(root);
        var resolved = Path.GetFullPath(fullPath);
        return IsPathUnderRoot(resolved, rootWithSeparator);
    }

    internal static string EnsureTrailingSeparator(string path)
    {
        if (!path.EndsWith(Path.DirectorySeparatorChar))
        {
            return path + Path.DirectorySeparatorChar;
        }

        return path;
    }

    internal static bool IsPathUnderRoot(string candidate, string rootWithSeparator)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return candidate.Equals(rootWithSeparator.TrimEnd(Path.DirectorySeparatorChar), comparison)
            || candidate.StartsWith(rootWithSeparator, comparison);
    }

    private static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    private static bool IsSymbolicLink(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Exists && fileInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }

            var directoryInfo = new DirectoryInfo(path);
            return directoryInfo.Exists && directoryInfo.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }

        try
        {
            if (File.Exists(path) && File.ResolveLinkTarget(path, returnFinalTarget: false) is not null)
            {
                return true;
            }

            if (Directory.Exists(path))
            {
                var directoryInfo = new DirectoryInfo(path);
                return directoryInfo.ResolveLinkTarget(returnFinalTarget: false) is not null;
            }
        }
        catch (IOException)
        {
            return false;
        }

        return false;
    }
}