using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Subloom.Contracts;
using Subloom.Server.Api;
using Subloom.Server.Background;
using Subloom.Server.Infrastructure.Authentication;
using Subloom.Server.Infrastructure.Middleware;
using Subloom.Server.Services.Accounts;
using Subloom.Server.Services.Agents;
using Subloom.Server.Services.Distribution;
using Subloom.Server.Services.Maintenance;
using Subloom.Server.Services.Profiles;
using Subloom.Server.Services.Resources;
using Subloom.Server.Services.Sharing;
using Subloom.Transport;

namespace Subloom.Server;

public static class ServerSetup
{
    public static void AddServer(this WebApplicationBuilder builder)
    {
        var data = Directory.CreateDirectory(builder.Configuration["DATA_DIR"]
            ?? Path.Combine(builder.Environment.ContentRootPath, "data"));
        var connection = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(data.FullName, "subloom.db"),
            ForeignKeys = true
        };
        var services = builder.Services;
        services.AddDataProtection().SetApplicationName("Subloom")
            .PersistKeysToFileSystem(data.CreateSubdirectory("keys"));
        services.AddDbContext<SubloomDbContext>(o => o.UseSqlite(connection.ToString()));
        services.AddServerAuthentication();
        services.AddMemoryCache();
        services.AddResponseCompression(options => options.EnableForHttps = true);

        services.AddScoped<AccountService>();
        services.AddScoped<AgentService>();
        services.AddScoped<DistributionService>();
        services.AddScoped<MaintenanceService>();
        services.AddScoped<MirrorService>();
        services.AddScoped<ProfileBuildService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<RemoteResourceService>();
        services.AddScoped<ResourceService>();
        services.AddScoped<ResourceUpdateService>();
        services.AddScoped<SharingService>();
        services.AddScoped<GrantCleanup>();

        var limits = Limits.Read();
        services.AddSingleton(limits);
        services.AddSingleton<PublicHttp>();
        services.AddSingleton<AgentConnections>();
        services.AddSingleton<IOutlet, Outlet>();
        services.AddSingleton<UpdateCoordinator>();
        services.AddHostedService<UpdateScheduler>();
        services.AddHostedService<MaintenanceWorker>();

        services.AddSignalR(o => o.MaximumReceiveMessageSize = limits.MaxBytes + 65536L)
            .AddMessagePackProtocol();
        services.AddOpenApi();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
    }

    public static async Task ConfigureServerAsync(this WebApplication app)
    {
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SubloomDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<GrantCleanup>().RepairAsync();
        }

        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Subloom.Server");
        log.LogInformation("Server 启动，版本 {Version}，数据库迁移完成，数据目录 {Directory}",
            BuildVersion.Informational, app.Configuration["DATA_DIR"]);
        app.UseServerPipeline(log);
        app.MapHub<AgentHub>("/hub/agent");
        app.MapAccounts();
        app.MapUsers();
        app.MapServerApi();
    }
}
