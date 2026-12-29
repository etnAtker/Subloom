using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Subloom.Transport;

namespace Subloom.Agent;

public static class AgentHost
{
    public static Task RunAsync(HostApplicationBuilder builder)
    {
        builder.Services.AddSingleton(Limits.Read());
        builder.Services.AddSingleton<PublicHttp>();
        builder.Services.AddHostedService<AgentWorker>();
        return builder.Build().RunAsync();
    }
}
