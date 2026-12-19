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
}
