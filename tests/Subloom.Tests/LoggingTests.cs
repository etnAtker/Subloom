using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Subloom.Tests;

public class LoggingTests
{
    [Fact]
    public async Task RollsFilesAndSeparatesErrors()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "data", Guid.NewGuid().ToString());
        await using (var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("DATA_DIR", dir).UseSetting("Logs:FileSizeMiB", "1").UseSetting("Logs:ConsoleLevel", "Fatal")))
        {
            var logger = app.Services.GetRequiredService<ILogger<LoggingTests>>();
            logger.LogDebug("debug-marker");
            logger.LogWarning("warning-marker");
            logger.LogInformation("{Payload}", new string('a', 1024 * 1024));
            logger.LogError("error-marker");
        }
        var logs = Path.Combine(dir, "logs");
        var files = Directory.GetFiles(logs, "subloom-*.log");
        Assert.True(files.Length >= 2);
        var main = string.Concat(files.Select(File.ReadAllText));
        Assert.DoesNotContain("debug-marker", main);
        Assert.Contains("warning-marker", main);
        Assert.Contains("error-marker", main);
        var errors = File.ReadAllText(Assert.Single(Directory.GetFiles(logs, "error-*.log")));
        Assert.Contains("[ERR] [Subloom.Tests.LoggingTests] error-marker", errors);
        Assert.DoesNotContain("warning-marker", errors);
    }
}
