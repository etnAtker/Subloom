using Serilog;
using Serilog.Events;

internal static class Diagnostics
{
    private const string Format = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}";

    public static void Configure(IHostApplicationBuilder host, string? data = null)
    {
        var settings = host.Configuration.GetSection("Logs");
        var log = new LoggerConfiguration()
            .MinimumLevel.Is(settings.GetValue("MinimumLevel", LogEventLevel.Information))
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .WriteTo.Console(settings.GetValue("ConsoleLevel", LogEventLevel.Information), outputTemplate: Format);

        if (data != null)
        {
            var directory = Directory.CreateDirectory(Path.Combine(data, "logs"));
            var bytes = settings.GetValue("FileSizeMiB", 20L) * 1024 * 1024;
            void FileLog(string prefix, LogEventLevel level, int days) =>
                log.WriteTo.File(Path.Combine(directory.FullName, prefix + "-.log"), level,
                    outputTemplate: Format, rollingInterval: RollingInterval.Day, fileSizeLimitBytes: bytes,
                    rollOnFileSizeLimit: true, retainedFileCountLimit: null,
                    retainedFileTimeLimit: TimeSpan.FromDays(days));
            FileLog("subloom", LogEventLevel.Verbose, settings.GetValue("RetentionDays", 14));
            FileLog("error", LogEventLevel.Error, settings.GetValue("ErrorRetentionDays", 30));
        }

        host.Logging.ClearProviders();
        host.Logging.SetMinimumLevel(LogLevel.Trace);
        host.Logging.AddSerilog(log.CreateLogger(), dispose: true);
    }
}
