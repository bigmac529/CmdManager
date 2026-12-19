using System.Text.Json;
using System.Text.Json.Serialization;

namespace CmdManager.Core.Workspaces;

/// <summary>Approvals for one server + user. Workspace ids are only unique within that pair.</summary>
public sealed class WorkspaceApprovalScope
{
    public string ServerUrl { get; set; } = "";
    public int UserId { get; set; }
    public List<int> WorkspaceIds { get; set; } = [];
}

/// <summary>
/// Per-PC record of which workspaces may be downloaded onto this machine.
/// Stored locally (never on the server) so a Work library is not silently synced onto a Home PC.
/// Approvals are scoped by server URL and user id so a recycled numeric id on another server is not treated as approved.
/// </summary>
public sealed class PcWorkspaceApprovals
{
    public string MachineName { get; set; } = Environment.MachineName;
    /// <summary>When true, every workspace switch asks for confirmation even if the workspace was approved before.</summary>
    public bool RequireConfirmEverySwitch { get; set; }
    public List<WorkspaceApprovalScope> Scopes { get; set; } = [];

    /// <summary>Legacy unscoped ids from the first workspace build; ignored once a scope is bound.</summary>
    public List<int> ApprovedWorkspaceIds { get; set; } = [];

    [JsonIgnore]
    public string? ActiveServerUrl { get; private set; }

    [JsonIgnore]
    public int? ActiveUserId { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public void BindScope(string? serverUrl, int? userId)
    {
        ActiveServerUrl = NormalizeServer(serverUrl);
        ActiveUserId = userId;
    }

    public bool IsApproved(int workspaceId) => CurrentScope()?.WorkspaceIds.Contains(workspaceId) == true;

    /// <summary>True when the client must ask before downloading this workspace onto this PC.</summary>
    public bool NeedsConfirmation(int workspaceId) => RequireConfirmEverySwitch || !IsApproved(workspaceId);

    public void Approve(int workspaceId)
    {
        var scope = EnsureScope();
        if (!scope.WorkspaceIds.Contains(workspaceId))
            scope.WorkspaceIds.Add(workspaceId);
    }

    public void Revoke(int workspaceId) => CurrentScope()?.WorkspaceIds.Remove(workspaceId);

    public IReadOnlyList<int> CurrentApprovedIds => CurrentScope()?.WorkspaceIds ?? [];

    public static PcWorkspaceApprovals Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<PcWorkspaceApprovals>(File.ReadAllText(path));
                if (loaded is not null)
                {
                    loaded.Scopes ??= [];
                    loaded.ApprovedWorkspaceIds ??= [];
                    foreach (var scope in loaded.Scopes)
                        scope.WorkspaceIds ??= [];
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

    private WorkspaceApprovalScope? CurrentScope()
    {
        if (ActiveServerUrl is null || ActiveUserId is null)
            return null;
        return Scopes.FirstOrDefault(s =>
            s.UserId == ActiveUserId &&
            string.Equals(NormalizeServer(s.ServerUrl), ActiveServerUrl, StringComparison.OrdinalIgnoreCase));
    }

    private WorkspaceApprovalScope EnsureScope()
    {
        var existing = CurrentScope();
        if (existing is not null)
            return existing;
        var created = new WorkspaceApprovalScope
        {
            ServerUrl = ActiveServerUrl ?? "",
            UserId = ActiveUserId ?? 0
        };
        Scopes.Add(created);
        return created;
    }

    internal static string NormalizeServer(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
            return "";
        return serverUrl.Trim().TrimEnd('/');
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
