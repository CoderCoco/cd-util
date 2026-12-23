namespace CdUtil.Core.Contracts;

/// <summary>
/// How gathering one part of a disc description ended. <see cref="Absent"/> is the explicit
/// "no volume" / "none" answer, as distinct from a part that failed. Serves DISC-002, DISC-009.
/// </summary>
public enum GatherStatus
{
    Gathered,
    Absent,
    Failed,
}

/// <summary>
/// One independently gathered part of a disc description: its value, or that it is absent, or
/// that it failed together with its error. Serves DISC-002, DIAG-022.
/// </summary>
public sealed record DescriptionPart<T>(GatherStatus Status, T? Value, string? Error) : Kept;

/// <summary>Decoded on-disc text for one track. Serves DISC-001, NAME-011.</summary>
public sealed record DecodedCdTextTrack(int Number, string? Title, string? Artist) : Kept;

/// <summary>
/// Decoded on-disc album and track text; a field the disc does not carry is null.
/// Serves DISC-001, NAME-011, NAME-029, DIAG-021.
/// </summary>
public sealed record DecodedCdText(string? AlbumTitle, string? AlbumArtist, IReadOnlyList<DecodedCdTextTrack> Tracks) : Kept;

/// <summary>
/// On-disc text: the raw CD-Text packs and their decoded form. Decoding is done once, by Disc
/// handlers, treating text in character sets other than ASCII and ISO 8859-1 as absent; Naming
/// uses <see cref="Decoded"/> and does not decode packs itself.
/// Serves DISC-001, DISC-016, NAME-010, DIAG-021.
/// </summary>
public sealed record OnDiscText(byte[] RawPacks, DecodedCdText Decoded) : Kept;

/// <summary>
/// One entry of the file listing. <see cref="RelativePath"/> is written with backslashes, as
/// Windows gives it. <see cref="IsStub"/> marks a <c>.cda</c> stub.
/// Serves DISC-003, DISC-005, DISC-017, DISC-027, DISC-041.
/// </summary>
public sealed record FileListingEntry(string RelativePath, long SizeBytes, string Extension, bool IsFolder, bool IsStub) : Kept;

/// <summary>
/// The file listing in sorted relative-path order, capped at 5,000 entries, with the number of
/// entries left out. Serves DISC-003, DISC-004, DISC-012, DISC-014, SES-083.
/// </summary>
public sealed record FileListing(IReadOnlyList<FileListingEntry> Entries, int OmittedCount) : Kept;

/// <summary>
/// Disc description: everything readable about a disc without interpreting it. Built once per
/// insert, stored in the disc record, written into problem reports, and the only thing a
/// handler's inspection sees. Serves DISC-001, DISC-002, DISC-007, DISC-008, DISC-022,
/// REC-010, DIAG-021, DIAG-026.
/// </summary>
public sealed record DiscDescription(
    DescriptionPart<DriveDetails> Drive,
    DescriptionPart<VolumeInfo> Volume,
    DescriptionPart<TableOfContents> TableOfContents,
    DescriptionPart<OnDiscText> OnDiscText,
    DescriptionPart<FileListing> FileListing) : Kept;

/// <summary>
/// Text form of a disc description that loads back to an identical description; tests construct
/// discs this way. Serves DISC-007.
/// </summary>
public interface IDiscDescriptionSerializer
{
    string Serialize(DiscDescription description);
    DiscDescription Deserialize(string text);
}
