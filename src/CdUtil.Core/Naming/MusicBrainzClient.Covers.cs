using CdUtil.Core.Contracts;

namespace CdUtil.Core.Naming;

// The releases a cover search tries: named only, since their tracks are of no use to it.
public sealed partial class MusicBrainzClient : IReleaseFinder
{
    // @spec NAME-162
    public async Task<OnlineReply<IReadOnlyList<string>>> FindReleaseIdsAsync(string text, CancellationToken cancellationToken)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Any(char.IsLetterOrDigit))
            .Select(w => $"(release:{Phrase(w)} OR artist:{Phrase(w)})")
            .ToList();
        if (words.Count == 0)
        {
            return new OnlineReply<IReadOnlyList<string>>(true, Array.Empty<string>(), null);
        }

        var query = Uri.EscapeDataString(string.Join(" AND ", words));
        var reply = await GetAsync<IReadOnlyList<Found>>(
            $"{Root}release?query={query}&limit={SearchLimit}&fmt=json",
            root => Items(root, "releases").Select(FoundRelease).OfType<Found>().ToList(),
            () => Array.Empty<Found>(),
            cancellationToken);
        if (!reply.Answered)
        {
            return new OnlineReply<IReadOnlyList<string>>(false, null, reply.Error, reply.Failure);
        }

        // Editions of one group mostly share a picture, so each group is tried once first.
        var ids = reply.Value!
            .GroupBy(f => f.Group ?? f.Id)
            .SelectMany(g => g.Select((f, place) => (f.Id, place)))
            .OrderBy(f => f.place > 0)
            .Select(f => f.Id)
            .ToList();
        return new OnlineReply<IReadOnlyList<string>>(true, ids, null);
    }
}
