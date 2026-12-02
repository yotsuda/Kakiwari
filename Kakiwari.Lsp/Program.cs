using Kakiwari.Lsp;

var rpc = Server.Listen(Console.OpenStandardOutput(), Console.OpenStandardInput());
await rpc.Completion;
