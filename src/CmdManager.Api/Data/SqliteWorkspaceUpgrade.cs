using Microsoft.EntityFrameworkCore;

namespace CmdManager.Api.Data;

/// <summary>
/// SQLite local-dev databases are created with EnsureCreated, which does not alter an existing file.
/// This upgrades a pre-workspace SQLite schema in place and attaches existing files to a Default workspace.
/// </summary>
public static class SqliteWorkspaceUpgrade
{
    public static async Task ApplyIfNeededAsync(CmdManagerDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsSqlite())
            return;

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            if (!await TableExistsAsync(db, "Users", ct))
                return;
            if (await TableExistsAsync(db, "Workspaces", ct) && await ColumnExistsAsync(db, "Commands", "WorkspaceId", ct))
                return;

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "Workspaces" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Workspaces" PRIMARY KEY AUTOINCREMENT,
                    "UserId" INTEGER NOT NULL,
                    "Name" TEXT NOT NULL,
                    "NormalizedName" TEXT NOT NULL,
                    "IsDefault" INTEGER NOT NULL,
                    "CreatedUtc" TEXT NOT NULL,
                    "UpdatedUtc" TEXT NOT NULL,
                    CONSTRAINT "FK_Workspaces_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
                );
                """, ct);

            if (!await ColumnExistsAsync(db, "Commands", "WorkspaceId", ct))
                await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "Commands" ADD COLUMN "WorkspaceId" INTEGER NULL;""", ct);
            if (!await ColumnExistsAsync(db, "Assets", "WorkspaceId", ct))
                await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "Assets" ADD COLUMN "WorkspaceId" INTEGER NULL;""", ct);

            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "Workspaces" ("UserId", "Name", "NormalizedName", "IsDefault", "CreatedUtc", "UpdatedUtc")
                SELECT u."Id", 'Default', 'DEFAULT', 1, datetime('now'), datetime('now')
                FROM "Users" AS u
                WHERE NOT EXISTS (SELECT 1 FROM "Workspaces" AS w WHERE w."UserId" = u."Id");
                """, ct);
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE "Commands"
                SET "WorkspaceId" = (
                    SELECT w."Id" FROM "Workspaces" AS w
                    WHERE w."UserId" = "Commands"."UserId"
                    ORDER BY w."IsDefault" DESC, w."Id"
                    LIMIT 1)
                WHERE "WorkspaceId" IS NULL;
                """, ct);
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE "Assets"
                SET "WorkspaceId" = (
                    SELECT w."Id" FROM "Workspaces" AS w
                    WHERE w."UserId" = "Assets"."UserId"
                    ORDER BY w."IsDefault" DESC, w."Id"
                    LIMIT 1)
                WHERE "WorkspaceId" IS NULL;
                """, ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(CmdManagerDbContext db, string name, CancellationToken ct)
    {
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name";
        var p = cmd.CreateParameter();
        p.ParameterName = "$name";
        p.Value = name;
        cmd.Parameters.Add(p);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static async Task<bool> ColumnExistsAsync(CmdManagerDbContext db, string table, string column, CancellationToken ct)
    {
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (string.Equals(reader["name"]?.ToString(), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
