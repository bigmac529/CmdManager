using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CmdManager.Core.Http;
using CmdManager.Core.Sync;

namespace CmdManager.Core.Workspaces;

/// <summary>
/// Local folder layout for workspaces.
/// <para>
/// PATH and <c>CMDS</c> keep pointing at one stable folder (normally <c>%LOCALAPPDATA%\CmdManager\cmds</c>).
/// That folder is a directory junction/symlink to <c>workspaces\{scope}\{id}\files</c>, so switching workspaces
/// retargets the link instead of rewriting PATH. Already-open consoles keep the same PATH entry and, because
/// cmd.exe looks up files at run time, they immediately see the newly activated workspace and no longer see
/// the previous one's commands. Each workspace keeps its own files and sync-state, so local edits are not
/// overwritten when switching. The scope is the server URL plus user id, because workspace ids are not unique
/// across servers or accounts.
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

    /// <summary>Filesystem scope for the bound server and user. Unbound layouts stay under <c>_unbound</c> only after a bind with no user.</summary>
    public string ScopeKey { get; private set; } = "";

    private string? _serverUrl;
    private int? _userId;

    /// <summary>
    /// Scopes local stores to one server and user, and moves matching unscoped <c>workspaces\{id}</c> folders
    /// from the first workspace build into that scope.
    /// </summary>
    public void BindScope(string? serverUrl, int? userId)
    {
        _serverUrl = CanonicalServer(serverUrl);
        _userId = userId;
        ScopeKey = ScopeKeyFor(_serverUrl, userId);
        if (_userId is int id && _serverUrl.Length > 0)
        {
            MigratePreviousScopeKeys(serverUrl, id);
            var migrated = MigrateLegacyStores(_serverUrl, id);
            RepairDanglingPathLink(migrated);
        }
    }

    /// <summary>Scope key used by the first scoped build, before server URLs were canonicalized.</summary>
    internal static string PreviousScopeKeyFor(string? serverUrl, int userId)
    {
        var server = PcWorkspaceApprovals.NormalizeServer(serverUrl);
        if (server.Length == 0)
            return "_unbound";
        var material = server.ToLowerInvariant() + "\n" + userId;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..16].ToLowerInvariant();
        return $"u{userId}-{hash}";
    }

    public static string ScopeKeyFor(string? serverUrl, int? userId)
    {
        var server = CanonicalServer(serverUrl);
        if (server.Length == 0 || userId is null)
            return "_unbound";
        var material = server.ToLowerInvariant() + "\n" + userId.Value;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..16].ToLowerInvariant();
        return $"u{userId.Value}-{hash}";
    }

    public string WorkspaceRoot(int workspaceId) =>
        ScopeKey.Length == 0
            ? Path.Combine(WorkspacesRoot, workspaceId.ToString())
            : Path.Combine(WorkspacesRoot, ScopeKey, workspaceId.ToString());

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
        // Choosing the workspace store itself as the command folder must not move files onto themselves.
        if (SameDirectory(PathFolder, dest))
            return false;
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
        // Keep an unidentified legacy folder on PATH only when it is the workspace being activated.
        // A different workspace id must still retarget, otherwise PATH and the scoped sync folder diverge.
        if (PathPointsAtUnidentifiedLegacyStore(workspaceId))
            return new WorkspaceActivation(workspaceId, PathFolder, DirectoryLink.GetTarget(PathFolder) ?? PathFolder, UsedJunction: true);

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

    /// <summary>
    /// Moves pre-scope <c>workspaces\{id}</c> folders into the bound server/user scope when their sync state
    /// belongs to that server and user. Folders with no identity, unreadable state, or another owner stay put
    /// and are not activated.
    /// </summary>
    private HashSet<int> MigrateLegacyStores(string serverUrl, int userId)
    {
        var migrated = new HashSet<int>();
        if (!Directory.Exists(WorkspacesRoot))
            return migrated;

        foreach (var dir in Directory.EnumerateDirectories(WorkspacesRoot).ToList())
        {
            var name = Path.GetFileName(dir);
            if (!int.TryParse(name, out var workspaceId))
                continue;

            var identity = ReadStoreIdentity(Path.Combine(dir, "sync-state.json"));
            var matches = identity.ServerUrl is not null && identity.UserId is not null
                && string.Equals(CanonicalServer(identity.ServerUrl), serverUrl, StringComparison.OrdinalIgnoreCase)
                && identity.UserId == userId;
            if (!matches)
                continue;

            var dest = Path.Combine(WorkspacesRoot, ScopeKey, workspaceId.ToString());
            var oldFiles = Path.Combine(dir, "files");
            var newFiles = Path.Combine(dest, "files");
            try
            {
                if (Directory.Exists(dest))
                    MergeLegacyStore(dir, dest);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    Directory.Move(dir, dest);
                }

                RebindMovedSyncState(Path.Combine(dest, "sync-state.json"), newFiles);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leave the legacy folder in place so the next bind can retry. Do not create the scoped
                // destination here; an empty destination would hide the files that failed to move.
                continue;
            }

            try
            {
                RetargetPathIfMoved(oldFiles, newFiles);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The files already moved. RepairDanglingPathLink retries the retarget on the next bind.
            }

            migrated.Add(workspaceId);
        }

        return migrated;
    }

    /// <summary>
    /// Moves scope folders created by the previous key algorithm into the canonical scope.
    /// </summary>
    private void MigratePreviousScopeKeys(string? rawServerUrl, int userId)
    {
        if (!Directory.Exists(WorkspacesRoot))
            return;

        var previous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in PreviousServerUrlVariants(rawServerUrl).Concat(PreviousServerUrlVariants(_serverUrl)))
            previous.Add(PreviousScopeKeyFor(candidate, userId));
        previous.Remove(ScopeKey);

        // A rewritten settings URL no longer contains the explicit default port that keyed the old folder.
        // Move any other folder for this user whose sync state belongs to the current server.
        foreach (var dir in Directory.EnumerateDirectories(WorkspacesRoot))
        {
            var name = Path.GetFileName(dir);
            if (!name.StartsWith($"u{userId}-", StringComparison.OrdinalIgnoreCase) || string.Equals(name, ScopeKey, StringComparison.OrdinalIgnoreCase))
                continue;
            if (ScopeFolderBelongsToCurrentServer(dir, userId))
                previous.Add(name);
        }

        foreach (var oldKey in previous)
        {
            var oldRoot = Path.Combine(WorkspacesRoot, oldKey);
            if (!Directory.Exists(oldRoot))
                continue;

            foreach (var dir in Directory.EnumerateDirectories(oldRoot).ToList())
            {
                if (!int.TryParse(Path.GetFileName(dir), out var workspaceId))
                    continue;
                var dest = Path.Combine(WorkspacesRoot, ScopeKey, workspaceId.ToString());
                var oldFiles = Path.Combine(dir, "files");
                var newFiles = Path.Combine(dest, "files");
                try
                {
                    if (Directory.Exists(dest))
                        MergeLegacyStore(dir, dest);
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        Directory.Move(dir, dest);
                    }
                    RebindMovedSyncState(Path.Combine(dest, "sync-state.json"), newFiles);
                    RetargetPathIfMoved(oldFiles, newFiles);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            try
            {
                if (Directory.Exists(oldRoot) && !Directory.EnumerateFileSystemEntries(oldRoot).Any())
                    Directory.Delete(oldRoot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// If PATH still points at a workspace folder that was moved away, retarget it to the current scope.
    /// </summary>
    private void RepairDanglingPathLink(HashSet<int> migratedThisBind)
    {
        if (!DirectoryLink.IsLink(PathFolder))
            return;
        var target = DirectoryLink.GetTarget(PathFolder);
        if (target is null || Directory.Exists(target))
            return;
        if (!TryGetWorkspaceIdFromFilesPath(target, out var workspaceId, out var scopeFolder))
            return;

        var owned = scopeFolder is null
            ? migratedThisBind.Contains(workspaceId) || UnscopedMoveBelongsToCurrentScope(workspaceId)
            : string.Equals(scopeFolder, ScopeKey, StringComparison.OrdinalIgnoreCase)
              || PreviousScopeKeyOwnedByCurrentUser(scopeFolder);
        if (!owned)
            return;

        var replacement = WorkspaceFiles(workspaceId);
        if (!Directory.Exists(replacement))
            return;
        try
        {
            DirectoryLink.TryRetarget(PathFolder, replacement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private bool PathPointsAtUnidentifiedLegacyStore(int workspaceId)
    {
        if (ScopeKey.Length == 0 || !DirectoryLink.IsLink(PathFolder) || !Directory.Exists(WorkspacesRoot))
            return false;
        var target = DirectoryLink.GetTarget(PathFolder);
        if (target is null || !TryGetWorkspaceIdFromFilesPath(target, out var pathWorkspaceId, out var scopeFolder) || scopeFolder is not null)
            return false;
        if (pathWorkspaceId != workspaceId)
            return false;
        var legacy = Path.Combine(WorkspacesRoot, workspaceId.ToString());
        if (!Directory.Exists(legacy))
            return false;
        var identity = ReadStoreIdentity(Path.Combine(legacy, "sync-state.json"));
        return identity.ServerUrl is null && identity.UserId is null;
    }

    private bool TryGetWorkspaceIdFromFilesPath(string target, out int workspaceId, out string? scopeFolder)
    {
        workspaceId = 0;
        scopeFolder = null;
        var files = new DirectoryInfo(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.Equals(files.Name, "files", StringComparison.OrdinalIgnoreCase))
            return false;
        var workspace = files.Parent;
        if (workspace is null || !int.TryParse(workspace.Name, out workspaceId))
            return false;
        var parent = workspace.Parent;
        if (parent is null)
            return false;
        if (!string.Equals(NormalizePath(parent.FullName), NormalizePath(WorkspacesRoot), StringComparison.OrdinalIgnoreCase))
            scopeFolder = parent.Name;
        return true;
    }

    /// <summary>
    /// A later bind can repair a dangling unscoped link after the legacy folder was already moved,
    /// but only when the scoped store's sync state belongs to the signed-in server and user.
    /// </summary>
    private bool UnscopedMoveBelongsToCurrentScope(int workspaceId)
    {
        if (Directory.Exists(Path.Combine(WorkspacesRoot, workspaceId.ToString())))
            return false;
        var identity = ReadStoreIdentity(WorkspaceSyncState(workspaceId));
        return identity.UserId is int userId
            && _userId == userId
            && identity.ServerUrl is not null
            && _serverUrl is not null
            && string.Equals(CanonicalServer(identity.ServerUrl), _serverUrl, StringComparison.OrdinalIgnoreCase);
    }

    private bool PreviousScopeKeyOwnedByCurrentUser(string scopeFolder) =>
        _userId is int userId && scopeFolder.StartsWith($"u{userId}-", StringComparison.OrdinalIgnoreCase);

    private bool ScopeFolderBelongsToCurrentServer(string scopeRoot, int userId)
    {
        foreach (var dir in Directory.EnumerateDirectories(scopeRoot))
        {
            var identity = ReadStoreIdentity(Path.Combine(dir, "sync-state.json"));
            if (identity.UserId == userId
                && identity.ServerUrl is not null
                && _serverUrl is not null
                && string.Equals(CanonicalServer(identity.ServerUrl), _serverUrl, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static IEnumerable<string> PreviousServerUrlVariants(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
            yield break;
        yield return serverUrl;
        var upgraded = CmdManagerApiClient.UpgradeServerUrl(serverUrl);
        yield return upgraded;
        if (!Uri.TryCreate(upgraded.Trim(), UriKind.Absolute, out var uri))
            yield break;
        if (uri.IsDefaultPort)
        {
            var port = uri.Scheme == Uri.UriSchemeHttps ? 443 : 80;
            yield return $"{uri.Scheme}://{uri.Host}:{port}{uri.AbsolutePath}";
        }
    }

    private bool PathPointsAt(string folder)
    {
        if (!DirectoryLink.IsLink(PathFolder))
            return false;
        var target = DirectoryLink.GetTarget(PathFolder);
        return target is not null
            && string.Equals(NormalizePath(target), NormalizePath(folder), StringComparison.OrdinalIgnoreCase);
    }

    private static void MergeLegacyStore(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        var sourceFiles = Path.Combine(source, "files");
        var destFiles = Path.Combine(dest, "files");
        if (Directory.Exists(sourceFiles))
        {
            Directory.CreateDirectory(destFiles);
            MergeDirectory(sourceFiles, destFiles);
        }

        var sourceState = Path.Combine(source, "sync-state.json");
        var destState = Path.Combine(dest, "sync-state.json");
        if (File.Exists(sourceState) && !File.Exists(destState))
            File.Move(sourceState, destState);
        else if (File.Exists(sourceState))
            File.Delete(sourceState);

        if (Directory.Exists(source) && !Directory.EnumerateFileSystemEntries(source).Any())
            Directory.Delete(source);
    }

    private void RetargetPathIfMoved(string oldFiles, string newFiles)
    {
        if (!DirectoryLink.IsLink(PathFolder))
            return;
        var target = DirectoryLink.GetTarget(PathFolder);
        if (target is null)
            return;
        if (!string.Equals(NormalizePath(target), NormalizePath(oldFiles), StringComparison.OrdinalIgnoreCase))
            return;
        DirectoryLink.TryRetarget(PathFolder, newFiles);
    }

    private static string NormalizePath(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    internal static string CanonicalServer(string? serverUrl)
    {
        var upgraded = CmdManagerApiClient.UpgradeServerUrl(serverUrl);
        try
        {
            return CmdManagerApiClient.NormalizeServerUrl(upgraded).AbsoluteUri.TrimEnd('/');
        }
        catch (ArgumentException)
        {
            return PcWorkspaceApprovals.NormalizeServer(upgraded);
        }
    }

    private static (string? ServerUrl, int? UserId) ReadStoreIdentity(string statePath)
    {
        if (!File.Exists(statePath))
            return (null, null);
        try
        {
            var state = JsonSerializer.Deserialize<SyncState>(File.ReadAllText(statePath));
            return (state?.ServerUrl, state?.UserId);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static void RebindMovedSyncState(string statePath, string filesFolder)
    {
        if (!File.Exists(statePath))
            return;
        try
        {
            var state = JsonSerializer.Deserialize<SyncState>(File.ReadAllText(statePath));
            if (state is null)
                return;
            state.Folder = SyncState.NormalizeFolder(filesFolder);
            state.Save(statePath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
    }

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

    private static bool SameDirectory(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            comparison);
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
