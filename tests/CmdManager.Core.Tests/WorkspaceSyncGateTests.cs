using CmdManager.Core.Workspaces;

namespace CmdManager.Core.Tests;

public sealed class WorkspaceSyncGateTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "cmdmgr-approvals-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }

    [Fact]
    public void Unapproved_workspace_requires_confirmation_and_decline_blocks_sync()
    {
        var approvals = new PcWorkspaceApprovals();
        approvals.BindScope("https://cmdmanager.socha3.com/api/", 1);
        Assert.True(approvals.NeedsConfirmation(4));
        Assert.False(WorkspaceSyncGate.MaySync(approvals, 4, userConfirmed: null));
        Assert.False(WorkspaceSyncGate.MaySync(approvals, 4, userConfirmed: false));
        Assert.True(WorkspaceSyncGate.MaySync(approvals, 4, userConfirmed: true));
    }

    [Fact]
    public void Approval_is_persisted_per_pc_and_can_be_revoked()
    {
        var approvals = new PcWorkspaceApprovals();
        approvals.BindScope("https://cmdmanager.socha3.com/api/", 1);
        WorkspaceSyncGate.RecordApproval(approvals, 9);
        approvals.Save(_file);

        var loaded = PcWorkspaceApprovals.Load(_file);
        loaded.BindScope("https://cmdmanager.socha3.com/api/", 1);
        Assert.True(loaded.IsApproved(9));
        loaded.BindScope("https://other.example/api/", 1);
        Assert.False(loaded.IsApproved(9));
        loaded.BindScope("https://cmdmanager.socha3.com/api/", 1);
        Assert.False(loaded.NeedsConfirmation(9));
        Assert.True(WorkspaceSyncGate.MaySync(loaded, 9, userConfirmed: null));

        loaded.Revoke(9);
        loaded.Save(_file);
        var revoked = PcWorkspaceApprovals.Load(_file);
        revoked.BindScope("https://cmdmanager.socha3.com/api/", 1);
        Assert.False(revoked.IsApproved(9));
        Assert.True(revoked.NeedsConfirmation(9));
        Assert.False(WorkspaceSyncGate.MaySync(revoked, 9, userConfirmed: false));
    }

    [Fact]
    public void Require_confirm_every_switch_prompts_even_after_approval()
    {
        var approvals = new PcWorkspaceApprovals { RequireConfirmEverySwitch = true };
        approvals.BindScope("https://cmdmanager.socha3.com/api/", 1);
        approvals.Approve(3);
        Assert.True(approvals.NeedsConfirmation(3));
        Assert.False(WorkspaceSyncGate.MaySync(approvals, 3, userConfirmed: null));
        Assert.True(WorkspaceSyncGate.MaySync(approvals, 3, userConfirmed: true));
        WorkspaceSyncGate.RecordApproval(approvals, 3);
        Assert.True(approvals.NeedsConfirmation(3)); // every-switch mode still asks next time
    }

    [Fact]
    public void Workspace_names_are_validated()
    {
        Assert.True(CmdManager.Core.WorkspaceName.TryValidate("Work", out _));
        Assert.False(CmdManager.Core.WorkspaceName.TryValidate("  ", out _));
        Assert.False(CmdManager.Core.WorkspaceName.TryValidate(new string('a', 65), out _));
    }
}
