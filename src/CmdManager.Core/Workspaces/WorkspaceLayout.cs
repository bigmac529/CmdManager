namespace CmdManager.Core.Workspaces;

/// <summary>
/// Local folder layout for workspaces.
/// <para>
/// PATH and <c>CMDS</c> keep pointing at one stable folder (normally <c>%LOCALAPPDATA%\CmdManager\cmds</c>).
/// That folder is a directory junction/symlink to <c>workspaces\{id}\files</c>, so switching workspaces
/// retargets the link instead of rewriting PATH. Already-open consoles keep the same PATH entry and, because
/// cmd.exe looks up files at run time, they immediately see the newly activated workspace and no longer see
/// the previous one's commands. Each workspace keeps its own files and sync-state, so local edits are not
/// overwritten when switching.
/// </para>
/// </summary>
public sealed class WorkspaceLayout
{
    public WorkspaceLayout(string dataDir, string pathFolder)
    {
        DataDir = Path.GetFullPath(dataDir);
        PathFolder = Path.GetFullPath(pathFolder);
    }

    public string DataDir { get; }
    /// <summary>The folder that stays on PATH / in CMDS (the junction).</summary>
    public string PathFolder { get; }
    public string WorkspacesRoot => Path.Combine(DataDir, "workspaces");

    public string WorkspaceRoot(int workspaceId) => Path.Combine(WorkspacesRoot, workspaceId.ToString());
    public string WorkspaceFiles(int workspaceId) => Path.Combine(WorkspaceRoot(workspaceId), "files");
    public string WorkspaceSyncState(int workspaceId) => Path.Combine(WorkspaceRoot(workspaceId), "sync-state.json");

    public void EnsureWorkspaceStore(int workspaceId) => Directory.CreateDirectory(WorkspaceFiles(workspaceId));

    /// <summary>
    /// If <see cref="PathFolder"/> is still a real directory (pre-workspace installs), move its files into
    /// <paramref name="workspaceId"/>'s store. Returns true when files were moved.
    /// </summary>
    public bool MigrateLegacyPathFolder(int workspaceId)
    {
        EnsureWorkspaceStore(workspaceId);
        if (!Directory.Exists(PathFolder) || DirectoryLink.IsLink(PathFolder))
            return false;

        var dest = WorkspaceFiles(workspaceId);
        var moved = false;
        foreach (var entry in Directory.EnumerateFileSystemEntries(PathFolder))
        {
            var name = Path.GetFileName(entry);
            var target = Path.Combine(dest, name);
            if (Directory.Exists(entry))
            {
                if (Directory.Exists(target))
                    MergeDirectory(entry, target);
                else
                    Directory.Move(entry, target);
            }
            else
            {
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(entry, target);
            }
            moved = true;
        }

        if (!Directory.EnumerateFileSystemEntries(PathFolder).Any())
            Directory.Delete(PathFolder);
        return moved;
    }

    /// <summary>
    /// Makes <see cref="PathFolder"/> resolve to <paramref name="workspaceId"/>'s files.
    /// Returns the folder that should be on PATH: the stable <see cref="PathFolder"/> when the junction
    /// succeeded, otherwise the workspace files folder (PATH must then be updated).
    /// </summary>
    public WorkspaceActivation Activate(int workspaceId)
    {
        EnsureWorkspaceStore(workspaceId);
        var files = WorkspaceFiles(workspaceId);

        if (Directory.Exists(PathFolder) && !DirectoryLink.IsLink(PathFolder))
            MigrateLegacyPathFolder(workspaceId);

        try
        {
            if (DirectoryLink.TryRetarget(PathFolder, files))
                return new WorkspaceActivation(workspaceId, PathFolder, files, UsedJunction: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall through: put the workspace folder itself on PATH.
        }

        return new WorkspaceActivation(workspaceId, files, files, UsedJunction: false);
    }

    public int? ActiveWorkspaceId()
    {
        var target = DirectoryLink.GetTarget(PathFolder);
        if (target is null)
            return null;
        var parent = Directory.GetParent(target);
        if (parent is null)
            return null;
        return int.TryParse(parent.Name, out var id) ? id : null;
    }

    public bool PathFolderHasLegacyFiles() =>
        Directory.Exists(PathFolder) && !DirectoryLink.IsLink(PathFolder) && Directory.EnumerateFileSystemEntries(PathFolder).Any();

    private static void MergeDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var target = Path.Combine(dest, Path.GetFileName(entry));
            if (Directory.Exists(entry))
                MergeDirectory(entry, target);
            else
            {
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(entry, target);
            }
        }
        Directory.Delete(source, recursive: true);
    }
}

public sealed record WorkspaceActivation(int WorkspaceId, string PathFolder, string FilesFolder, bool UsedJunction);
