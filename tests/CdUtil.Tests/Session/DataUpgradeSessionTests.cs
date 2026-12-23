using CdUtil.Core.Contracts;
using CdUtil.Core.DataVersions;

namespace CdUtil.Tests.Session;

public sealed class DataUpgradeSessionTests
{
    // @spec DATA-012, DATA-017, DATA-021
    [Theory]
    [InlineData(true, false, false, "could not be backed up")]
    [InlineData(false, true, false, "settings could not be upgraded")]
    [InlineData(false, false, true, "data-v1")]
    public void What_could_not_be_upgraded_is_said_at_start(bool backup, bool settings, bool retired, string words)
    {
        var h = new SessionHarness();
        h.Upgrade.Result = new UpgradeResult(
            backup, settings, Array.Empty<DiscIdentity>(), retired ? new[] { "a.json" } : Array.Empty<string>());

        h.Start();

        Assert.Contains(h.Events.Notifications, n => n.Text.Contains(words));
    }

    // @spec DATA-016
    [Fact]
    public void A_disc_whose_data_was_not_upgraded_is_listed_as_a_problem_and_not_processed()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        h.Records.NotUpgraded.Add(disc.Id);

        h.Insert(disc);

        Assert.Equal(disc.Id, Assert.Single(h.View.Problems).Disc);
        Assert.Empty(h.Records.Created);
        Assert.Empty(h.Handlers.ProcessCalls);
    }
}
