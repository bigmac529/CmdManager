using System.Net;
using CmdManager.Core.Contracts;
using CmdManager.Core.Http;

namespace CmdManager.Api.Tests;

public class WorkspaceTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task New_account_starts_with_a_default_workspace()
    {
        var api = await factory.RegisteredClientAsync();
        var list = await api.ListWorkspacesAsync();
        var ws = Assert.Single(list);
        Assert.Equal("Default", ws.Name);
        Assert.True(ws.IsDefault);
        Assert.Equal(0, ws.CommandCount);
        Assert.Equal(0, ws.AssetCount);
    }

    [Fact]
    public async Task Workspace_crud_and_last_workspace_cannot_be_deleted()
    {
        var api = await factory.RegisteredClientAsync();
        var created = await api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("Work"));
        Assert.Equal("Work", created.Name);
        Assert.False(created.IsDefault);

        var renamed = await api.RenameWorkspaceAsync(created.Id, new WorkspaceUpsertRequest("Office"));
        Assert.Equal("Office", renamed.Name);

        var dup = await Assert.ThrowsAsync<ApiException>(() => api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("office")));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var list = await api.ListWorkspacesAsync();
        Assert.Equal(2, list.Count);

        await api.DeleteWorkspaceAsync(created.Id);
        Assert.Single(await api.ListWorkspacesAsync());

        var last = (await api.ListWorkspacesAsync()).Single();
        var blocked = await Assert.ThrowsAsync<ApiException>(() => api.DeleteWorkspaceAsync(last.Id));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Single(await api.ListWorkspacesAsync());
    }

    [Fact]
    public async Task Commands_are_isolated_per_workspace_and_same_path_is_allowed()
    {
        var api = await factory.RegisteredClientAsync();
        var home = (await api.ListWorkspacesAsync()).Single();
        var work = await api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("Work"));

        api.WorkspaceId = home.Id;
        var homeCmd = await api.CreateCommandAsync(new CommandUpsertRequest("g.cmd", "echo home"));
        await api.UploadAssetAsync("tool.dll", [1]);

        api.WorkspaceId = work.Id;
        Assert.Empty(await api.ListCommandsAsync());
        Assert.Empty(await api.ListAssetsAsync());
        var workCmd = await api.CreateCommandAsync(new CommandUpsertRequest("g.cmd", "echo work"));
        Assert.Equal("echo work", (await api.GetCommandAsync(workCmd.Id)).TextContent);

        var missing = await Assert.ThrowsAsync<ApiException>(() => api.GetCommandAsync(homeCmd.Id));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        api.WorkspaceId = home.Id;
        Assert.Equal("echo home", (await api.GetCommandAsync(homeCmd.Id)).TextContent);
        Assert.Single(await api.ListCommandsAsync());
        Assert.Single((await api.GetManifestAsync()).Items, i => i.Type == LibraryItemType.Command);
    }

    [Fact]
    public async Task User_cannot_see_or_change_another_users_workspace()
    {
        var alice = await factory.RegisteredClientAsync();
        var bob = await factory.RegisteredClientAsync();
        var bobWs = (await bob.ListWorkspacesAsync()).Single();
        bob.WorkspaceId = bobWs.Id;
        await bob.CreateCommandAsync(new CommandUpsertRequest("secret.cmd", "echo bob"));

        var hidden = await Assert.ThrowsAsync<ApiException>(() => alice.GetWorkspaceAsync(bobWs.Id));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        var rename = await Assert.ThrowsAsync<ApiException>(() => alice.RenameWorkspaceAsync(bobWs.Id, new WorkspaceUpsertRequest("Stolen")));
        Assert.Equal(HttpStatusCode.NotFound, rename.StatusCode);
        var delete = await Assert.ThrowsAsync<ApiException>(() => alice.DeleteWorkspaceAsync(bobWs.Id));
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);

        alice.WorkspaceId = bobWs.Id;
        var scoped = await Assert.ThrowsAsync<ApiException>(() => alice.ListCommandsAsync());
        Assert.Equal(HttpStatusCode.NotFound, scoped.StatusCode);

        alice.WorkspaceId = null;
        Assert.Empty(await alice.ListCommandsAsync());
        Assert.Equal("echo bob", (await bob.GetCommandAsync((await bob.ListCommandsAsync()).Single().Id)).TextContent);
    }

    [Fact]
    public async Task Omitting_workspace_header_uses_the_default_workspace()
    {
        var api = await factory.RegisteredClientAsync();
        api.WorkspaceId = null;
        await api.CreateCommandAsync(new CommandUpsertRequest("legacy.cmd", "echo default"));
        var def = (await api.ListWorkspacesAsync()).Single(w => w.IsDefault);
        api.WorkspaceId = def.Id;
        Assert.Equal("legacy.cmd", Assert.Single(await api.ListCommandsAsync()).RelativePath);
    }

    [Fact]
    public async Task Deleting_a_workspace_removes_its_files_and_promotes_another_default()
    {
        var api = await factory.RegisteredClientAsync();
        var original = (await api.ListWorkspacesAsync()).Single();
        api.WorkspaceId = original.Id;
        await api.CreateCommandAsync(new CommandUpsertRequest("keep.cmd", "x"));

        var extra = await api.CreateWorkspaceAsync(new WorkspaceUpsertRequest("Temp"));
        api.WorkspaceId = extra.Id;
        await api.CreateCommandAsync(new CommandUpsertRequest("gone.cmd", "y"));

        await api.DeleteWorkspaceAsync(original.Id);
        var remaining = Assert.Single(await api.ListWorkspacesAsync());
        Assert.Equal(extra.Id, remaining.Id);
        Assert.True(remaining.IsDefault);

        api.WorkspaceId = remaining.Id;
        Assert.Equal("gone.cmd", Assert.Single(await api.ListCommandsAsync()).RelativePath);
    }
}
