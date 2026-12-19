using CmdManager.Api.Auth;
using CmdManager.Api.Data;
using CmdManager.Core;
using CmdManager.Core.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CmdManager.Api.Library;

/// <summary>Workspace CRUD, default-workspace creation, and resolving the workspace for a library request.</summary>
public sealed class WorkspaceService(CmdManagerDbContext db, TimeProvider time)
{
    public const string HeaderName = "X-Workspace-Id";

    public DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Workspace> EnsureDefaultAsync(int userId, CancellationToken ct = default)
    {
        var existing = await db.Workspaces.Where(w => w.UserId == userId).OrderByDescending(w => w.IsDefault).ThenBy(w => w.Id).FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (!existing.IsDefault && !await db.Workspaces.AnyAsync(w => w.UserId == userId && w.IsDefault, ct))
            {
                existing.IsDefault = true;
                existing.UpdatedUtc = Now;
                await db.SaveChangesAsync(ct);
            }
            await AssignOrphansAsync(userId, existing.Id, ct);
            return existing.IsDefault ? existing : await db.Workspaces.SingleAsync(w => w.UserId == userId && w.IsDefault, ct);
        }

        var now = Now;
        var workspace = new Workspace
        {
            UserId = userId,
            Name = WorkspaceName.DefaultName,
            NormalizedName = WorkspaceName.Normalize(WorkspaceName.DefaultName),
            IsDefault = true,
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Workspaces.Add(workspace);
        await db.SaveChangesAsync(ct);
        await AssignOrphansAsync(userId, workspace.Id, ct);
        return workspace;
    }

    /// <summary>Creates a default workspace for every user that has none, and attaches leftover files. Idempotent.</summary>
    public async Task BackfillAllUsersAsync(CancellationToken ct = default)
    {
        var userIds = await db.Users.Select(u => u.Id).ToListAsync(ct);
        foreach (var userId in userIds)
            await EnsureDefaultAsync(userId, ct);
    }

    public async Task<(Workspace? Workspace, string? Error, int Status)> ResolveAsync(HttpContext http, CancellationToken ct = default)
    {
        var userId = http.User.UserId();
        await EnsureDefaultAsync(userId, ct);

        var raw = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(raw))
            raw = http.Request.Query["workspaceId"].ToString();

        if (string.IsNullOrWhiteSpace(raw))
        {
            var fallback = await db.Workspaces.SingleAsync(w => w.UserId == userId && w.IsDefault, ct);
            return (fallback, null, StatusCodes.Status200OK);
        }

        if (!int.TryParse(raw, out var id) || id <= 0)
            return (null, "X-Workspace-Id must be a positive integer.", StatusCodes.Status400BadRequest);

        var workspace = await db.Workspaces.SingleOrDefaultAsync(w => w.Id == id && w.UserId == userId, ct);
        if (workspace is null)
            return (null, "Workspace not found.", StatusCodes.Status404NotFound);
        return (workspace, null, StatusCodes.Status200OK);
    }

    public async Task<List<WorkspaceDto>> ListAsync(int userId, CancellationToken ct = default)
    {
        await EnsureDefaultAsync(userId, ct);
        var rows = await db.Workspaces.AsNoTracking().Where(w => w.UserId == userId)
            .OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new
            {
                w.Id,
                w.Name,
                w.IsDefault,
                CommandCount = w.Commands.Count,
                AssetCount = w.Assets.Count,
                w.CreatedUtc,
                w.UpdatedUtc
            })
            .ToListAsync(ct);
        return rows.Select(w => new WorkspaceDto(w.Id, w.Name, w.IsDefault, w.CommandCount, w.AssetCount, w.CreatedUtc, w.UpdatedUtc)).ToList();
    }

    public async Task<WorkspaceDto?> GetDtoAsync(int userId, int id, CancellationToken ct = default)
    {
        var w = await db.Workspaces.AsNoTracking().Where(x => x.Id == id && x.UserId == userId)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.IsDefault,
                CommandCount = x.Commands.Count,
                AssetCount = x.Assets.Count,
                x.CreatedUtc,
                x.UpdatedUtc
            })
            .SingleOrDefaultAsync(ct);
        return w is null ? null : new WorkspaceDto(w.Id, w.Name, w.IsDefault, w.CommandCount, w.AssetCount, w.CreatedUtc, w.UpdatedUtc);
    }

    public async Task<(WorkspaceDto? Dto, string? Error, int Status)> CreateAsync(int userId, string? name, CancellationToken ct = default)
    {
        if (!WorkspaceName.TryValidate(name, out var error))
            return (null, error, StatusCodes.Status400BadRequest);
        var trimmed = name!.Trim();
        var key = WorkspaceName.Normalize(trimmed);
        await EnsureDefaultAsync(userId, ct);
        if (await db.Workspaces.AnyAsync(w => w.UserId == userId && w.NormalizedName == key, ct))
            return (null, $"A workspace named '{trimmed}' already exists.", StatusCodes.Status409Conflict);

        var now = Now;
        var workspace = new Workspace
        {
            UserId = userId,
            Name = trimmed,
            NormalizedName = key,
            IsDefault = false,
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Workspaces.Add(workspace);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return (null, $"A workspace named '{trimmed}' already exists.", StatusCodes.Status409Conflict);
        }

        return (await GetDtoAsync(userId, workspace.Id, ct), null, StatusCodes.Status201Created);
    }

    public async Task<(WorkspaceDto? Dto, string? Error, int Status)> RenameAsync(int userId, int id, string? name, CancellationToken ct = default)
    {
        if (!WorkspaceName.TryValidate(name, out var error))
            return (null, error, StatusCodes.Status400BadRequest);
        var trimmed = name!.Trim();
        var key = WorkspaceName.Normalize(trimmed);
        var workspace = await db.Workspaces.SingleOrDefaultAsync(w => w.Id == id && w.UserId == userId, ct);
        if (workspace is null)
            return (null, "Workspace not found.", StatusCodes.Status404NotFound);
        if (await db.Workspaces.AnyAsync(w => w.UserId == userId && w.NormalizedName == key && w.Id != id, ct))
            return (null, $"A workspace named '{trimmed}' already exists.", StatusCodes.Status409Conflict);

        workspace.Name = trimmed;
        workspace.NormalizedName = key;
        workspace.UpdatedUtc = Now;
        await db.SaveChangesAsync(ct);
        return (await GetDtoAsync(userId, id, ct), null, StatusCodes.Status200OK);
    }

    public async Task<(string? Error, int Status)> DeleteAsync(int userId, int id, CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var workspace = await db.Workspaces.SingleOrDefaultAsync(w => w.Id == id && w.UserId == userId, ct);
            if (workspace is null)
                return ("Workspace not found.", StatusCodes.Status404NotFound);

            var count = await db.Workspaces.CountAsync(w => w.UserId == userId, ct);
            if (count <= 1)
                return ("The last workspace cannot be deleted.", StatusCodes.Status409Conflict);

            var wasDefault = workspace.IsDefault;
            // Delete files explicitly: an upgraded SQLite database may not have cascade FKs yet.
            await db.Commands.Where(c => c.WorkspaceId == id && c.UserId == userId).ExecuteDeleteAsync(ct);
            await db.Assets.Where(a => a.WorkspaceId == id && a.UserId == userId).ExecuteDeleteAsync(ct);
            db.Workspaces.Remove(workspace);
            await db.SaveChangesAsync(ct);

            if (wasDefault)
            {
                var next = await db.Workspaces.Where(w => w.UserId == userId).OrderBy(w => w.Id).FirstAsync(ct);
                next.IsDefault = true;
                next.UpdatedUtc = Now;
                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
            return ((string?)null, StatusCodes.Status204NoContent);
        });
    }

    private async Task AssignOrphansAsync(int userId, int workspaceId, CancellationToken ct)
    {
        // After the SQL migration every row has a WorkspaceId. This catches SQLite EnsureCreated databases
        // and any leftover rows whose workspace was removed without a replacement.
        var validIds = await db.Workspaces.Where(w => w.UserId == userId).Select(w => w.Id).ToListAsync(ct);
        var orphanCommands = await db.Commands.Where(c => c.UserId == userId && !validIds.Contains(c.WorkspaceId)).ToListAsync(ct);
        var orphanAssets = await db.Assets.Where(a => a.UserId == userId && !validIds.Contains(a.WorkspaceId)).ToListAsync(ct);
        if (orphanCommands.Count == 0 && orphanAssets.Count == 0)
            return;
        foreach (var c in orphanCommands)
            c.WorkspaceId = workspaceId;
        foreach (var a in orphanAssets)
            a.WorkspaceId = workspaceId;
        await db.SaveChangesAsync(ct);
    }
}
