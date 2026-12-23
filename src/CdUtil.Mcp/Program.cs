using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using CdUtil.Core.Assistant;

[assembly: SupportedOSPlatform("windows")]

// What an assistant such as Claude Code starts: it speaks MCP on standard input and output, and
// puts each question to the running app over its pipe.
using var account = WindowsIdentity.GetCurrent();
var dataFolder = Environment.GetEnvironmentVariable("CDUTIL_DATA_DIR");
var client = new AssistantClient(AssistantNames.Pipe(account.User!.Value, dataFolder), AppRunning);
var server = new McpServer(client.AskAsync, typeof(McpServer).Assembly.GetName().Version!.ToString(3));

var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var input = new StreamReader(Console.OpenStandardInput(), utf8);
await using var output = new StreamWriter(Console.OpenStandardOutput(), utf8);
await server.RunAsync(input, output, CancellationToken.None);

static bool AppRunning()
{
    if (!Mutex.TryOpenExisting(AssistantNames.AppMutex, out var mutex))
    {
        return false;
    }

    mutex.Dispose();
    return true;
}
