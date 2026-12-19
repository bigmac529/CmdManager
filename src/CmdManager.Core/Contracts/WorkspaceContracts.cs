namespace CmdManager.Core.Contracts;

/// <summary>A named collection of commands and assets owned by one user account.</summary>
public sealed record WorkspaceDto(
    int Id,
    string Name,
    bool IsDefault,
    int CommandCount,
    int AssetCount,
    DateTime CreatedUtc,
    DateTime UpdatedUtc);

/// <summary>POST /workspaces and PUT /workspaces/{id}.</summary>
public sealed record WorkspaceUpsertRequest(string Name);
