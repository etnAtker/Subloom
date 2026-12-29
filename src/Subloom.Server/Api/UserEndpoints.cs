using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Subloom.Server.Services.Accounts;

namespace Subloom.Server.Api;

internal static class UserEndpoints
{
    internal static void MapUsers(this IEndpointRouteBuilder routes)
    {
        var users = routes.MapGroup("/api/users").RequireAuthorization("admin").AddEndpointFilter(ApiRoutes.HandleErrors);
        users.MapGet("/", (AccountService accounts) => accounts.ListAsync());
        users.MapPost("/", async (Credentials input, AccountService accounts) =>
        {
            await accounts.CreateAsync(input, false);
            return Results.NoContent();
        });
        users.MapPatch("/{id:guid}", async (Guid id, EditUser edit, AccountService accounts) =>
        {
            await accounts.UpdateAsync(id, edit);
            return Results.NoContent();
        }).WithTags("AccountEndpoints");
    }
}
