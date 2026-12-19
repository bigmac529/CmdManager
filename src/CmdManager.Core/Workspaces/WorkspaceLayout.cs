using CmdManager.Core.Sync;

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
    /// <paramref name="workspaceId"/>'s store. Existing destination files are kept; colliding source files are
    /// left beside them with a <c>.migrated</c> suffix instead of being deleted.
    /// </summary>
    public bool MigrateLegacyPathFolder(int workspaceId)
    {
        EnsureWorkspaceStore(workspaceId);
        if (!Directory.Exists(PathFolder) || DirectoryLink.IsLink(PathFolder))
            return false;

        var dest = WorkspaceFiles(workspaceId);
        var moved = false;
        foreach (var entry in Directory.EnumerateFileSystemEntries(PathFolder).ToList())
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
            else if (File.Exists(target))
            {
                var conflict = UniqueSibling(target, ".migrated");
                File.Move(entry, conflict);
            }
            else
            {
                File.Move(entry, target);
            }
            moved = true;
        }

        if (!Directory.EnumerateFileSystemEntries(PathFolder).Any())
            Directory.Delete(PathFolder);
        return moved;
    }

    /// <summary>
    /// Copies a pre-workspace <c>sync-state.json</c> into this workspace's state file and rebinds it to the
    /// workspace files folder so the first pull still has a three-way base.
    /// </summary>
    public bool MigrateLegacySyncState(int workspaceId, string legacyStatePath)
    {
        var dest = WorkspaceSyncState(workspaceId);
        if (!File.Exists(legacyStatePath) || File.Exists(dest))
            return false;

        Directory.CreateDirectory(WorkspaceRoot(workspaceId));
        try
        {
            var state = Sync.SyncState.Load(legacyStatePath, PathFolder, serverUrl: null, userId: null);
            state.Folder = Sync.SyncState.NormalizeFolder(WorkspaceFiles(workspaceId));
            state.WorkspaceId = workspaceId;
            state.Save(dest);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
        {
            // Only absorb a real directory when it is empty. A folder that still has files is either a
            // pre-workspace install (migrated explicitly after confirmation) or a user-chosen folder that
            // must not be swallowed into the active workspace.
            if (Directory.EnumerateFileSystemEntries(PathFolder).Any())
                return new WorkspaceActivation(workspaceId, files, files, UsedJunction: false);
            Directory.Delete(PathFolder);
        }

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
            else if (File.Exists(target))
            {
                File.Move(entry, UniqueSibling(target, ".migrated"));
            }
            else
            {
                File.Move(entry, target);
            }
        }
        Directory.Delete(source, recursive: true);
    }

    private static string UniqueSibling(string path, string suffix)
    {
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(dir, $"{name}{suffix}{(n == 1 ? "" : n.ToString())}{ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
    }
}

public sealed record WorkspaceActivation(int WorkspaceId, string PathFolder, string FilesFolder, bool UsedJunction);
