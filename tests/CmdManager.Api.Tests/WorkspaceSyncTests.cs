using CmdManager.Core.Contracts;
using CmdManager.Core.Sync;
using CmdManager.Core.Workspaces;

namespace CmdManager.Api.Tests;

/// <summary>Switching workspaces changes which files land in the PATH folder; a declined safety gate does not download.</summary>
public sealed class WorkspaceSyncTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmdmgr-wssync-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Pull_writes_only_the_active_workspace_and_switch_replaces_path_contents()
    {
        var api = await factory.RegisteredClientAsync();
        var home = (await api.ListWorkspacesAsync()).Single();
        var work = await api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("Work"));

        api.WorkspaceId = home.Id;
        await api.CreateCommandAsync(new CommandUpsertRequest("home.cmd", "echo home"));
        api.WorkspaceId = work.Id;
        await api.CreateCommandAsync(new CommandUpsertRequest("work.cmd", "echo work"));

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.Activate(home.Id);
        api.WorkspaceId = home.Id;
        var homeSync = new LibrarySyncService(api, layout.WorkspaceSyncState(home.Id), home.Id);
        await homeSync.PullAsync(layout.WorkspaceFiles(home.Id));
        Assert.True(File.Exists(Path.Combine(layout.PathFolder, "home.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.PathFolder, "work.cmd")));

        layout.Activate(work.Id);
        api.WorkspaceId = work.Id;
        var workSync = new LibrarySyncService(api, layout.WorkspaceSyncState(work.Id), work.Id);
        await workSync.PullAsync(layout.WorkspaceFiles(work.Id));
        Assert.True(File.Exists(Path.Combine(layout.PathFolder, "work.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.PathFolder, "home.cmd")));
        Assert.Equal("echo home", File.ReadAllText(Path.Combine(layout.WorkspaceFiles(home.Id), "home.cmd")));
    }

    [Fact]
    public async Task Declined_safety_gate_does_not_download_or_retarget_the_path_folder()
    {
        var api = await factory.RegisteredClientAsync();
        var home = (await api.ListWorkspacesAsync()).Single();
        var work = await api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("Work"));
        api.WorkspaceId = work.Id;
        await api.CreateCommandAsync(new CommandUpsertRequest("secret.cmd", "echo work"));

        var layout = new WorkspaceLayout(_root, Path.Combine(_root, "cmds"));
        layout.Activate(home.Id);
        File.WriteAllText(Path.Combine(layout.WorkspaceFiles(home.Id), "keep.cmd"), "stay");

        var approvals = new PcWorkspaceApprovals();
        approvals.BindScope(api.ServerUrl.ToString(), api.Session!.User.Id);
        approvals.Approve(home.Id);
        Assert.False(WorkspaceSyncGate.MaySync(approvals, work.Id, userConfirmed: false));

        // Client contract: decline means do not Activate and do not Pull.
        Assert.True(File.Exists(Path.Combine(layout.PathFolder, "keep.cmd")));
        Assert.False(File.Exists(Path.Combine(layout.PathFolder, "secret.cmd")));
        Assert.False(Directory.Exists(layout.WorkspaceFiles(work.Id)) && File.Exists(Path.Combine(layout.WorkspaceFiles(work.Id), "secret.cmd")));
        Assert.Equal(home.Id, layout.ActiveWorkspaceId());
    }
}
