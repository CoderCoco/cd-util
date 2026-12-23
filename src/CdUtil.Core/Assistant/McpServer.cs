using System.Text.Json;
using System.Text.Json.Nodes;

namespace CdUtil.Core.Assistant;

/// <summary>
/// The Model Context Protocol, as far as a server with tools only needs it: one JSON message a
/// line in, one a line out.
/// </summary>
// @spec ASK-040, ASK-041, ASK-042, ASK-043
public sealed class McpServer
{
    private const string Newest = "2025-11-25";
    private const string Older = "2025-06-18";

    private static readonly (string Name, string Question, string Description, string Schema)[] Tools =
    {
        ("get_status", "status",
            "What the running CD ripper is doing now: status, drive, save folder, and the disc in the drive with each track's progress, read speed, time left and extra reads.",
            """{"type":"object","properties":{}}"""),
        ("list_discs", "discs",
            "The discs the ripper knows of: finishing, needing a name, unfinished, problem and finished discs, with their identities.",
            """{"type":"object","properties":{"list":{"type":"string","enum":["finishing","needsName","unfinished","problems","finished"],"description":"Only this list."},"name":{"type":"string","description":"Only names containing this text."}}}"""),
        ("get_disc", "disc",
            "One disc in full: each track's state, damaged spots, re-reads, repair, match against other rips and the person's ratings.",
            """{"type":"object","properties":{"identity":{"type":"string","description":"The disc's identity, from get_status or list_discs."}},"required":["identity"]}"""),
        ("get_settings", "settings", "The ripper's settings in effect.", """{"type":"object","properties":{}}"""),
        ("get_log", "log",
            "The ripper's most recent log lines, oldest first.",
            """{"type":"object","properties":{"lines":{"type":"integer","description":"How many; 100 unless given, at most 1000."},"containing":{"type":"string","description":"Only lines containing this text."},"identity":{"type":"string","description":"Only lines about this disc."}}}"""),
    };

    private readonly Func<string, JsonObject, CancellationToken, Task<AssistantAnswer>> _ask;
    private readonly string _version;

    public McpServer(Func<string, JsonObject, CancellationToken, Task<AssistantAnswer>> ask, string version)
    {
        _ask = ask;
        _version = version;
    }

    /// <summary>Serves until the input ends.</summary>
    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        while (await input.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (await HandleAsync(line, cancellationToken) is { } reply)
            {
                // A line feed alone, whatever the platform's line ending.
                await output.WriteAsync(reply.ToJsonString() + "\n");
                await output.FlushAsync(cancellationToken);
            }
        }
    }

    private async Task<JsonObject?> HandleAsync(string line, CancellationToken cancellationToken)
    {
        JsonObject request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject ?? throw new JsonException();
        }
        catch (JsonException)
        {
            return Error(null, -32700, "Parse error");
        }

        var id = request["id"];
        var method = (request["method"] as JsonValue)?.ToString();
        if (id is null || method is null)
        {
            // A notification, or an answer to something never asked.
            return null;
        }

        var parameters = request["params"] as JsonObject ?? new JsonObject();
        return method switch
        {
            "initialize" => Result(id, new JsonObject
            {
                ["protocolVersion"] = (parameters["protocolVersion"] as JsonValue)?.ToString() == Older ? Older : Newest,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                ["serverInfo"] = new JsonObject { ["name"] = "cdutil", ["version"] = _version },
                ["instructions"] = "Read-only questions about the CD ripper running on this PC. Nothing here can change it.",
            }),
            "ping" => Result(id, new JsonObject()),
            "tools/list" => Result(id, new JsonObject { ["tools"] = new JsonArray(Tools.Select(Listed).ToArray()) }),
            "tools/call" => await CallAsync(id, parameters, cancellationToken),
            _ => Error(id, -32601, "Method not found"),
        };
    }

    private static JsonNode? Listed((string Name, string Question, string Description, string Schema) tool) => new JsonObject
    {
        ["name"] = tool.Name,
        ["description"] = tool.Description,
        ["inputSchema"] = JsonNode.Parse(tool.Schema),
        ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["openWorldHint"] = false },
    };

    private async Task<JsonObject> CallAsync(JsonNode id, JsonObject parameters, CancellationToken cancellationToken)
    {
        var name = (parameters["name"] as JsonValue)?.ToString();
        var tool = Tools.FirstOrDefault(t => t.Name == name);
        if (tool.Name is null)
        {
            return Error(id, -32602, $"Unknown tool: {name}");
        }

        var arguments = parameters["arguments"] is JsonObject given ? (JsonObject)given.DeepClone() : new JsonObject();
        var answer = await _ask(tool.Question, arguments, cancellationToken);
        return Result(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = answer.Text }),
            ["isError"] = answer.IsError,
        });
    }

    private static JsonObject Result(JsonNode id, JsonObject result) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}
