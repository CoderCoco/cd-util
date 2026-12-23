using System.Text.Json.Nodes;
using CdUtil.Core.Assistant;

namespace CdUtil.Tests.Assistant;

public class McpServerTests
{
    private readonly List<(string Question, string Args)> _asked = new();

    private async Task<IReadOnlyList<JsonNode>> Run(params string[] lines)
    {
        var server = new McpServer(
            (question, args, _) =>
            {
                _asked.Add((question, args.ToJsonString()));
                return Task.FromResult(new AssistantAnswer("the answer"));
            },
            "9.9.9");
        var output = new StringWriter();

        await server.RunAsync(new StringReader(string.Join("\n", lines)), output, CancellationToken.None);

        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
    }

    private static string Request(int id, string method, string parameters = "{}") =>
        $$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{parameters}}}""";

    // @spec ASK-040, ASK-041, ASK-042
    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("1999-01-01", "2025-11-25")]
    public async Task It_initializes_with_a_version_it_speaks(string asked, string given)
    {
        var replies = await Run(
            Request(1, "initialize", $$"""{"protocolVersion":"{{asked}}"}"""),
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""");

        var result = Assert.Single(replies)["result"]!;
        Assert.Equal(given, result["protocolVersion"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
    }

    // @spec ASK-043, ASK-001
    [Fact]
    public async Task It_lists_five_tools_all_read_only()
    {
        var tools = Assert.Single(await Run(Request(1, "tools/list")))["result"]!["tools"]!.AsArray();

        Assert.Equal(
            new[] { "get_status", "list_discs", "get_disc", "get_settings", "get_log" },
            tools.Select(t => t!["name"]!.GetValue<string>()));
        Assert.All(tools, t => Assert.True(t!["annotations"]!["readOnlyHint"]!.GetValue<bool>()));
    }

    // @spec ASK-040
    [Theory]
    [InlineData("get_status", "status")]
    [InlineData("list_discs", "discs")]
    [InlineData("get_disc", "disc")]
    [InlineData("get_settings", "settings")]
    [InlineData("get_log", "log")]
    public async Task A_tool_call_asks_the_app_its_question(string tool, string question)
    {
        var reply = Assert.Single(await Run(Request(4, "tools/call", $$"""{"name":"{{tool}}","arguments":{"lines":2} }""")));

        Assert.Equal((question, """{"lines":2}"""), Assert.Single(_asked));
        Assert.Equal("the answer", reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.False(reply["result"]!["isError"]!.GetValue<bool>());
    }

    // @spec ASK-001, ASK-040
    [Fact]
    public async Task An_unknown_tool_asks_the_app_nothing()
    {
        var reply = Assert.Single(await Run(Request(4, "tools/call", """{"name":"eject"}""")));

        Assert.Equal(-32602, reply["error"]!["code"]!.GetValue<int>());
        Assert.Empty(_asked);
    }

    // @spec ASK-040
    [Fact]
    public async Task It_pings_refuses_the_rest_and_carries_on_past_rubbish()
    {
        var replies = await Run("rubbish", Request(1, "server/discover"), "", Request(2, "ping"));

        Assert.Equal(-32700, replies[0]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, replies[1]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(2, replies[2]["id"]!.GetValue<int>());
        Assert.NotNull(replies[2]["result"]);
    }
}
