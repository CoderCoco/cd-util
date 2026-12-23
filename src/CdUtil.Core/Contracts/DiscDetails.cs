namespace CdUtil.Core.Contracts;

/// <summary>
/// The answer to one question about a code on a disc. <see cref="Answered"/> false means the drive
/// refused or did not answer; answered with a null value means the disc carries none. Serves DRIVE-070.
/// </summary>
public sealed record DiscCode(bool Answered, string? Value) : Kept;

/// <summary>The disc's barcode, and the ISRC of the track numbered <see cref="IsrcTrack"/>. Serves DRIVE-070, REC-071.</summary>
public sealed record DiscCodes(DiscCode Barcode, DiscCode Isrc, int IsrcTrack) : Kept;

/// <summary>
/// What a disc-ID lookup answered: how it matched, how many albums it offered, and how many of
/// them fit every track length. Serves REC-070, NAME-150.
/// </summary>
public sealed record DiscIdAnswer(MbDiscMatch Match, int Albums, int FitByLength) : Kept;
