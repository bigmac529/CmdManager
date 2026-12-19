using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CmdManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Data-preserving upgrade: existing Users/Commands/Assets stay in place. Each user gets a
            // "Default" workspace and every existing file is attached to it before WorkspaceId becomes required.

            migrationBuilder.DropForeignKey(
                name: "FK_Assets_Users_UserId",
                table: "Assets");

            migrationBuilder.DropForeignKey(
                name: "FK_Commands_Users_UserId",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Commands_UserId_Kind",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Commands_UserId_PathKey",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Assets_UserId_PathKey",
                table: "Assets");

            migrationBuilder.CreateTable(
                name: "Workspaces",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    NormalizedName = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspaces", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workspaces_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_UserId_IsDefault",
                table: "Workspaces",
                columns: new[] { "UserId", "IsDefault" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_UserId_NormalizedName",
                table: "Workspaces",
                columns: new[] { "UserId", "NormalizedName" },
                unique: true);

            migrationBuilder.AddColumn<int>(
                name: "WorkspaceId",
                table: "Commands",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WorkspaceId",
                table: "Assets",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("""
                INSERT INTO [Workspaces] ([UserId], [Name], [NormalizedName], [IsDefault], [CreatedUtc], [UpdatedUtc])
                SELECT [Id], N'Default', N'DEFAULT', 1, SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM [Users];

                UPDATE c
                SET c.[WorkspaceId] = w.[Id]
                FROM [Commands] AS c
                INNER JOIN [Workspaces] AS w ON w.[UserId] = c.[UserId] AND w.[IsDefault] = 1;

                UPDATE a
                SET a.[WorkspaceId] = w.[Id]
                FROM [Assets] AS a
                INNER JOIN [Workspaces] AS w ON w.[UserId] = a.[UserId] AND w.[IsDefault] = 1;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "WorkspaceId",
                table: "Commands",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "WorkspaceId",
                table: "Assets",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Commands_UserId",
                table: "Commands",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Commands_WorkspaceId_Kind",
                table: "Commands",
                columns: new[] { "WorkspaceId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_Commands_WorkspaceId_PathKey",
                table: "Commands",
                columns: new[] { "WorkspaceId", "PathKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId",
                table: "Assets",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Assets_WorkspaceId_PathKey",
                table: "Assets",
                columns: new[] { "WorkspaceId", "PathKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Assets_Users_UserId",
                table: "Assets",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Assets_Workspaces_WorkspaceId",
                table: "Assets",
                column: "WorkspaceId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Commands_Users_UserId",
                table: "Commands",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Commands_Workspaces_WorkspaceId",
                table: "Commands",
                column: "WorkspaceId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep only the default workspace's files so (UserId, PathKey) can become unique again.
            migrationBuilder.Sql("""
                DELETE FROM [Commands]
                WHERE [WorkspaceId] NOT IN (SELECT [Id] FROM [Workspaces] WHERE [IsDefault] = 1);

                DELETE FROM [Assets]
                WHERE [WorkspaceId] NOT IN (SELECT [Id] FROM [Workspaces] WHERE [IsDefault] = 1);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Assets_Users_UserId",
                table: "Assets");

            migrationBuilder.DropForeignKey(
                name: "FK_Assets_Workspaces_WorkspaceId",
                table: "Assets");

            migrationBuilder.DropForeignKey(
                name: "FK_Commands_Users_UserId",
                table: "Commands");

            migrationBuilder.DropForeignKey(
                name: "FK_Commands_Workspaces_WorkspaceId",
                table: "Commands");

            migrationBuilder.DropTable(
                name: "Workspaces");

            migrationBuilder.DropIndex(
                name: "IX_Commands_UserId",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Commands_WorkspaceId_Kind",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Commands_WorkspaceId_PathKey",
                table: "Commands");

            migrationBuilder.DropIndex(
                name: "IX_Assets_UserId",
                table: "Assets");

            migrationBuilder.DropIndex(
                name: "IX_Assets_WorkspaceId_PathKey",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "WorkspaceId",
                table: "Commands");

            migrationBuilder.DropColumn(
                name: "WorkspaceId",
                table: "Assets");

            migrationBuilder.CreateIndex(
                name: "IX_Commands_UserId_Kind",
                table: "Commands",
                columns: new[] { "UserId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_Commands_UserId_PathKey",
                table: "Commands",
                columns: new[] { "UserId", "PathKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId_PathKey",
                table: "Assets",
                columns: new[] { "UserId", "PathKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Assets_Users_UserId",
                table: "Assets",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Commands_Users_UserId",
                table: "Commands",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
