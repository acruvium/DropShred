namespace DropWipe.Core.Files;

/// <summary>
/// Normalizes paths to extended-length Windows format and enforces protected system path guards (section 10.1).
/// </summary>
public static class PathGuard
{
    private static readonly Lazy<string[]> ProtectedExactPaths = new(BuildProtectedExactPaths);
    private static readonly Lazy<string[]> ProtectedSubtreeRoots = new(BuildProtectedSubtreeRoots);

    /// <summary>
    /// Converts a Windows path to extended-length format (\\?\... or \\?\UNC\...).
    /// </summary>
    public static string ToExtendedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;

        // GetFullPath strips trailing dots/spaces ("report." -> "report"), which would make us wipe a
        // different file. A path that is already absolute and has no relative segments is used as is.
        string full = IsAlreadyFullPath(path) ? path : Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\?\UNC\" + full.AsSpan(2).ToString();
        }

        return @"\\?\" + full;
    }

    private static bool IsAlreadyFullPath(string path) =>
        Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\.\", StringComparison.Ordinal) &&
        !path.Contains('/') &&
        path.LastIndexOf(@"\\", StringComparison.Ordinal) <= 0 &&
        !path.Split('\\').Any(s => s is "." or "..");

    public static bool IsNetworkPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal)) return true;

        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(root))
            {
                return new DriveInfo(root).DriveType == DriveType.Network;
            }
        }
        catch
        {
            // Ignore drive lookup errors.
        }
        return false;
    }

    /// <summary>
    /// Returns true if deleting <paramref name="path"/> is forbidden by section 10.1:
    /// - Drive root itself (e.g. D:\)
    /// - Windows, Program Files, Program Files (x86), ProgramData and any descendant
    /// - User profile folder itself (e.g. C:\Users\name) and C:\Users itself (descendants allowed)
    /// - Folder containing the DropWipe executable (and the executable itself)
    /// </summary>
    public static bool IsProtectedPath(string path, string? appBaseDirectoryOverride = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        string normalized = NormalizeForComparison(path);
        if (string.IsNullOrEmpty(normalized))
            return true;

        // 1. Drive root (e.g., "C:" or "\\server\share")
        try
        {
            string? root = Path.GetPathRoot(normalized);
            if (!string.IsNullOrEmpty(root))
            {
                string normRoot = TrimTrailingSeparators(root);
                if (string.Equals(normalized, normRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            return true;
        }

        // 2. Exact protected paths (e.g., C:\Users, C:\Users\Username)
        foreach (string exact in ProtectedExactPaths.Value)
        {
            if (string.Equals(normalized, exact, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // 3. Subtree protected paths (Windows, Program Files, ProgramData, etc.)
        foreach (string subtree in ProtectedSubtreeRoots.Value)
        {
            if (IsSameOrDescendant(normalized, subtree))
                return true;
        }

        // 4. DropWipe executable folder itself (and executable inside it, or ancestor containing it)
        string appDir = NormalizeForComparison(appBaseDirectoryOverride ?? AppContext.BaseDirectory);
        if (!string.IsNullOrEmpty(appDir))
        {
            // Dropping the DropWipe directory itself or an ancestor containing DropWipe would delete DropWipe!
            if (IsSameOrDescendant(appDir, normalized))
                return true;

            // Dropping the running executable itself
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                string normExe = NormalizeForComparison(exePath);
                if (string.Equals(normalized, normExe, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    internal static string NormalizeForComparison(string path)
    {
        string stripped = path;
        if (stripped.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            stripped = @"\\" + stripped[8..];
        else if (stripped.StartsWith(@"\\?\", StringComparison.Ordinal))
            stripped = stripped[4..];

        string full = Path.GetFullPath(stripped);
        return TrimTrailingSeparators(full);
    }

    private static string TrimTrailingSeparators(string path)
    {
        // Keep "C:\" trimmed to "C:" for consistent comparison, or keep root?
        // Actually trimming all trailing '\' makes "C:\" -> "C:" and "C:\Windows\" -> "C:\Windows".
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsSameOrDescendant(string candidate, string root)
    {
        if (string.IsNullOrEmpty(root)) return false;
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
            return true;

        return candidate.Length > root.Length &&
               candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
               candidate[root.Length] == Path.DirectorySeparatorChar;
    }

    private static string[] BuildProtectedExactPaths()
    {
        var list = new List<string>();
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        string? userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            string? usersRoot = Path.GetDirectoryName(userProfile);
            AddIfValid(list, usersRoot);
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string[] BuildProtectedSubtreeRoots()
    {
        var list = new List<string>();
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

        // Also cover System32/SysWOW64 explicitly just in case
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.System));
        AddIfValid(list, Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));

        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static void AddIfValid(List<string> list, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            list.Add(NormalizeForComparison(path));
        }
    }
}

