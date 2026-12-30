using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Subloom.Server.Infrastructure.Middleware;

internal static class RequestPipeline
{
    internal static void UseServerPipeline(this WebApplication app, ILogger log)
    {
        var forwarded = new ForwardedHeadersOptions
        {
            ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
        };
        forwarded.KnownProxies.Clear();
        forwarded.KnownIPNetworks.Clear();
        app.UseForwardedHeaders(forwarded);
        // 仅压缩静态资源和不含凭据的管理查询。
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/assets")
            || ctx.Request.Path.StartsWithSegments("/api/catalog")
            || ctx.Request.Path.StartsWithSegments("/api/tasks")
            || ctx.Request.Path == "/api/profiles/nodes",
            branch => branch.UseResponseCompression());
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
    }
}
