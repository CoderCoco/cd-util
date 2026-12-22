using CdUtil.Core.Contracts;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.RipCheck;

public class RepairFieldsTests
{
    private static readonly TableOfContents TwoTracks = new(
        new[] { new TocSession(1, 1, 2, 30000) },
        new[] { new TocTrack(1, 1, TrackType.Audio, 0, 15000), new TocTrack(2, 1, TrackType.Audio, 15000, 15000) },
        Array.Empty<byte>());

    // @spec CHECK-016
    [Fact]
    public async Task What_repair_needs_is_passed_on_with_the_entry_where_it_has_it()
    {
        var rig = new Rig();
        rig.Http.Script(_ => true, new FakeHttpTransport.Answer(200, Reply.Xml(
            Reply.Entry(9, new uint[] { 1, 2 }, extra: "npar=\"8\" syndrome=\"AQACAA==\" hasparity=\"http://p.cuetools.net/123\""),
            Reply.Entry(3, new uint[] { 3, 4 }))));

        var lookup = await rig.LookUp(TwoTracks);

        var full = lookup.Entries[0];
        Assert.Equal((8, "AQACAA==", "http://p.cuetools.net/123"), (full.Npar, full.Syndrome, full.ParityAddress));
        var bare = lookup.Entries[1];
        Assert.Equal((0, (string?)null, (string?)null), (bare.Npar, bare.Syndrome, bare.ParityAddress));
    }
}
