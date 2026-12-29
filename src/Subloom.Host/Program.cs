using Subloom.Agent;
using Subloom.Server;

var mode = args.FirstOrDefault() switch
{
    null => "server",
    string option when option.StartsWith('-') => "server",
    "server" or "agent" => args[0],
    _ => throw new ArgumentException("启动模式必须为 server 或 agent")
};
var options = args.FirstOrDefault() == mode ? args[1..] : args;
if (mode == "agent")
{
    var agent = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = options, ContentRootPath = AppContext.BaseDirectory
    });
    Diagnostics.Configure(agent);
    await AgentHost.RunAsync(agent);
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = options, ContentRootPath = AppContext.BaseDirectory
});
var data = builder.Configuration["DATA_DIR"] ?? Path.GetFullPath(
    new DirectoryInfo(AppContext.BaseDirectory).Name == "dist" ? "../data" : "data", AppContext.BaseDirectory);
builder.Configuration["DATA_DIR"] = data;
Diagnostics.Configure(builder, data);
builder.AddServer();
var app = builder.Build();
await app.ConfigureServerAsync();
await app.RunAsync();

public partial class Program;
