using System.Text.Json;

namespace CmdManager.Core.Workspaces;

/// <summary>
/// Per-PC record of which workspaces may be downloaded onto this machine.
/// Stored locally (never on the server) so a Work library is not silently synced onto a Home PC.
/// </summary>
public sealed class PcWorkspaceApprovals
{
    public string MachineName { get; set; } = Environment.MachineName;
    /// <summary>When true, every workspace switch asks for confirmation even if the workspace was approved before.</summary>
    public bool RequireConfirmEverySwitch { get; set; }
    public List<int> ApprovedWorkspaceIds { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public bool IsApproved(int workspaceId) => ApprovedWorkspaceIds.Contains(workspaceId);

    /// <summary>True when the client must ask before downloading this workspace onto this PC.</summary>
    public bool NeedsConfirmation(int workspaceId) => RequireConfirmEverySwitch || !IsApproved(workspaceId);

    public void Approve(int workspaceId)
    {
        if (!ApprovedWorkspaceIds.Contains(workspaceId))
            ApprovedWorkspaceIds.Add(workspaceId);
    }

    public void Revoke(int workspaceId) => ApprovedWorkspaceIds.Remove(workspaceId);

    public static PcWorkspaceApprovals Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<PcWorkspaceApprovals>(File.ReadAllText(path));
                if (loaded is not null)
                {
                    loaded.ApprovedWorkspaceIds ??= [];
                    if (string.IsNullOrWhiteSpace(loaded.MachineName))
                        loaded.MachineName = Environment.MachineName;
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return new PcWorkspaceApprovals { MachineName = Environment.MachineName };
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        MachineName = Environment.MachineName;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Decision helper for the per-PC sync safety gate. Pure and unit-tested.</summary>
public static class WorkspaceSyncGate
{
    /// <summary>
    /// Whether files may be downloaded and the PATH folder retargeted.
    /// <paramref name="userConfirmed"/> is null when the user has not been asked yet.
    /// </summary>
    public static bool MaySync(PcWorkspaceApprovals approvals, int workspaceId, bool? userConfirmed)
    {
        if (!approvals.NeedsConfirmation(workspaceId))
            return true;
        return userConfirmed == true;
    }

    /// <summary>
    /// After a successful confirmation: persist approval unless the user asked to be prompted on every switch.
    /// </summary>
    public static void RecordApproval(PcWorkspaceApprovals approvals, int workspaceId)
    {
        if (!approvals.RequireConfirmEverySwitch)
            approvals.Approve(workspaceId);
    }
}
