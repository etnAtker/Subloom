using Subloom.Server.Background;
using Subloom.Server.Services.Maintenance;
using Subloom.Server.Services.Distribution;
using Subloom.Server.Services.Accounts;
using Subloom.Server.Services.Sharing;
using Subloom.Server.Services.Profiles;
using Subloom.Server.Services.Resources;
using Subloom.Server.Api;
using Subloom.Contracts;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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
        services.AddScoped<ProfileBuildService>();
        services.AddScoped<ResourceUpdateService>();
        services.AddScoped<MaintenanceService>();
        services.AddScoped<DistributionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<MirrorService>();
        services.AddScoped<SharingService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<ResourceService>();
        services.AddScoped<RemoteResourceService>();
        services.AddDataProtection().SetApplicationName("Subloom")
            .PersistKeysToFileSystem(data.CreateSubdirectory("keys"));
        services.AddDbContext<SubloomDbContext>(o => o.UseSqlite(connection.ToString()));
        services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "Subloom.Session";
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Events.OnRedirectToLogin = c => Status(c.Response, 401);
                o.Events.OnRedirectToAccessDenied = c => Status(c.Response, 403);
                o.Events.OnValidatePrincipal = async c =>
                {
                    var db = c.HttpContext.RequestServices.GetRequiredService<SubloomDbContext>();
                    var account = await db.Users.FindAsync(Guid.Parse(c.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!));
                    if (account is null || account.DisabledAt != null ||
                        account.SessionVersion.ToString() != c.Principal!.FindFirstValue("version"))
                        c.RejectPrincipal();
                };
            });
        services.AddAuthorizationBuilder().AddPolicy("admin", p => p.RequireRole("admin"));
        services.AddAntiforgery(o => o.HeaderName = "X-CSRF");
        var limits = Limits.Read();
        services.AddSingleton(limits);
        services.AddSingleton<PublicHttp>();
        services.AddSingleton<Connections>();
        services.AddSingleton<IOutlet, Outlet>();
        services.AddHostedService<MaintenanceWorker>();
        services.AddSingleton<UpdateCoordinator>();
        services.AddHostedService<UpdateScheduler>();
        services.AddSignalR(o => o.MaximumReceiveMessageSize = limits.MaxBytes + 65536L)
            .AddMessagePackProtocol();
        services.AddOpenApi();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
    }

    private static Task Status(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }

    public static async Task ConfigureServerAsync(this WebApplication app)
    {
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SubloomDbContext>().Database.MigrateAsync();

        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Subloom.Server");
        log.LogInformation("数据库迁移完成，数据目录 {Directory}", app.Configuration["DATA_DIR"]);
        var forwarded = new ForwardedHeadersOptions
        {
            ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
        };
        forwarded.KnownProxies.Clear();
        forwarded.KnownIPNetworks.Clear();
        app.UseForwardedHeaders(forwarded);
        if (app.Environment.IsDevelopment()) app.MapOpenApi();
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (ctx.File.Name == "index.html") ctx.Context.Response.Headers.CacheControl = "no-cache";
            }
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.Headers.CacheControl = "no-cache, no-store";
                ctx.Response.Headers.Pragma = "no-cache";
                if (!HttpMethods.IsGet(ctx.Request.Method) &&
                    !await ctx.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(ctx))
                {
                    ctx.Response.StatusCode = 400;
                    return;
                }
            }
            try { await next(); }
            catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                log.LogError("请求 {TraceId} 失败，端点 {Endpoint}，原因 {Reason}",
                    ctx.TraceIdentifier, ctx.GetEndpoint()?.DisplayName, ex.GetBaseException().GetType().Name);
                ctx.Response.StatusCode = 500;
                return;
            }
            if (HttpMethods.IsGet(ctx.Request.Method)) return;
            var path = ctx.Request.Path;
            if (ctx.Response.StatusCode == 401 && path.StartsWithSegments("/api/auth/login"))
                log.LogWarning("登录失败，请求 {TraceId}", ctx.TraceIdentifier);
            if (path.StartsWithSegments("/api/users") || path.StartsWithSegments("/api/maintenance") || path.StartsWithSegments("/api/mirrors")
                || path.StartsWithSegments("/api/auth/password") || path.StartsWithSegments("/api/auth/initialize") || path.StartsWithSegments("/api/agents"))
                log.Log(ctx.Response.StatusCode < 400 ? LogLevel.Information : LogLevel.Warning,
                    "管理操作 {Endpoint}，操作人 {UserId}，状态 {Status}",
                    ctx.GetEndpoint()?.DisplayName, ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "初始化", ctx.Response.StatusCode);
        });
        app.MapHub<AgentHub>("/hub/agent");
        app.MapAccounts();
        app.MapUsers();
        app.MapServerApi();
    }
}
