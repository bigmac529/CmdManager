IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [UserName] nvarchar(64) NOT NULL,
        [NormalizedUserName] nvarchar(64) NOT NULL,
        [Email] nvarchar(256) NULL,
        [PasswordHash] nvarchar(512) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [LastLoginUtc] datetime2 NULL,
        [AccessFailedCount] int NOT NULL,
        [LockoutEndUtc] datetime2 NULL,
        [IsDisabled] bit NOT NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE TABLE [Assets] (
        [Id] int NOT NULL IDENTITY,
        [Content] varbinary(max) NOT NULL,
        [UserId] int NOT NULL,
        [Name] nvarchar(255) NOT NULL,
        [Folder] nvarchar(400) NOT NULL,
        [RelativePath] nvarchar(400) NOT NULL,
        [PathKey] nvarchar(400) NOT NULL,
        [Description] nvarchar(1000) NULL,
        [Size] bigint NOT NULL,
        [Sha256] char(64) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [UpdatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_Assets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Assets_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE TABLE [Commands] (
        [Id] int NOT NULL IDENTITY,
        [Kind] varchar(16) NOT NULL,
        [Tags] nvarchar(1000) NULL,
        [IsBinary] bit NOT NULL,
        [TextContent] nvarchar(max) NULL,
        [BinaryContent] varbinary(max) NULL,
        [UserId] int NOT NULL,
        [Name] nvarchar(255) NOT NULL,
        [Folder] nvarchar(400) NOT NULL,
        [RelativePath] nvarchar(400) NOT NULL,
        [PathKey] nvarchar(400) NOT NULL,
        [Description] nvarchar(1000) NULL,
        [Size] bigint NOT NULL,
        [Sha256] char(64) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [UpdatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_Commands] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Commands_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE TABLE [RefreshTokens] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [TokenHash] varchar(64) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [ExpiresUtc] datetime2 NOT NULL,
        [RevokedUtc] datetime2 NULL,
        CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RefreshTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Assets_UserId_PathKey] ON [Assets] ([UserId], [PathKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Commands_UserId_Kind] ON [Commands] ([UserId], [Kind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Commands_UserId_PathKey] ON [Commands] ([UserId], [PathKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_RefreshTokens_TokenHash] ON [RefreshTokens] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_RefreshTokens_UserId] ON [RefreshTokens] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_NormalizedUserName] ON [Users] ([NormalizedUserName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928011657_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260928011657_InitialCreate', N'10.0.12');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Assets] DROP CONSTRAINT [FK_Assets_Users_UserId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Commands] DROP CONSTRAINT [FK_Commands_Users_UserId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    DROP INDEX [IX_Commands_UserId_Kind] ON [Commands];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    DROP INDEX [IX_Commands_UserId_PathKey] ON [Commands];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    DROP INDEX [IX_Assets_UserId_PathKey] ON [Assets];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE TABLE [Workspaces] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Name] nvarchar(64) NOT NULL,
        [NormalizedName] nvarchar(64) NOT NULL,
        [IsDefault] bit NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [UpdatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_Workspaces] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Workspaces_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE INDEX [IX_Workspaces_UserId_IsDefault] ON [Workspaces] ([UserId], [IsDefault]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Workspaces_UserId_NormalizedName] ON [Workspaces] ([UserId], [NormalizedName]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Commands] ADD [WorkspaceId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Assets] ADD [WorkspaceId] int NULL;
END;

-- SQL Server compiles a batch before it runs. The statements below reference WorkspaceId,
-- so they must be in a later batch than the ALTER TABLE statements that add the column.
-- The open transaction continues across this GO on the same connection.
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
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
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Commands]') AND [c].[name] = N'WorkspaceId');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [Commands] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [Commands] ALTER COLUMN [WorkspaceId] int NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Assets]') AND [c].[name] = N'WorkspaceId');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [Assets] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [Assets] ALTER COLUMN [WorkspaceId] int NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE INDEX [IX_Commands_UserId] ON [Commands] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE INDEX [IX_Commands_WorkspaceId_Kind] ON [Commands] ([WorkspaceId], [Kind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Commands_WorkspaceId_PathKey] ON [Commands] ([WorkspaceId], [PathKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE INDEX [IX_Assets_UserId] ON [Assets] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Assets_WorkspaceId_PathKey] ON [Assets] ([WorkspaceId], [PathKey]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Assets] ADD CONSTRAINT [FK_Assets_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Assets] ADD CONSTRAINT [FK_Assets_Workspaces_WorkspaceId] FOREIGN KEY ([WorkspaceId]) REFERENCES [Workspaces] ([Id]) ON DELETE CASCADE;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Commands] ADD CONSTRAINT [FK_Commands_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    ALTER TABLE [Commands] ADD CONSTRAINT [FK_Commands_Workspaces_WorkspaceId] FOREIGN KEY ([WorkspaceId]) REFERENCES [Workspaces] ([Id]) ON DELETE CASCADE;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219182927_AddWorkspaces'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261219182927_AddWorkspaces', N'10.0.12');
END;

COMMIT;
GO

