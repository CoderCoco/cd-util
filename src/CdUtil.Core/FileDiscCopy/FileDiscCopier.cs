using System.Security.Cryptography;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.FileDiscCopy;

/// <summary>
/// File-disc copy: copies the audio files of an audio-file disc byte-for-byte to working files
/// on local disk, proves each copy by hash, and has the library place them.
/// </summary>
public sealed partial class FileDiscCopier : IFileDiscCopy
{
    private const string Component = "FileDiscCopy";
    private const int RequestBytes = 256 * 1024;
    private const int UnreadableRetries = 8;
    private const int DropLimit = 3;
    private const int MismatchLimit = 3;

    // Short of the 5 s limit, so that the read in hand cannot carry a checkpoint past it.
    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan DiskFullRetry = TimeSpan.FromSeconds(5);

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "flac", "wav", "m4a", "aac", "ogg", "opus", "wma", "aiff", "aif", "ape", "wv",
    };

    private readonly IWorkingFiles _workingFiles;
    private readonly ITagReader _tagReader;
    private readonly INaming _naming;
    private readonly IFileSystem _files;
    private readonly IClock _clock;
    private readonly IPipelineEvents _events;
    private readonly IDiagnostics _diagnostics;
    private readonly IDiscRecordStore _record;
    private readonly ILibrary _library;

    /// <summary>
    /// <paramref name="discRecord"/> and <paramref name="library"/> are the same disc record and
    /// library a handler context gives; they are taken here as well because
    /// <see cref="QueueUnplacedAsync"/> and <see cref="TryFailedAgainAsync"/> run without a context.
    /// </summary>
    public FileDiscCopier(
        IWorkingFiles workingFiles,
        ITagReader tagReader,
        INaming naming,
        IFileSystem fileSystem,
        IClock clock,
        IPipelineEvents events,
        IDiagnostics diagnostics,
        IDiscRecordStore discRecord,
        ILibrary library)
    {
        _workingFiles = workingFiles;
        _tagReader = tagReader;
        _naming = naming;
        _files = fileSystem;
        _clock = clock;
        _events = events;
        _diagnostics = diagnostics;
        _record = discRecord;
        _library = library;
        _library.SaveFolderReachable += (_, folder) => RetryHeld(folder);
        _library.FreeSpaceIncreased += (_, folder) => RetryHeld(folder);
    }

    // @spec COPY-070
    // @spec COPY-001, COPY-010, COPY-021, COPY-023, COPY-050, COPY-054, COPY-055, COPY-056, COPY-059
    public async Task<PartReadResult> ReadPartAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
    {
        var disc = context.DiscIdentity;
        // One audio track is being read again: the disc's files are not part of that.
        // @spec RIP-174
        if (context.Mode == ReadMode.TrackAgain)
        {
            return new PartReadResult(PartReadEnd.PartRead, null);
        }

        var reading = new Reading(context, cancellationToken);
        DiscRun run;
        lock (_gate)
        {
            run = RunOf(disc);
            run.Context = context;
            run.Reading = true;
            run.Reported = false;
        }

        if (context.Mode == ReadMode.RipAgain)
        {
            DiscardCandidates(disc);
        }
        else if (context.Mode == ReadMode.StartOver)
        {
            await DiscardAsync(disc);
        }

        context.PresenceGuard.Dropped += reading.OnDropped;
        var end = PartReadEnd.PartRead;
        string? error = null;
        try
        {
            foreach (var file in AudioFilesOf(context.Description))
            {
                await CopyOneAsync(reading, file);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await FinishPartAsync(disc, context.Mode);
        }
        catch (ReadStopped stopped)
        {
            end = stopped.End;
        }
        catch (OperationCanceledException)
        {
            end = PartReadEnd.Cancelled;
        }
        catch (IOException failure)
        {
            end = PartReadEnd.StoppedByError;
            error = failure.ToString();
            _diagnostics.Log(LogLevel.Error, Component, disc, $"Reading stopped: {error}");
        }
        finally
        {
            context.PresenceGuard.Dropped -= reading.OnDropped;
            lock (_gate)
            {
                run.Reading = false;
            }
        }

        if (end == PartReadEnd.PartRead)
        {
            CheckComplete(disc);
        }
        else if (context.Mode == ReadMode.RipAgain)
        {
            DiscardCandidates(disc);
        }

        return new PartReadResult(end, error);
    }

    private static IEnumerable<FileListingEntry> AudioFilesOf(DiscDescription description)
        => (description.FileListing.Value?.Entries ?? Array.Empty<FileListingEntry>())
            .Where(e => !e.IsFolder && !e.IsStub && AudioExtensions.Contains(e.Extension.TrimStart('.')))
            .OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase);

    // @spec COPY-017, COPY-023, COPY-041, COPY-054, COPY-055, COPY-059, COPY-065
    private async Task CopyOneAsync(Reading reading, FileListingEntry file)
    {
        var disc = reading.Disc;
        var path = file.RelativePath;
        var item = ItemOf(disc, path) ?? await AddItemAsync(disc, path);
        var mode = reading.Context.Mode;

        var again = mode == ReadMode.RipAgain && item.State is not (ItemState.Pending or ItemState.Reading);
        var retry = mode == ReadMode.TryThoseAgain && item.State == ItemState.Unreadable;
        if (!again && !retry && item.State is not (ItemState.Pending or ItemState.Reading))
        {
            return;
        }

        var folder = _workingFiles.GetDiscFolder(disc);
        var target = again ? CopyTarget.Candidate(folder, path) : CopyTarget.Working(folder, path);
        if (again || retry)
        {
            target.Delete(_files);
        }

        if (!again)
        {
            await SetStateAsync(disc, path, ItemState.Reading);
        }

        var outcome = await CopyAsync(reading, file, target);
        if (outcome != CopyOutcome.Copied)
        {
            if (!again)
            {
                await SetStateAsync(disc, path, ItemState.Unreadable);
            }
            else
            {
                _diagnostics.Log(LogLevel.Warning, Component, disc, $"Could not copy {path} again; what was there stands");
            }

            target.Delete(_files);
            if (outcome == CopyOutcome.DroppedOut)
            {
                // The disc is still away: nothing more is read until it is back.
                await WaitOnGuardAsync(reading, ReasonOf(reading.LastDrop));
            }

            return;
        }

        var info = await _tagReader.ReadAsync(target.Data, reading.Token);
        var names = NamesOf(info.Fields);
        // Noted now: Naming may later fill the working copy's tags in.
        await UpdateItemAsync(disc, path, i => i with { LackedNames = names == null });

        if (again && item.LibraryFiles.Count > 0)
        {
            _files.DeleteFile(target.State);
            QueueCandidate(disc, path, info);
            return;
        }

        if (again)
        {
            // Nothing in the library to replace: the candidate becomes the working file.
            var working = CopyTarget.Working(folder, path);
            _files.CreateFolder(CopyTarget.ParentOf(working.Data));
            _files.MoveFile(target.Data, working.Data, replace: true);
        }

        await SetStateAsync(disc, path, ItemState.Read);
        target.Delete(_files, keepData: true);
        QueuePlacement(disc, path, info);
    }

    // @spec COPY-002, COPY-011, COPY-012, COPY-013, COPY-014, COPY-015, COPY-016, COPY-018, COPY-019, COPY-020, COPY-058
    private async Task<CopyOutcome> CopyAsync(Reading reading, FileListingEntry file, CopyTarget target)
    {
        var checkpoint = target.Load(_files);
        while (true)
        {
            if (checkpoint.Drops >= DropLimit || checkpoint.Mismatches >= MismatchLimit)
            {
                return CopyOutcome.Unreadable;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var position = await ResumePositionAsync(target, checkpoint, hash, reading.Token);
            if (position < 0)
            {
                checkpoint = await CountMismatchAsync(reading.Disc, file.RelativePath, target, checkpoint);
                continue;
            }

            _files.CreateFolder(CopyTarget.ParentOf(target.Data));
            using (var output = _files.OpenWrite(target.Data, WriteMode.OpenOrCreate))
            {
                output.SetLength(position);
                output.Position = position;
                var saved = _clock.Now;
                var retries = 0;

                async Task SaveAsync()
                {
                    await _files.FlushToDeviceAsync(output, CancellationToken.None);
                    checkpoint = checkpoint with
                    {
                        Position = position,
                        PrefixHash = Convert.ToHexString(hash.GetCurrentHash()),
                    };
                    await target.SaveAsync(_files, checkpoint);
                    saved = _clock.Now;
                }

                try
                {
                    while (position < file.SizeBytes)
                    {
                        await MayReadAsync(reading);
                        var count = (int)Math.Min(RequestBytes, file.SizeBytes - position);
                        var result = await reading.Context.Drive.ReadFileAsync(file.RelativePath, position, count, reading.Token);
                        var kind = result.Failure?.Kind;
                        if (kind == null && result.Value is not { Length: > 0 })
                        {
                            kind = DriveFailureKind.Failed;
                        }

                        if (kind is DriveFailureKind.DriveGone or DriveFailureKind.MediaGone or DriveFailureKind.Unresponsive)
                        {
                            reading.LastDrop = kind.Value;
                            checkpoint = checkpoint with { Drops = checkpoint.Drops + 1 };
                            await SaveAsync();
                            _diagnostics.Log(LogLevel.Warning, Component, reading.Disc, $"Drop ({kind}) at byte {position} of {file.RelativePath}, drop {checkpoint.Drops} for this file");
                            if (checkpoint.Drops >= DropLimit)
                            {
                                return CopyOutcome.DroppedOut;
                            }

                            await WaitOnGuardAsync(reading, ReasonOf(kind.Value));
                            continue;
                        }

                        if (kind != null)
                        {
                            if (retries == UnreadableRetries)
                            {
                                return CopyOutcome.Unreadable;
                            }

                            retries++;
                            _diagnostics.Log(LogLevel.Warning, Component, reading.Disc, $"Read retry {retries} ({kind}) at byte {position} of {file.RelativePath}");
                            continue;
                        }

                        var bytes = result.Value!;
                        var length = Math.Min(bytes.Length, count);
                        try
                        {
                            await output.WriteAsync(bytes.AsMemory(0, length), CancellationToken.None);
                        }
                        catch (FileSystemException full) when (full.Kind == FileFailureKind.VolumeFull)
                        {
                            _diagnostics.Log(LogLevel.Warning, Component, reading.Disc, "Reading paused: the computer's disk is full");
                            output.SetLength(position);
                            output.Position = position;
                            await _clock.DelayAsync(DiskFullRetry, reading.Token);
                            continue;
                        }

                        hash.AppendData(bytes, 0, length);
                        position += length;
                        retries = 0;
                        _events.ItemProgress(RefOf(reading.Disc, file.RelativePath), ReadPass.First, 100.0 * position / file.SizeBytes);
                        if (_clock.Now - saved >= CheckpointInterval)
                        {
                            await SaveAsync();
                        }
                    }

                    reading.Token.ThrowIfCancellationRequested();
                    await _files.FlushToDeviceAsync(output, CancellationToken.None);
                }
                catch (Exception stop) when (stop is ReadStopped or OperationCanceledException)
                {
                    await SaveAsync();
                    throw;
                }
            }

            var expected = Convert.ToHexString(hash.GetHashAndReset());
            if (await HashOfAsync(target.Data, reading.Token) == expected)
            {
                return CopyOutcome.Copied;
            }

            checkpoint = await CountMismatchAsync(reading.Disc, file.RelativePath, target, checkpoint);
        }
    }

    /// <summary>
    /// Where to continue from, with <paramref name="hash"/> brought up to that position; -1 when
    /// the stored part no longer matches what was read from the disc.
    /// </summary>
    private async Task<long> ResumePositionAsync(CopyTarget target, CopyCheckpoint checkpoint, IncrementalHash hash, CancellationToken cancellationToken)
    {
        if (checkpoint.Position == 0
            || !_files.FileExists(target.Data)
            || _files.GetFileSize(target.Data) < checkpoint.Position)
        {
            return 0;
        }

        using var stored = _files.OpenRead(target.Data);
        var buffer = new byte[RequestBytes];
        var remaining = checkpoint.Position;
        while (remaining > 0)
        {
            var read = await stored.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
            remaining -= read;
        }

        return remaining == 0 && Convert.ToHexString(hash.GetCurrentHash()) == checkpoint.PrefixHash
            ? checkpoint.Position
            : -1;
    }

    private async Task<string> HashOfAsync(string path, CancellationToken cancellationToken)
    {
        using var stream = _files.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    private async Task<CopyCheckpoint> CountMismatchAsync(DiscIdentity disc, string path, CopyTarget target, CopyCheckpoint checkpoint)
    {
        var next = checkpoint with { Position = 0, PrefixHash = null, Mismatches = checkpoint.Mismatches + 1 };
        await target.SaveAsync(_files, next);
        if (_files.FileExists(target.Data))
        {
            _files.DeleteFile(target.Data);
        }

        _diagnostics.Log(LogLevel.Warning, Component, disc, $"Read retry: working copy of {path} did not match the disc, mismatch {next.Mismatches}");
        return next;
    }

    /// <summary>Holds the next read request back while a limit applies or the disc is away.</summary>
    // @spec COPY-022, COPY-060
    private async Task MayReadAsync(Reading reading)
    {
        while (true)
        {
            reading.Token.ThrowIfCancellationRequested();
            if (reading.TakeDrop())
            {
                await WaitOnGuardAsync(reading, WaitingReason.WaitingForDisc);
                continue;
            }

            using var abandon = CancellationTokenSource.CreateLinkedTokenSource(reading.Token);
            var room = _workingFiles.WaitUntilReadingMayProceedAsync(reading.Disc, abandon.Token);
            if (room.IsCompleted)
            {
                await room;
                return;
            }

            _diagnostics.Log(LogLevel.Info, Component, reading.Disc, "Reading paused: working-files backlog or local disk space limit");
            await Task.WhenAny(room, reading.DropSignal);
            if (!room.IsCompleted)
            {
                abandon.Cancel();
                continue;
            }

            await room;
            _diagnostics.Log(LogLevel.Info, Component, reading.Disc, "Reading resumed: within the limits again");
            if (await reading.Context.PresenceGuard.ConfirmDiscAsync(reading.Token))
            {
                if (!reading.TakeDrop())
                {
                    return;
                }
            }

            await WaitOnGuardAsync(reading, WaitingReason.WaitingForDisc);
        }
    }

    // @spec COPY-018, COPY-021
    private async Task WaitOnGuardAsync(Reading reading, WaitingReason reason)
    {
        _events.ReadingPaused(reading.Disc, reason);
        _diagnostics.Log(LogLevel.Info, Component, reading.Disc, $"Reading paused: {reason}");
        var outcome = await reading.Context.PresenceGuard.WaitForReturnAsync(reading.Token);
        reading.TakeDrop();
        if (outcome != PresenceOutcome.Returned)
        {
            _diagnostics.Log(LogLevel.Info, Component, reading.Disc, $"Reading stopped: {outcome}");
            throw new ReadStopped(outcome switch
            {
                PresenceOutcome.Superseded => PartReadEnd.Superseded,
                PresenceOutcome.GaveUp => PartReadEnd.GaveUp,
                _ => PartReadEnd.Cancelled,
            });
        }

        _diagnostics.Log(LogLevel.Info, Component, reading.Disc, "Disc returned from the drop");
        _events.ReadingResumed(reading.Disc);
    }

    private static WaitingReason ReasonOf(DriveFailureKind drop) => drop switch
    {
        DriveFailureKind.DriveGone => WaitingReason.DriveDisconnected,
        DriveFailureKind.Unresponsive => WaitingReason.DriveNotResponding,
        _ => WaitingReason.DiscRemoved,
    };

    // @spec COPY-052, COPY-061
    private async Task FinishPartAsync(DiscIdentity disc, ReadMode mode)
    {
        var folder = _workingFiles.GetDiscFolder(disc);
        var copied = 0;
        var unnamed = 0;
        foreach (var item in ItemsOf(disc))
        {
            if (item.State is not (ItemState.Read or ItemState.Placed or ItemState.Failed))
            {
                continue;
            }

            copied++;
            if (item.LackedNames ?? await LacksNamesAsync(folder, item))
            {
                unnamed++;
            }
        }

        var status = unnamed * 2 > copied ? NamingStatus.NeedsName : NamingStatus.NotApplicable;
        var written = false;
        await _record.UpdateAsync(
            disc,
            entry => ChangePart(entry, part =>
            {
                // A name already applied to the part stands, as does an answer still waiting on a disc started over.
                if (part.Naming.Status is NamingStatus.Confident or NamingStatus.ByPerson
                    || (mode == ReadMode.StartOver && part.Naming.Status == NamingStatus.AwaitingAnswer))
                {
                    return part;
                }

                written = true;
                return part with { Naming = part.Naming with { Status = status } };
            }),
            CancellationToken.None);

        if (written && status == NamingStatus.NeedsName)
        {
            _events.FilesPartNeedsName(disc);
        }
    }

    /// <summary>For an item with no note of it: from its working file, or else from where it was placed.</summary>
    private async Task<bool> LacksNamesAsync(string discFolder, DiscItem item)
    {
        var working = CopyTarget.Working(discFolder, item.DiscPath!).Data;
        if (_files.FileExists(working))
        {
            try
            {
                return NamesOf((await _tagReader.ReadAsync(working, CancellationToken.None)).Fields) == null;
            }
            catch (IOException)
            {
                // Placed and deleted in the meantime.
            }
        }

        return item.LibraryFiles.Any(f => f.Tree == LibraryTree.Discs);
    }

    private enum CopyOutcome
    {
        Copied,
        Unreadable,

        /// <summary>Unreadable because of repeated drops; the disc is still away.</summary>
        DroppedOut,
    }

    private sealed class ReadStopped : Exception
    {
        public ReadStopped(PartReadEnd end) => End = end;

        public PartReadEnd End { get; }
    }

    /// <summary>One run of <see cref="ReadPartAsync"/>.</summary>
    private sealed class Reading
    {
        private TaskCompletionSource _dropped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Reading(IDiscHandlerContext context, CancellationToken token)
        {
            Context = context;
            Token = token;
        }

        public IDiscHandlerContext Context { get; }
        public CancellationToken Token { get; }
        public DiscIdentity Disc => Context.DiscIdentity;
        public DriveFailureKind LastDrop { get; set; }
        public Task DropSignal => _dropped.Task;

        public void OnDropped(object? sender, EventArgs e) => _dropped.TrySetResult();

        /// <summary>True, once, when the guard has raised Dropped since the last look.</summary>
        public bool TakeDrop()
        {
            if (!_dropped.Task.IsCompleted)
            {
                return false;
            }

            _dropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }
}
