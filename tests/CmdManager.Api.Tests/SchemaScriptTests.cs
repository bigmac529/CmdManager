namespace CmdManager.Api.Tests;

/// <summary>
/// The idempotent SQL Server script is applied with sqlcmd. SQL Server compiles each batch before running it,
/// so a statement that references WorkspaceId cannot share a batch with the ALTER TABLE that adds the column.
/// </summary>
public class SchemaScriptTests
{
    [Fact]
    public void Workspace_backfill_runs_in_a_later_batch_than_the_column_add()
    {
        var sql = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "CmdManager-schema.sql"));
        var addCommands = sql.IndexOf("ALTER TABLE [Commands] ADD [WorkspaceId]", StringComparison.Ordinal);
        var addAssets = sql.IndexOf("ALTER TABLE [Assets] ADD [WorkspaceId]", StringComparison.Ordinal);
        var backfill = sql.IndexOf("SET c.[WorkspaceId]", StringComparison.Ordinal);
        Assert.True(addCommands >= 0 && addAssets >= 0 && backfill >= 0);

        var afterAdds = Math.Max(addCommands, addAssets);
        var batchBreak = sql.IndexOf("\nGO", afterAdds, StringComparison.Ordinal);
        Assert.True(batchBreak > afterAdds && batchBreak < backfill,
            "Add a GO after both WorkspaceId columns are added and before the backfill UPDATE.");
    }
}
