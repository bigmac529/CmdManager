using CmdManager.Core.Workspaces;

namespace CmdManager.Core.Tests;

public sealed class WorkspaceLayoutTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmdmgr-ws-" + Guid.NewGuid().ToString("N"));

    public WorkspaceLayoutTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Switching_workspaces_retargets_the_path_folder_and_hides_the_other_workspaces_commands()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var layout = new WorkspaceLayout(_root, pathFolder);

        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "home.cmd"), "echo home");
        layout.EnsureWorkspaceStore(2);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(2), "work.cmd"), "echo work");

        var first = layout.Activate(1);
        Assert.True(first.UsedJunction);
        Assert.Equal(pathFolder, first.PathFolder);
        Assert.True(File.Exists(Path.Combine(pathFolder, "home.cmd")));
        Assert.False(File.Exists(Path.Combine(pathFolder, "work.cmd")));

        var second = layout.Activate(2);
        Assert.True(second.UsedJunction);
        Assert.True(File.Exists(Path.Combine(pathFolder, "work.cmd")));
        Assert.False(File.Exists(Path.Combine(pathFolder, "home.cmd")));
        Assert.Equal("echo home", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "home.cmd")));
        Assert.Equal(2, layout.ActiveWorkspaceId());
    }

    [Fact]
    public void Legacy_command_folder_is_moved_into_the_default_workspace_store()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        Directory.CreateDirectory(pathFolder);
        File.WriteAllText(Path.Combine(pathFolder, "g.cmd"), "echo legacy");

        var layout = new WorkspaceLayout(_root, pathFolder);
        Assert.True(layout.PathFolderHasLegacyFiles());
        Assert.True(layout.MigrateLegacyPathFolder(7));
        Assert.Equal("echo legacy", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(7), "g.cmd")));

        var activation = layout.Activate(7);
        Assert.True(activation.UsedJunction);
        Assert.Equal("echo legacy", File.ReadAllText(Path.Combine(pathFolder, "g.cmd")));
    }

    [Fact]
    public void Local_edits_in_one_workspace_are_preserved_when_switching_away_and_back()
    {
        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.Activate(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "edit.cmd"), "v1");
        File.WriteAllText(Path.Combine(layout.PathFolder, "edit.cmd"), "edited locally");

        layout.Activate(2);
        Assert.False(File.Exists(Path.Combine(layout.PathFolder, "edit.cmd")));

        layout.Activate(1);
        Assert.Equal("edited locally", File.ReadAllText(Path.Combine(layout.PathFolder, "edit.cmd")));
    }

    [Fact]
    public void Activate_does_not_absorb_a_non_empty_real_directory()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        Directory.CreateDirectory(pathFolder);
        File.WriteAllText(Path.Combine(pathFolder, "keep.cmd"), "do not absorb");
        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "keep.cmd"), "workspace copy");

        var activation = layout.Activate(1);
        Assert.False(activation.UsedJunction);
        Assert.Equal("do not absorb", File.ReadAllText(Path.Combine(pathFolder, "keep.cmd")));
        Assert.Equal("workspace copy", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "keep.cmd")));
    }

    [Fact]
    public void Legacy_sync_state_is_copied_into_the_workspace_store()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        Directory.CreateDirectory(pathFolder);
        File.WriteAllText(Path.Combine(pathFolder, "g.cmd"), "echo");
        var legacy = Path.Combine(_root, "sync-state.json");
        File.WriteAllText(legacy, """{"Folder":"PLACEHOLDER","Files":{}}""".Replace("PLACEHOLDER", pathFolder.Replace("\\", "\\\\")));

        var layout = new WorkspaceLayout(_root, pathFolder);
        Assert.True(layout.MigrateLegacyPathFolder(3));
        Assert.True(layout.MigrateLegacySyncState(3, legacy));
        Assert.True(File.Exists(layout.WorkspaceSyncState(3)));
        var json = File.ReadAllText(layout.WorkspaceSyncState(3));
        Assert.Contains("\"WorkspaceId\": 3", json);
    }

    [Fact]
    public void Nested_legacy_collisions_keep_the_existing_workspace_file()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        Directory.CreateDirectory(Path.Combine(pathFolder, "sub"));
        File.WriteAllText(Path.Combine(pathFolder, "sub", "a.cmd"), "legacy");
        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.EnsureWorkspaceStore(4);
        Directory.CreateDirectory(Path.Combine(layout.WorkspaceFiles(4), "sub"));
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(4), "sub", "a.cmd"), "workspace");

        Assert.True(layout.MigrateLegacyPathFolder(4));
        Assert.Equal("workspace", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(4), "sub", "a.cmd")));
        Assert.Equal("legacy", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(4), "sub", "a.migrated.cmd")));
    }

    [Fact]
    public void Migrating_a_workspace_store_onto_itself_leaves_its_files_in_place()
    {
        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.EnsureWorkspaceStore(5);
        var store = layout.WorkspaceFiles(5);
        File.WriteAllText(Path.Combine(store, "keep.cmd"), "do not move");

        var same = new WorkspaceLayout(_root, store);
        Assert.False(same.MigrateLegacyPathFolder(5));
        Assert.Equal("do not move", File.ReadAllText(Path.Combine(store, "keep.cmd")));
        Assert.False(File.Exists(Path.Combine(store, "keep.migrated.cmd")));
    }

    [Fact]
    public void Same_workspace_id_on_another_server_does_not_reuse_the_previous_files()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.BindScope("https://server-a.example/api/", 1);
        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "from-a.cmd"), "echo a");
        layout.Activate(1);
        Assert.True(File.Exists(Path.Combine(pathFolder, "from-a.cmd")));

        layout.BindScope("https://server-b.example/api/", 1);
        layout.Activate(1);
        Assert.False(File.Exists(Path.Combine(pathFolder, "from-a.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.WorkspaceFiles(1), "from-a.cmd")));

        layout.BindScope("https://server-a.example/api/", 1);
        Assert.Equal("echo a", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "from-a.cmd")));
    }

    [Fact]
    public void Unscoped_store_moves_into_the_matching_server_and_user_scope()
    {
        var legacy = Path.Combine(_root, "workspaces", "1");
        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "kept.cmd"), "echo kept");
        File.WriteAllText(Path.Combine(legacy, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-a.example/api","UserId":4,"WorkspaceId":1,"Files":{}}""");

        var other = Path.Combine(_root, "workspaces", "2");
        Directory.CreateDirectory(Path.Combine(other, "files"));
        File.WriteAllText(Path.Combine(other, "files", "other.cmd"), "echo other");
        File.WriteAllText(Path.Combine(other, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-b.example/api","UserId":4,"WorkspaceId":2,"Files":{}}""");

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.BindScope("https://server-a.example/api/", 4);

        Assert.Equal("echo kept", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.False(Directory.Exists(legacy));
        Assert.True(File.Exists(Path.Combine(other, "files", "other.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.WorkspaceFiles(2), "other.cmd")));
    }

    [Fact]
    public void Unidentified_store_is_not_claimed_by_the_first_login()
    {
        var legacy = Path.Combine(_root, "workspaces", "1");
        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "unknown.cmd"), "echo unknown");

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.BindScope("https://server-a.example/api/", 1);

        Assert.True(File.Exists(Path.Combine(legacy, "files", "unknown.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.WorkspaceFiles(1), "unknown.cmd")));
    }

    [Fact]
    public void Old_site_root_server_url_still_migrates_into_the_api_scope()
    {
        var legacy = Path.Combine(_root, "workspaces", "1");
        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "kept.cmd"), "echo kept");
        File.WriteAllText(Path.Combine(legacy, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://cmdmanager.socha3.com","UserId":4,"WorkspaceId":1,"Files":{}}""");

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.BindScope("https://cmdmanager.socha3.com/api/", 4);

        Assert.Equal("echo kept", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Migrating_the_active_store_retargets_the_path_junction()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var legacyFiles = Path.Combine(_root, "workspaces", "1", "files");
        Directory.CreateDirectory(legacyFiles);
        File.WriteAllText(Path.Combine(legacyFiles, "kept.cmd"), "echo kept");
        File.WriteAllText(Path.Combine(_root, "workspaces", "1", "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-a.example/api/","UserId":4,"WorkspaceId":1,"Files":{}}""");

        var layout = new WorkspaceLayout(_root, pathFolder);
        Assert.True(layout.Activate(1).UsedJunction);
        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));

        layout.BindScope("https://server-a.example/api/", 4);

        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));
        Assert.Equal("echo kept", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.False(Directory.Exists(Path.Combine(_root, "workspaces", "1")));
    }

    [Fact]
    public void Leftover_legacy_store_is_merged_when_the_scoped_folder_already_exists()
    {
        var legacy = Path.Combine(_root, "workspaces", "1");
        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "kept.cmd"), "echo kept");
        File.WriteAllText(Path.Combine(legacy, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-a.example/api/","UserId":4,"WorkspaceId":1,"Files":{}}""");

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.BindScope("https://server-a.example/api/", 4);
        var scoped = layout.WorkspaceRoot(1);
        Assert.False(Directory.Exists(legacy));

        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "retry.cmd"), "echo retry");
        File.WriteAllText(Path.Combine(legacy, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-a.example/api/","UserId":4,"WorkspaceId":1,"Files":{}}""");
        Directory.CreateDirectory(scoped);

        layout.BindScope("https://server-a.example/api/", 4);

        Assert.Equal("echo kept", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.Equal("echo retry", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "retry.cmd")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Previous_scope_key_with_default_port_moves_into_the_canonical_scope()
    {
        const string saved = "https://server-a.example:443/api/";
        var oldKey = WorkspaceLayout.PreviousScopeKeyFor(saved, 4);
        var oldFiles = Path.Combine(_root, "workspaces", oldKey, "1", "files");
        Directory.CreateDirectory(oldFiles);
        File.WriteAllText(Path.Combine(oldFiles, "kept.cmd"), "echo kept");

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.BindScope("https://server-a.example/api/", 4);

        Assert.NotEqual(oldKey, layout.ScopeKey);
        Assert.Equal("echo kept", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.False(Directory.Exists(Path.Combine(_root, "workspaces", oldKey)));
    }

    [Fact]
    public void Dangling_path_link_is_retargeted_to_the_scoped_store()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.BindScope("https://server-a.example/api/", 4);
        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd"), "echo kept");

        var scopedFiles = layout.WorkspaceFiles(1);
        DirectoryLink.Create(pathFolder, scopedFiles);
        Directory.Delete(scopedFiles, recursive: true);
        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd"), "echo kept");

        layout.BindScope("https://server-a.example/api/", 4);

        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));
        Assert.Equal(layout.WorkspaceFiles(1), DirectoryLink.GetTarget(pathFolder));
    }

    [Fact]
    public void Unidentified_store_already_on_path_moves_into_the_current_scope()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var legacyFiles = Path.Combine(_root, "workspaces", "1", "files");
        Directory.CreateDirectory(legacyFiles);
        File.WriteAllText(Path.Combine(legacyFiles, "kept.cmd"), "echo kept");
        DirectoryLink.Create(pathFolder, legacyFiles);

        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.BindScope("https://server-a.example/api/", 4);

        Assert.True(File.Exists(Path.Combine(legacyFiles, "kept.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.WorkspaceFiles(1), "kept.cmd")));
        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));
        var activation = layout.Activate(1);
        Assert.Equal(Path.GetFullPath(legacyFiles), activation.FilesFolder);
        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));

        layout.EnsureWorkspaceStore(2);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(2), "other.cmd"), "echo other");
        var switched = layout.Activate(2);
        Assert.Equal(layout.WorkspaceFiles(2), switched.FilesFolder);
        Assert.True(File.Exists(Path.Combine(pathFolder, "other.cmd")));
        Assert.False(File.Exists(Path.Combine(pathFolder, "kept.cmd")));
    }

    [Fact]
    public void Later_bind_repairs_a_dangling_link_after_the_legacy_store_was_moved()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var legacy = Path.Combine(_root, "workspaces", "1");
        Directory.CreateDirectory(Path.Combine(legacy, "files"));
        File.WriteAllText(Path.Combine(legacy, "files", "kept.cmd"), "echo kept");
        File.WriteAllText(Path.Combine(legacy, "sync-state.json"),
            """{"Folder":"x","ServerUrl":"https://server-a.example/api/","UserId":4,"WorkspaceId":1,"Files":{}}""");

        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.BindScope("https://server-a.example/api/", 4);
        Assert.False(Directory.Exists(legacy));

        var missing = Path.Combine(legacy, "files");
        Directory.CreateDirectory(missing);
        DirectoryLink.Create(pathFolder, missing);
        Directory.Delete(legacy, recursive: true);

        layout.BindScope("https://server-a.example/api/", 4);

        Assert.True(File.Exists(Path.Combine(pathFolder, "kept.cmd")));
        Assert.Equal(layout.WorkspaceFiles(1), DirectoryLink.GetTarget(pathFolder));
    }

    [Fact]
    public void Dangling_link_from_another_scope_does_not_expose_this_accounts_files()
    {
        var pathFolder = Path.Combine(_root, "cmds");
        var layout = new WorkspaceLayout(_root, pathFolder);
        layout.BindScope("https://server-b.example/api/", 9);
        layout.EnsureWorkspaceStore(1);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(1), "b.cmd"), "echo b");

        var missing = Path.Combine(_root, "workspaces", "u4-deadbeefdeadbeef", "1", "files");
        Directory.CreateDirectory(missing);
        DirectoryLink.Create(pathFolder, missing);
        Directory.Delete(Path.Combine(_root, "workspaces", "u4-deadbeefdeadbeef"), recursive: true);

        layout.BindScope("https://server-b.example/api/", 9);

        Assert.False(File.Exists(Path.Combine(pathFolder, "b.cmd")));
    }
}
