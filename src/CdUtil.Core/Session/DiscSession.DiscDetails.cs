using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

// What the disc details of an unnamed disc need from Session.
public sealed partial class DiscSession
{
    // @spec SES-300
    public Task<DiscRecordEntry?> GetDiscRecordAsync(DiscIdentity disc, CancellationToken cancellationToken)
        => Task.FromResult(_records.Get(disc));

    // @spec SES-301
    public async Task LookAgainAsync(DiscIdentity disc, CancellationToken cancellationToken)
    {
        await _naming.LookAgainAsync(disc, cancellationToken);
        Changed();
    }

    /// <summary>The request for the codes that is outstanding, to be abandoned when the disc is wanted.</summary>
    private CancellationTokenSource? _codesRead;

    /// <summary>
    /// Reads the barcode and ISRC of an audio disc that has no name, when nothing else wants the
    /// drive. Nothing that goes wrong here changes how the disc is finished.
    /// False when a reading of the disc was asked for meanwhile, so that it has to stay in.
    /// </summary>
    // @spec SES-302, SES-303, SES-304, SES-326
    private async Task<bool> ReadDiscCodesAsync(DiscIdentity disc, InDrive held)
    {
        if (_records.Get(disc) is not { Codes: null or { Barcode.Answered: false } or { Isrc.Answered: false } } entry
            || !UnnamedParts(entry).Contains(PartKind.AudioTracks)
            || entry.Description.TableOfContents.Value?.Tracks.FirstOrDefault(t => t.Type == TrackType.Audio) is not { } first
            || !ReferenceEquals(_current, held) || !_mediaPresent || _settings.Drive is not { } key)
        {
            return true;
        }

        using var wanted = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _codesRead = wanted;
        try
        {
            var codes = await _opticalDrives.Open(key, _settings.DriveLetter).ReadDiscCodesAsync(first.Number, wanted.Token);
            // What answered may be another disc if this one has left meanwhile.
            if (ReferenceEquals(_current, held) && _mediaPresent)
            {
                await _records.UpdateAsync(disc, e => e with { Codes = codes }, _closing.Token);
                Changed();
            }
        }
        catch (OperationCanceledException) when (!_closing.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log(disc, "The disc's barcode and ISRC could not be read: " + error.Message);
        }
        finally
        {
            if (ReferenceEquals(_codesRead, wanted))
            {
                _codesRead = null;
            }
        }

        return !wanted.IsCancellationRequested;
    }

    /// <summary>Leaves the drive to a reading: the codes are extra information.</summary>
    private void AbandonDiscCodes() => _codesRead?.Cancel();
}
