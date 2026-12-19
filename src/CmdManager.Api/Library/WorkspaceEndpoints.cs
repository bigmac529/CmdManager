using CmdManager.Api.Auth;
using CmdManager.Core.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CmdManager.Api.Library;

public static class WorkspaceEndpoints
{
    public static RouteGroupBuilder MapWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/workspaces").WithTags("Workspaces").RequireAuthorization();
        g.MapGet("/", List);
        g.MapGet("/{id:int}", Get);
        g.MapPost("/", Create);
        g.MapPut("/{id:int}", Rename);
        g.MapDelete("/{id:int}", Delete);
        return g;
    }

    internal static async Task<Ok<List<WorkspaceDto>>> List(HttpContext http, WorkspaceService workspaces, CancellationToken ct) =>
        TypedResults.Ok(await workspaces.ListAsync(http.User.UserId(), ct));

    internal static async Task<Results<Ok<WorkspaceDto>, NotFound>> Get(int id, HttpContext http, WorkspaceService workspaces, CancellationToken ct)
    {
        var dto = await workspaces.GetDtoAsync(http.User.UserId(), id, ct);
        return dto is null ? TypedResults.NotFound() : TypedResults.Ok(dto);
    }

    internal static async Task<Results<Created<WorkspaceDto>, ValidationProblem, ProblemHttpResult>> Create(
        WorkspaceUpsertRequest req, HttpContext http, WorkspaceService workspaces, CancellationToken ct)
    {
        var (dto, error, status) = await workspaces.CreateAsync(http.User.UserId(), req.Name, ct);
        if (dto is not null)
            return TypedResults.Created($"{http.Request.PathBase}/workspaces/{dto.Id}", dto);
        if (status == StatusCodes.Status400BadRequest)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = [error!] });
        return TypedResults.Problem(error, statusCode: status);
    }

    internal static async Task<Results<Ok<WorkspaceDto>, NotFound, ValidationProblem, ProblemHttpResult>> Rename(
        int id, WorkspaceUpsertRequest req, HttpContext http, WorkspaceService workspaces, CancellationToken ct)
    {
        var (dto, error, status) = await workspaces.RenameAsync(http.User.UserId(), id, req.Name, ct);
        if (dto is not null)
            return TypedResults.Ok(dto);
        if (status == StatusCodes.Status404NotFound)
            return TypedResults.NotFound();
        if (status == StatusCodes.Status400BadRequest)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = [error!] });
        return TypedResults.Problem(error, statusCode: status);
    }

    internal static async Task<Results<NoContent, NotFound, ProblemHttpResult>> Delete(
        int id, HttpContext http, WorkspaceService workspaces, CancellationToken ct)
    {
        var (error, status) = await workspaces.DeleteAsync(http.User.UserId(), id, ct);
        if (status == StatusCodes.Status204NoContent)
            return TypedResults.NoContent();
        if (status == StatusCodes.Status404NotFound)
            return TypedResults.NotFound();
        return TypedResults.Problem(error, statusCode: status);
    }
}
