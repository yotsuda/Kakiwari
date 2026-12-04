using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// `--open-in-code <command>`: new decks are opened in VS Code (the extension registers the server so).
var at = Array.IndexOf(args, "--open-in-code");
if (at >= 0 && at + 1 < args.Length) Kakiwari.Mcp.DeckTools.OpenInCode = args[at + 1];
var rest = at >= 0 ? args.Where((_, i) => i != at && i != at + 1).ToArray() : args;

var builder = Host.CreateApplicationBuilder(rest);
// stdout carries the protocol: logs go to stderr.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddMcpServer(o => o.ServerInstructions = Kakiwari.Mcp.DeckTools.Instructions)
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
await builder.Build().RunAsync();