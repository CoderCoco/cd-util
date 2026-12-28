using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>MusicBrainz as Naming sees it, answering whatever the test last told it to.</summary>
internal sealed class FakeMusicBrainz : IMusicBrainzClient
{
    private Func<string, Task<OnlineReply<MbDiscLookup>>> onLookup =
        _ => Task.FromResult(new OnlineReply<MbDiscLookup>(true, new MbDiscLookup(MbDiscMatch.None, Array.Empty<MbRelease>()), null));

    private Func<string, string?, Task<OnlineReply<IReadOnlyList<MbRelease>>>> onSearch =
        (_, _) => Task.FromResult(new OnlineReply<IReadOnlyList<MbRelease>>(true, Array.Empty<MbRelease>(), null));

    public List<(string DiscId, TableOfContents Toc)> Lookups { get; } = new();
    public List<(string Album, string? Artist)> Searches { get; } = new();
    public List<string> ReleaseRequests { get; } = new();

    /// <summary>Releases whose first answer comes only after the server was busy.</summary>
    public HashSet<string> BusyOnce { get; } = new();

    /// <summary>
    /// What fetching a release by identifier gives. A release not listed here is given as it
    /// appeared in an earlier lookup or search reply.
    /// </summary>
    public Dictionary<string, MbRelease> Releases { get; } = new();

    private readonly Dictionary<string, MbRelease> seen = new();

    public void LookupReturns(OnlineReply<MbDiscLookup> reply) => onLookup = _ => Task.FromResult(reply);

    public void LookupReturns(Func<string, OnlineReply<MbDiscLookup>> replyFor) => onLookup = id => Task.FromResult(replyFor(id));

    /// <summary>Every lookup from now on waits for the returned source.</summary>
    public TaskCompletionSource<OnlineReply<MbDiscLookup>> LookupHangs()
    {
        var source = new TaskCompletionSource<OnlineReply<MbDiscLookup>>(TaskCreationOptions.RunContinuationsAsynchronously);
        onLookup = _ => source.Task;
        return source;
    }

    public void SearchReturns(OnlineReply<IReadOnlyList<MbRelease>> reply) => onSearch = (_, _) => Task.FromResult(reply);

    public void SearchReturns(Func<string, string?, OnlineReply<IReadOnlyList<MbRelease>>> replyFor)
        => onSearch = (album, artist) => Task.FromResult(replyFor(album, artist));

    public Task<OnlineReply<MbDiscLookup>> LookupDiscAsync(string discId, TableOfContents tableOfContents, CancellationToken cancellationToken)
    {
        Func<string, Task<OnlineReply<MbDiscLookup>>> answer;
        lock (Lookups)
        {
            Lookups.Add((discId, tableOfContents));
            answer = onLookup;
        }

        return Remember(answer(discId), r => r.Releases);
    }

    /// <summary>Attempts the next search says it made, before it answers.</summary>
    public List<LookupAttempt> Attempts { get; } = new();

    public Task<OnlineReply<IReadOnlyList<MbRelease>>> SearchReleasesAsync(
        string album, string? artist, CancellationToken cancellationToken, IProgress<LookupAttempt>? retrying = null,
        int fewestTracks = 0)
    {
        foreach (var attempt in Attempts)
        {
            retrying?.Report(attempt);
        }

        Func<string, string?, Task<OnlineReply<IReadOnlyList<MbRelease>>>> answer;
        lock (Searches)
        {
            Searches.Add((album, artist));
            answer = onSearch;
        }

        return Remember(answer(album, artist), r => r);
    }

    private readonly Dictionary<string, TaskCompletionSource> held = new();

    /// <summary>The fetch of this release stays open until the returned source is completed.</summary>
    public TaskCompletionSource HoldRelease(string releaseId)
        => held[releaseId] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<OnlineReply<MbRelease>> GetReleaseAsync(string releaseId, CancellationToken cancellationToken)
    {
        if (held.TryGetValue(releaseId, out var hold))
        {
            await hold.Task;
        }

        var reply = await FetchAsync(releaseId);
        return reply with { Busy = BusyOnce.Remove(releaseId) };
    }

    private Task<OnlineReply<MbRelease>> FetchAsync(string releaseId)
    {
        lock (seen)
        {
            ReleaseRequests.Add(releaseId);
            var found = Releases.TryGetValue(releaseId, out var release) || seen.TryGetValue(releaseId, out release);
            return Task.FromResult(found
                ? new OnlineReply<MbRelease>(true, release, null)
                : new OnlineReply<MbRelease>(false, null, "no such release"));
        }
    }

    // Completes synchronously with the reply when the reply is already there.
    private Task<OnlineReply<T>> Remember<T>(Task<OnlineReply<T>> reply, Func<T, IReadOnlyList<MbRelease>> releasesOf)
    {
        void Note(OnlineReply<T> answered)
        {
            if (answered.Value is not { } value)
            {
                return;
            }

            lock (seen)
            {
                foreach (var release in releasesOf(value))
                {
                    seen[release.Id] = release;
                }
            }
        }

        if (reply.IsCompletedSuccessfully)
        {
            Note(reply.Result);
            return reply;
        }

        return Later();

        async Task<OnlineReply<T>> Later()
        {
            var answered = await reply;
            Note(answered);
            return answered;
        }
    }
}

/// <summary>Cover Art Archive as Naming sees it. With nothing set up, a release or group has no cover.</summary>
internal sealed class FakeCoverArt : ICoverArtClient
{
    public Dictionary<string, OnlineReply<byte[]>> ForRelease { get; } = new();
    public Dictionary<string, OnlineReply<byte[]>> ForReleaseGroup { get; } = new();
    public List<string> ReleaseRequests { get; } = new();
    public List<string> ReleaseGroupRequests { get; } = new();

    public static OnlineReply<byte[]> Cover(byte[] image) => new(true, image, null);
    public static OnlineReply<byte[]> NoCover() => new(true, null, null);
    public static OnlineReply<byte[]> NoAnswer() => new(false, null, "timed out");

    /// <summary>When set, a release's cover does not arrive until this is completed.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public async Task<OnlineReply<byte[]>> GetFrontCoverForReleaseAsync(string releaseId, CancellationToken cancellationToken)
    {
        if (Hold is { } hold)
        {
            await hold.Task;
        }

        return await CoverForAsync(releaseId);
    }

    private Task<OnlineReply<byte[]>> CoverForAsync(string releaseId)
    {
        lock (ReleaseRequests)
        {
            ReleaseRequests.Add(releaseId);
            return Task.FromResult(ForRelease.TryGetValue(releaseId, out var reply) ? reply : NoCover());
        }
    }

    public Task<OnlineReply<byte[]>> GetFrontCoverForReleaseGroupAsync(string releaseGroupId, CancellationToken cancellationToken)
    {
        lock (ReleaseRequests)
        {
            ReleaseGroupRequests.Add(releaseGroupId);
            return Task.FromResult(ForReleaseGroup.TryGetValue(releaseGroupId, out var reply) ? reply : NoCover());
        }
    }
}
