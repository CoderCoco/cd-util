using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CdUtil.Core.Assistant;

/// <summary>Puts one question to the running app over its pipe.</summary>
// @spec ASK-044, ASK-045, ASK-046
public sealed class AssistantClient
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _pipeName;
    private readonly Func<bool> _appRunning;
    private readonly TimeSpan _timeout;

    public AssistantClient(string pipeName, Func<bool> appRunning, TimeSpan? timeout = null)
    {
        _pipeName = pipeName;
        _appRunning = appRunning;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task<AssistantAnswer> AskAsync(string question, JsonObject arguments, CancellationToken cancellationToken)
    {
        if (!_appRunning())
        {
            return new AssistantAnswer(AssistantNames.NotRunning);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(_timeout);
        try
        {
            // CurrentUserOnly refuses a pipe that another account made under this name.
            await using var pipe = new NamedPipeClientStream(
                ".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(patience.Token);
            var line = new JsonObject { ["ask"] = question, ["args"] = arguments.DeepClone() }.ToJsonString() + "\n";
            await pipe.WriteAsync(Utf8.GetBytes(line), patience.Token);
            using var reader = new StreamReader(pipe, Utf8);
            var reply = await reader.ReadLineAsync(patience.Token);
            if (reply is null || JsonNode.Parse(reply) is not JsonObject answer)
            {
                return new AssistantAnswer(AssistantNames.NoAnswer, IsError: true);
            }

            return new AssistantAnswer(answer["text"]!.GetValue<string>(), answer["isError"]!.GetValue<bool>());
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or JsonException
            or UnauthorizedAccessException or TimeoutException && !cancellationToken.IsCancellationRequested)
        {
            return new AssistantAnswer(AssistantNames.NoAnswer, IsError: true);
        }
    }
}
