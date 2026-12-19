using CmdManager.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CmdManager.Api.Library;

internal static class WorkspaceHttp
{
    public static async Task<(Workspace? Workspace, ProblemHttpResult? Problem)> RequireAsync(
        HttpContext http, WorkspaceService workspaces, CancellationToken ct)
    {
        var (workspace, error, status) = await workspaces.ResolveAsync(http, ct);
        if (workspace is not null)
            return (workspace, null);
        return (null, TypedResults.Problem(error, statusCode: status));
    }
}
