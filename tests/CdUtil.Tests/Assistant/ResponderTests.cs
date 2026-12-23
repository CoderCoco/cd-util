using System.Reflection;
using System.Text.Json.Nodes;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;
using CdUtil.Core.Session;

namespace CdUtil.Tests.Assistant;

public class ResponderTests
{
    private static readonly DiscIdentity Playing = new("disc-in-drive");
    private static readonly DiscIdentity Done = new("disc-done");
    private static readonly DateTimeOffset At = new(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);

    private static ItemView Track(int number, ItemDisplayState state = ItemDisplayState.PlacedChecked) => new(
        PartKind.AudioTracks, number, $"Song {number}", state, null,
        state == ItemDisplayState.Flagged
            ? new[] { new FlaggedRegion(FlaggedRegionKind.Disagreement, 750, 150, false, 5) }
            : Array.Empty<FlaggedRegion>(),
        Spots: state == ItemDisplayState.Flagged ? new[] { new TrackSpot(RingMarkKind.Voted, 750, 150) } : null,
        Verdict: new TrackVerdict(TrackVerdictKind.Matches, 7),
        Heard: new[] { new HeardSection(750, 150, false, 3) });

    private static SessionView View() => new(
        null,
        new StatusLine("Reading Made Up Band – Invented Album", StatusTone.Working, null),
        null, null, new SaveFolder(@"X:\Music", 1), null,
        new NowView(Playing, "Made Up Band – Invented Album", new[] { Track(1), Track(2, ItemDisplayState.Flagged) },
            new[] { "a message" }, Array.Empty<DiscAction>(), new ReadSpeed(12.5, 40, null),
            Speeds: new SpeedHistory(new[] { new SpeedSample(At, 12.5, false) }, 40, At)),
        Array.Empty<FinishingEntry>(),
        Array.Empty<NeedsNameEntry>(),
        new[] { new UnfinishedEntry(new DiscIdentity("half"), "Half Done", At) },
        new[] { new ProblemView(new DiscIdentity("bad"), At, "It would not read", @"X:\reports\bad.txt", true, Name: "Bad One") },
        new[] { new FinishedEntry(Done, "Other Band – Finished Album", At, new[] { Track(1, ItemDisplayState.Flagged), Track(2) }) },
        null, Verify: true, EjectWhenRead: false, DiscBeingRead: true)
    {
        DriveReadRetries = 3,
    };

    private static AssistantResponder Responder(
        Func<ViewSnapshot?>? latest = null, Func<LogQuery, IReadOnlyList<string>>? log = null) =>
        new(latest ?? (() => new ViewSnapshot(View(), At)), log ?? (_ => Array.Empty<string>()), "9.9.9");

    private static (JsonNode? Body, string Text, bool IsError) Ask(AssistantResponder responder, string ask, string args = "{}")
    {
        var line = responder.Answer($$"""{"ask":"{{ask}}","args":{{args}}}""");
        Assert.DoesNotContain('\n', line);
        var reply = JsonNode.Parse(line)!;
        var text = reply["text"]!.GetValue<string>();
        var isError = reply["isError"]!.GetValue<bool>();
        return (text.StartsWith('{') ? JsonNode.Parse(text) : null, text, isError);
    }

    // @spec ASK-001, ASK-002
    [Theory]
    [InlineData("eject")]
    [InlineData("start_over")]
    [InlineData("set_verify")]
    [InlineData("rate")]
    [InlineData("forget_disc")]
    public void Anything_but_the_five_questions_is_refused(string ask)
    {
        var (_, text, isError) = Ask(Responder(), ask);

        Assert.True(isError);
        Assert.Contains("9.9.9", text);
    }

    // @spec ASK-003
    [Fact]
    public void The_part_that_answers_is_given_only_a_view_and_a_log_to_read()
    {
        var parameters = Assert.Single(typeof(AssistantResponder).GetConstructors()).GetParameters();

        Assert.Equal(
            new[] { typeof(Func<ViewSnapshot?>), typeof(Func<LogQuery, IReadOnlyList<string>>), typeof(string) },
            parameters.Select(p => p.ParameterType));
        var held = typeof(AssistantResponder).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Select(f => f.FieldType);
        Assert.All(held, type => Assert.Contains(type, parameters.Select(p => p.ParameterType)));
    }

    // @spec ASK-011, ASK-020
    [Fact]
    public void Status_says_what_is_going_on_and_when_that_was_so()
    {
        var body = Ask(Responder(), "status").Body!;

        Assert.Equal("9.9.9", body["appVersion"]!.GetValue<string>());
        Assert.Equal(At, DateTimeOffset.Parse(body["asOf"]!.GetValue<string>()));
        Assert.Equal("Reading Made Up Band – Invented Album", body["status"]!.GetValue<string>());
        Assert.Equal(1, body["lists"]!["finished"]!.GetValue<int>());
        var disc = body["discInDrive"]!;
        Assert.Equal("disc-in-drive", disc["identity"]!.GetValue<string>());
        Assert.Equal(2, disc["tracks"]!.AsArray().Count);
        Assert.Equal(12.5, disc["readSpeed"]!["current"]!.GetValue<double>());
    }

    // @spec ASK-012
    [Fact]
    public void Before_the_first_view_the_app_says_it_is_starting()
    {
        var (_, text, isError) = Ask(Responder(() => null), "status");

        Assert.False(isError);
        Assert.Equal(AssistantNames.Starting, text);
    }

    // @spec ASK-014
    [Fact]
    public void A_question_that_fails_is_answered_saying_so()
    {
        var (_, text, isError) = Ask(Responder(log: _ => throw new IOException("the disk is away")), "log");

        Assert.True(isError);
        Assert.Contains("the disk is away", text);
    }

    // @spec ASK-014
    [Fact]
    public void A_line_that_is_no_question_is_refused()
    {
        var line = Responder().Answer("not json");

        Assert.True(JsonNode.Parse(line)!["isError"]!.GetValue<bool>());
    }

    // @spec ASK-015
    [Fact]
    public void No_picture_is_sent()
    {
        var view = View();
        view = view with { Now = view.Now! with { Cover = new DiscCover(default, null, new byte[] { 1, 2, 3, 4 }, "A", "B") } };
        var responder = Responder(() => new ViewSnapshot(view, At));

        Assert.DoesNotContain("AQIDBA", Ask(responder, "status").Text);
        Assert.DoesNotContain("AQIDBA", Ask(responder, "disc", """{"identity":"disc-in-drive"}""").Text);
    }

    // @spec ASK-021
    [Fact]
    public void Discs_lists_every_list_with_how_many_tracks_are_in_trouble()
    {
        var body = Ask(Responder(), "discs").Body!;

        Assert.Equal("Half Done", body["unfinished"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("It would not read", body["problems"]![0]!["reason"]!.GetValue<string>());
        Assert.Equal(1, body["finished"]![0]!["tracksInTrouble"]!.GetValue<int>());
        Assert.NotNull(body["finishing"]);
        Assert.NotNull(body["needsName"]);
    }

    // @spec ASK-022
    [Fact]
    public void Discs_can_be_narrowed_to_one_list_and_a_name()
    {
        var body = Ask(Responder(), "discs", """{"list":"finished","name":"finished ALBUM"}""").Body!;

        Assert.Single(body["finished"]!.AsArray());
        Assert.Null(body["unfinished"]);
        Assert.Empty(Ask(Responder(), "discs", """{"name":"nothing like it"}""").Body!["finished"]!.AsArray());
    }

    // @spec ASK-016, ASK-023
    [Fact]
    public void A_disc_is_answered_track_by_track()
    {
        var body = Ask(Responder(), "disc", """{"identity":"disc-done"}""").Body!;

        var track = body["tracks"]![0]!;
        Assert.Equal("Flagged", track["state"]!.GetValue<string>());
        var spot = track["spots"]![0]!;
        Assert.Equal("Voted", spot["kind"]!.GetValue<string>());
        Assert.Equal(750, spot["startSector"]!.GetValue<int>());
        Assert.Equal("0:10", spot["start"]!.GetValue<string>());
        Assert.Equal("0:02", spot["length"]!.GetValue<string>());
        Assert.Equal(7, track["matchAgainstOtherRips"]!["rips"]!.GetValue<int>());
        Assert.Equal(3, track["ratedStretches"]![0]!["rating"]!.GetValue<int>());
    }

    // @spec ASK-024
    [Fact]
    public void A_listed_disc_carries_its_problem_and_report()
    {
        var body = Ask(Responder(), "disc", """{"identity":"bad"}""").Body!;

        Assert.Equal(@"X:\reports\bad.txt", body["problems"]![0]!["reportPath"]!.GetValue<string>());
    }

    // @spec ASK-025
    [Fact]
    public void The_disc_in_the_drive_carries_its_read_speeds()
    {
        var body = Ask(Responder(), "disc", """{"identity":"disc-in-drive"}""").Body!;

        Assert.Single(body["readSpeeds"]!.AsArray());
    }

    // @spec ASK-026
    [Fact]
    public void A_disc_the_view_does_not_hold_is_said_to_be_unknown()
    {
        var (_, text, isError) = Ask(Responder(), "disc", """{"identity":"who"}""");

        Assert.True(isError);
        Assert.Contains("No disc", text);
    }

    // @spec ASK-017
    [Fact]
    public void A_very_long_list_is_cut_and_says_by_how_much()
    {
        var view = View() with
        {
            Unfinished = Enumerable.Range(0, 520).Select(i => new UnfinishedEntry(new DiscIdentity($"d{i}"), $"D{i}", At)).ToArray(),
        };

        var body = Ask(Responder(() => new ViewSnapshot(view, At)), "discs").Body!;

        Assert.Equal(500, body["unfinished"]!.AsArray().Count);
        Assert.Equal(20, body["leftOut"]!["unfinished"]!.GetValue<int>());
    }

    // @spec ASK-027
    [Fact]
    public void Settings_are_the_ones_in_effect()
    {
        var body = Ask(Responder(), "settings").Body!;

        Assert.True(body["verify"]!.GetValue<bool>());
        Assert.False(body["ejectWhenRead"]!.GetValue<bool>());
        Assert.True(body["labelDamagedTracks"]!.GetValue<bool>());
        Assert.Equal(3, body["driveReadRetries"]!.GetValue<int>());
        Assert.Equal(@"X:\Music", body["saveFolder"]!.GetValue<string>());
    }

    // @spec ASK-028
    [Theory]
    [InlineData("{}", 100)]
    [InlineData("""{"lines":7}""", 7)]
    [InlineData("""{"lines":99999}""", 1000)]
    [InlineData("""{"lines":-4}""", 1)]
    public void The_log_is_asked_for_within_its_limits(string args, int count)
    {
        LogQuery? asked = null;
        var responder = Responder(log: q =>
        {
            asked = q;
            return new[] { "first", "second" };
        });

        var body = Ask(responder, "log", args).Body!;

        Assert.Equal(count, asked!.Count);
        Assert.Equal(new[] { "first", "second" }, body["lines"]!.AsArray().Select(l => l!.GetValue<string>()));
    }
}
