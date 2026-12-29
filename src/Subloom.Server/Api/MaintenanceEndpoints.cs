using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Subloom.Server.Services.Maintenance;

namespace Subloom.Server.Api;

internal static class MaintenanceEndpoints
{
    internal static void MapMaintenance(this RouteGroupBuilder api)
    {
        var system = api.MapGroup("/maintenance").RequireAuthorization("admin");
        system.MapGet("/retention", (MaintenanceService service) => service.PolicyAsync()).WithTags("Maintenance");
        system.MapPut("/retention", async (Retention policy, MaintenanceService service) =>
        {
            await service.SetPolicyAsync(policy);
            return Results.NoContent();
        });
        system.MapPost("/cleanup", (MaintenanceService service) => service.CleanAsync()).WithTags("Maintenance");
        system.MapPost("/backup", (MaintenanceService service) => service.BackupAsync()).WithTags("Maintenance");
    }
}
