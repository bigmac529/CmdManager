using System.Diagnostics;

namespace CmdManager.Core.Workspaces;

/// <summary>
/// Directory junctions (Windows, no admin) and directory symbolic links (other OS). Used so
/// <c>%LOCALAPPDATA%\CmdManager\cmds</c> can stay on PATH while the files live in a per-workspace folder.
/// </summary>
public static class DirectoryLink
{
    public static bool IsLink(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (info.LinkTarget is not null)
                return true;
            if (!Directory.Exists(path) && !File.Exists(path))
                return false;
            return info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static string? GetTarget(string path)
    {
        try
        {
            var target = new DirectoryInfo(path).LinkTarget;
            if (string.IsNullOrEmpty(target))
                return null;
            return Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, target));
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static bool PointsTo(string linkPath, string targetPath)
    {
        var actual = GetTarget(linkPath);
        if (actual is null)
            return false;
        return string.Equals(Normalize(actual), Normalize(targetPath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Creates <paramref name="linkPath"/> pointing at <paramref name="targetPath"/>. The link path must not already exist.</summary>
    public static void Create(string linkPath, string targetPath)
    {
        targetPath = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(targetPath);
        if (Directory.Exists(linkPath) || File.Exists(linkPath) || IsLink(linkPath))
            throw new IOException($"Cannot create a directory link at '{linkPath}': the path already exists.");

        if (OperatingSystem.IsWindows())
            CreateWindowsJunction(linkPath, targetPath);
        else
            Directory.CreateSymbolicLink(linkPath, targetPath);
    }

    /// <summary>Removes a junction/symlink without deleting the target folder. No-op when the path is missing.</summary>
    public static void DeleteLink(string linkPath)
    {
        if (!Directory.Exists(linkPath) && !File.Exists(linkPath) && !IsLink(linkPath))
            return;
        if (!IsLink(linkPath))
            throw new IOException($"'{linkPath}' is a real directory, not a link.");
        try
        {
            Directory.Delete(linkPath);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or IOException)
        {
            // A dangling symlink is not a directory, so Directory.Delete cannot remove it.
            File.Delete(linkPath);
        }
    }

    /// <summary>Retargets an existing link, or creates one. A real directory at <paramref name="linkPath"/> is left untouched and this returns false.</summary>
    public static bool TryRetarget(string linkPath, string targetPath)
    {
        targetPath = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(targetPath);

        if (Directory.Exists(linkPath) || File.Exists(linkPath) || IsLink(linkPath))
        {
            if (!IsLink(linkPath))
                return false;
            if (PointsTo(linkPath, targetPath))
                return true;
            DeleteLink(linkPath);
        }

        Create(linkPath, targetPath);
        return true;
    }

    private static void CreateWindowsJunction(string junctionPath, string targetPath)
    {
        // mklink /J creates a mount-point junction, which does not require elevation (unlike a directory symlink).
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{junctionPath}\" \"{targetPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(psi) ?? throw new IOException("Could not start cmd.exe to create a directory junction.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || !Directory.Exists(junctionPath))
            throw new IOException($"Could not create a directory junction '{junctionPath}' → '{targetPath}': {(stderr + stdout).Trim()}");
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
