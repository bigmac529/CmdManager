using CmdManager.Api.Data;
using CmdManager.Api.Library;
using CmdManager.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CmdManager.Api.Tests;

/// <summary>
/// Existing production rows have no workspace. The SQL Server migration attaches them to a per-user Default
/// workspace; this test applies the same data-preserving steps on SQLite and checks nothing is lost.
/// </summary>
public class WorkspaceMigrationTests
{
    [Fact]
    public async Task Existing_commands_and_assets_are_attached_to_a_default_workspace_without_data_loss()
    {
        var path = Path.Combine(Path.GetTempPath(), "cmdmgr-migrate-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await using (var conn = new SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await Exec(conn, """
                    CREATE TABLE Users (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        UserName TEXT NOT NULL,
                        NormalizedUserName TEXT NOT NULL,
                        Email TEXT NULL,
                        PasswordHash TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        LastLoginUtc TEXT NULL,
                        AccessFailedCount INTEGER NOT NULL,
                        LockoutEndUtc TEXT NULL,
                        IsDisabled INTEGER NOT NULL
                    );
                    CREATE TABLE Commands (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Kind TEXT NOT NULL,
                        Tags TEXT NULL,
                        IsBinary INTEGER NOT NULL,
                        TextContent TEXT NULL,
                        BinaryContent BLOB NULL,
                        UserId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        Folder TEXT NOT NULL,
                        RelativePath TEXT NOT NULL,
                        PathKey TEXT NOT NULL,
                        Description TEXT NULL,
                        Size INTEGER NOT NULL,
                        Sha256 TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL
                    );
                    CREATE TABLE Assets (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Content BLOB NOT NULL,
                        UserId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        Folder TEXT NOT NULL,
                        RelativePath TEXT NOT NULL,
                        PathKey TEXT NOT NULL,
                        Description TEXT NULL,
                        Size INTEGER NOT NULL,
                        Sha256 TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL
                    );
                    INSERT INTO Users (UserName, NormalizedUserName, PasswordHash, CreatedUtc, AccessFailedCount, IsDisabled)
                    VALUES ('pat', 'PAT', 'hash', '2026-01-01', 0, 0);
                    INSERT INTO Commands (Kind, IsBinary, TextContent, UserId, Name, Folder, RelativePath, PathKey, Size, Sha256, CreatedUtc, UpdatedUtc)
                    VALUES ('Cmd', 0, 'echo hi', 1, 'g.cmd', '', 'g.cmd', 'G.CMD', 7, 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', '2026-01-01', '2026-01-01');
                    INSERT INTO Assets (Content, UserId, Name, Folder, RelativePath, PathKey, Size, Sha256, CreatedUtc, UpdatedUtc)
                    VALUES (X'0102', 1, 't.dll', '', 't.dll', 'T.DLL', 2, 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', '2026-01-01', '2026-01-01');
                    """);

                // Same steps as migration AddWorkspaces, in SQLite dialect.
                await Exec(conn, """
                    CREATE TABLE Workspaces (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        UserId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        NormalizedName TEXT NOT NULL,
                        IsDefault INTEGER NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL
                    );
                    ALTER TABLE Commands ADD COLUMN WorkspaceId INTEGER NULL;
                    ALTER TABLE Assets ADD COLUMN WorkspaceId INTEGER NULL;
                    INSERT INTO Workspaces (UserId, Name, NormalizedName, IsDefault, CreatedUtc, UpdatedUtc)
                    SELECT Id, 'Default', 'DEFAULT', 1, '2026-01-02', '2026-01-02' FROM Users;
                    UPDATE Commands SET WorkspaceId = (SELECT Id FROM Workspaces WHERE Workspaces.UserId = Commands.UserId AND IsDefault = 1);
                    UPDATE Assets SET WorkspaceId = (SELECT Id FROM Workspaces WHERE Workspaces.UserId = Assets.UserId AND IsDefault = 1);
                    """);

                Assert.Equal("echo hi", await Scalar(conn, "SELECT TextContent FROM Commands WHERE RelativePath = 'g.cmd'"));
                Assert.Equal(1L, await Scalar(conn, "SELECT WorkspaceId FROM Commands WHERE RelativePath = 'g.cmd'"));
                Assert.Equal(1L, await Scalar(conn, "SELECT WorkspaceId FROM Assets WHERE RelativePath = 't.dll'"));
                Assert.Equal("Default", await Scalar(conn, "SELECT Name FROM Workspaces WHERE UserId = 1"));
                Assert.Equal(1L, await Scalar(conn, "SELECT COUNT(*) FROM Commands"));
                Assert.Equal(1L, await Scalar(conn, "SELECT COUNT(*) FROM Assets"));
            }

            var options = new DbContextOptionsBuilder<CmdManagerDbContext>().UseSqlite($"Data Source={path}").Options;
            await using var db = new CmdManagerDbContext(options);
            // Current model expects the new required columns; the upgraded file already has them.
            var commands = await db.Commands.IgnoreQueryFilters().ToListAsync();
            Assert.Single(commands);
            Assert.Equal("g.cmd", commands[0].RelativePath);
            Assert.True(commands[0].WorkspaceId > 0);
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Sqlite_upgrade_adds_workspaces_to_an_existing_pre_workspace_database()
    {
        var path = Path.Combine(Path.GetTempPath(), "cmdmgr-sqlite-upgrade-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await using (var conn = new SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await Exec(conn, """
                    CREATE TABLE Users (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        UserName TEXT NOT NULL,
                        NormalizedUserName TEXT NOT NULL,
                        Email TEXT NULL,
                        PasswordHash TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        LastLoginUtc TEXT NULL,
                        AccessFailedCount INTEGER NOT NULL,
                        LockoutEndUtc TEXT NULL,
                        IsDisabled INTEGER NOT NULL
                    );
                    CREATE TABLE Commands (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Kind TEXT NOT NULL,
                        Tags TEXT NULL,
                        IsBinary INTEGER NOT NULL,
                        TextContent TEXT NULL,
                        BinaryContent BLOB NULL,
                        UserId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        Folder TEXT NOT NULL,
                        RelativePath TEXT NOT NULL,
                        PathKey TEXT NOT NULL,
                        Description TEXT NULL,
                        Size INTEGER NOT NULL,
                        Sha256 TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL
                    );
                    CREATE TABLE Assets (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Content BLOB NOT NULL,
                        UserId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        Folder TEXT NOT NULL,
                        RelativePath TEXT NOT NULL,
                        PathKey TEXT NOT NULL,
                        Description TEXT NULL,
                        Size INTEGER NOT NULL,
                        Sha256 TEXT NOT NULL,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL
                    );
                    INSERT INTO Users (UserName, NormalizedUserName, PasswordHash, CreatedUtc, AccessFailedCount, IsDisabled)
                    VALUES ('pat', 'PAT', 'hash', '2026-01-01', 0, 0);
                    INSERT INTO Commands (Kind, IsBinary, TextContent, UserId, Name, Folder, RelativePath, PathKey, Size, Sha256, CreatedUtc, UpdatedUtc)
                    VALUES ('Cmd', 0, 'echo hi', 1, 'g.cmd', '', 'g.cmd', 'G.CMD', 7, 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', '2026-01-01', '2026-01-01');
                    """);
            }

            var options = new DbContextOptionsBuilder<CmdManagerDbContext>().UseSqlite($"Data Source={path}").Options;
            await using var db = new CmdManagerDbContext(options);
            await SqliteWorkspaceUpgrade.ApplyIfNeededAsync(db);
            Assert.Equal(1, await db.Workspaces.CountAsync());
            Assert.Equal("Default", (await db.Workspaces.SingleAsync()).Name);
            Assert.Equal(1, (await db.Commands.SingleAsync()).WorkspaceId);

            db.Workspaces.Add(new Workspace
            {
                UserId = 1,
                Name = "Work",
                NormalizedName = "WORK",
                IsDefault = false,
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            var workId = (await db.Workspaces.SingleAsync(w => w.Name == "Work")).Id;
            db.Commands.Add(new Command
            {
                UserId = 1,
                WorkspaceId = workId,
                Name = "g.cmd",
                Folder = "",
                RelativePath = "g.cmd",
                PathKey = "G.CMD",
                Kind = CmdManager.Core.CommandKind.Cmd,
                TextContent = "echo work",
                Size = 9,
                Sha256 = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.Commands.CountAsync());
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Backfill_creates_a_default_workspace_for_a_user_that_has_none()
    {
        await using var factory = new ApiFactory();
        var api = await factory.RegisteredClientAsync();
        var userId = api.Session!.User.Id;

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CmdManagerDbContext>();
        db.Workspaces.RemoveRange(db.Workspaces.Where(w => w.UserId == userId));
        await db.SaveChangesAsync();
        Assert.Empty(await db.Workspaces.Where(w => w.UserId == userId).ToListAsync());

        var workspaces = scope.ServiceProvider.GetRequiredService<WorkspaceService>();
        var created = await workspaces.EnsureDefaultAsync(userId);
        Assert.Equal(WorkspaceName.DefaultName, created.Name);
        Assert.True(created.IsDefault);
        Assert.Single(await api.ListWorkspacesAsync());
    }

    private static async Task Exec(SqliteConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<object?> Scalar(SqliteConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }
}
