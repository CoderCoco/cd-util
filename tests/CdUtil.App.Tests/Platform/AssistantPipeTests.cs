using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using CdUtil.App.Platform;
using CdUtil.Core.Assistant;

namespace CdUtil.App.Tests.Platform;

/// <summary>The app's pipe and the helper's client, over a real pipe with a name of the test's own.</summary>
public class AssistantPipeTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    private static string NewName() => "CdUtil.Test.Ask." + Guid.NewGuid().ToString("N");

    private static AssistantClient Client(string name, bool running = true) => new(name, () => running, TimeSpan.FromSeconds(3));

    private static Task<AssistantAnswer> Ask(AssistantClient client, string question = "status") =>
        client.AskAsync(question, new JsonObject { ["lines"] = 2 }, CancellationToken.None);

    private static string Echo(string question) =>
        new JsonObject { ["text"] = question, ["isError"] = false }.ToJsonString();

    // @spec ASK-032
    [Fact]
    public async Task A_question_is_answered_and_so_is_the_next()
    {
        var name = NewName();
        using var pipe = new AssistantPipe(name, Echo, _ => { });

        var first = await Ask(Client(name));
        var second = await Ask(Client(name), "settings");

        Assert.Equal("""{"ask":"status","args":{"lines":2}}""", first.Text);
        Assert.Contains("settings", second.Text);
    }

    // @spec ASK-032
    [Fact]
    public async Task A_long_answer_arrives_whole()
    {
        var name = NewName();
        var long_ = new string('a', 2_000_000);
        using var pipe = new AssistantPipe(name, _ => Echo(long_), _ => { });

        Assert.Equal(long_, (await Ask(Client(name))).Text);
    }

    // @spec ASK-013
    [Fact]
    public async Task Answers_are_made_at_below_normal_priority()
    {
        var name = NewName();
        using var pipe = new AssistantPipe(name, _ => Echo(Thread.CurrentThread.Priority.ToString()), _ => { });

        Assert.Equal("BelowNormal", (await Ask(Client(name))).Text);
    }

    // @spec ASK-030
    [Fact]
    public async Task The_pipe_is_this_accounts_alone_and_shut_to_the_network()
    {
        var name = NewName();
        using var pipe = new AssistantPipe(name, Echo, _ => { });
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(3000);

        var rules = client.GetAccessControl()
            .GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        using var me = WindowsIdentity.GetCurrent();

        Assert.All(rules.Where(r => r.AccessControlType == AccessControlType.Allow), r => Assert.Equal(me.User, r.IdentityReference));
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny
            && r.IdentityReference == new SecurityIdentifier(WellKnownSidType.NetworkSid, null));
    }

    // @spec ASK-033
    [Fact]
    public async Task A_connection_that_says_nothing_is_dropped_and_the_next_served()
    {
        var name = NewName();
        using var pipe = new AssistantPipe(name, Echo, _ => { }, Short);
        using var silent = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await silent.ConnectAsync(3000);

        Assert.False((await Ask(Client(name))).IsError);
    }

    // @spec ASK-033
    [Fact]
    public async Task A_question_too_long_is_not_answered()
    {
        var name = NewName();
        var asked = 0;
        using var pipe = new AssistantPipe(
            name,
            q =>
            {
                asked++;
                return Echo(q);
            },
            _ => { },
            Short);
        using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(3000);
            try
            {
                await client.WriteAsync(Encoding.UTF8.GetBytes(new string('x', 200_000) + "\n"));
            }
            catch (IOException)
            {
                // Dropped part-way through.
            }
        }

        Assert.False((await Ask(Client(name))).IsError);
        Assert.Equal(1, asked);
    }

    // @spec ASK-014
    [Fact]
    public async Task A_failure_to_answer_is_logged_and_the_next_is_served()
    {
        var name = NewName();
        var logged = new List<string>();
        var fail = true;
        using var pipe = new AssistantPipe(
            name, q => fail ? throw new InvalidOperationException("broken") : Echo(q), m => logged.Add(m));

        var first = await Ask(Client(name));
        fail = false;
        var second = await Ask(Client(name));

        Assert.True(first.IsError);
        Assert.Contains("broken", first.Text);
        Assert.False(second.IsError);
        Assert.Contains(logged, m => m.Contains("broken"));
    }

    // @spec ASK-034
    [Fact]
    public void A_name_already_taken_is_logged_and_nothing_is_thrown()
    {
        var name = NewName();
        using var first = new AssistantPipe(name, Echo, _ => { });
        var logged = new List<string>();

        using var second = new AssistantPipe(name, Echo, logged.Add);

        Assert.Contains("could not be made", Assert.Single(logged));
    }

    // @spec ASK-035, ASK-045
    [Fact]
    public async Task A_closed_pipe_no_longer_answers()
    {
        var name = NewName();
        new AssistantPipe(name, Echo, _ => { }).Dispose();

        var answer = await new AssistantClient(name, () => true, Short).AskAsync("status", new JsonObject(), CancellationToken.None);

        Assert.Equal(AssistantNames.NoAnswer, answer.Text);
        Assert.True(answer.IsError);
    }

    // @spec ASK-044
    [Fact]
    public async Task An_app_that_is_not_running_is_said_to_be_so_at_once()
    {
        var watch = Stopwatch.StartNew();

        var answer = await Ask(Client(NewName(), running: false));

        Assert.Equal(AssistantNames.NotRunning, answer.Text);
        Assert.False(answer.IsError);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2));
    }

    // @spec ASK-031
    [Fact]
    public void A_data_folder_of_its_own_gives_a_pipe_of_its_own()
    {
        Assert.Equal("CdUtil.Ask.S-1", AssistantNames.Pipe("S-1", null));
        Assert.Equal(AssistantNames.Pipe("S-1", @"C:\trial"), AssistantNames.Pipe("S-1", @"c:\TRIAL\"));
        Assert.NotEqual(AssistantNames.Pipe("S-1", null), AssistantNames.Pipe("S-1", @"C:\trial"));
    }
}
