using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
// stdout carries the protocol: logs go to stderr.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddMcpServer(o => o.ServerInstructions = Kakiwari.Mcp.DeckTools.Instructions)
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
await builder.Build().RunAsync();
