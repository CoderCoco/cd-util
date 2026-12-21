namespace CdUtil.Tests.DriveAccess.Fakes;

/// <summary>
/// Builds a full table of contents response as a drive returns it (READ TOC format 2):
/// a 4-byte header, then 11-byte descriptors with addresses in minute:second:frame.
/// </summary>
public sealed class FullTocBuilder
{
    private const byte AudioControl = 0x00;
    private const byte DataControl = 0x04;

    private readonly List<byte[]> _descriptors = new();
    private int _firstSession = int.MaxValue;
    private int _lastSession;

    public FullTocBuilder Session(int number, int firstTrack, int lastTrack, int leadOutSector, bool data = false)
    {
        var control = data ? DataControl : AudioControl;
        Add(number, 1, control, 0xA0, (byte)firstTrack, 0, 0);
        Add(number, 1, control, 0xA1, (byte)lastTrack, 0, 0);
        var (m, s, f) = ToMsf(leadOutSector);
        Add(number, 1, control, 0xA2, m, s, f);
        return this;
    }

    public FullTocBuilder Track(int session, int number, int startSector, bool data = false)
    {
        var (m, s, f) = ToMsf(startSector);
        Add(session, 1, data ? DataControl : AudioControl, (byte)number, m, s, f);
        return this;
    }

    /// <summary>A multi-session pointer entry (ADR 5, point B0), which describes no track.</summary>
    public FullTocBuilder NextSessionPointer(int session, int nextProgramAreaSector)
    {
        var (m, s, f) = ToMsf(nextProgramAreaSector);
        var descriptor = new byte[11];
        descriptor[0] = (byte)session;
        descriptor[1] = (5 << 4) | AudioControl;
        descriptor[3] = 0xB0;
        descriptor[4] = m;
        descriptor[5] = s;
        descriptor[6] = f;
        descriptor[8] = 79;
        descriptor[9] = 59;
        descriptor[10] = 74;
        Track(session);
        _descriptors.Add(descriptor);
        return this;
    }

    public byte[] Build()
    {
        var length = 2 + (11 * _descriptors.Count);
        var bytes = new List<byte>
        {
            (byte)(length >> 8),
            (byte)(length & 0xFF),
            (byte)_firstSession,
            (byte)_lastSession,
        };
        foreach (var descriptor in _descriptors)
        {
            bytes.AddRange(descriptor);
        }

        return bytes.ToArray();
    }

    /// <summary>One session, two audio tracks: 0..14999 and 15000..29999.</summary>
    public static byte[] SimpleAudioDisc() => new FullTocBuilder()
        .Session(1, 1, 2, 30000)
        .Track(1, 1, 0)
        .Track(1, 2, 15000)
        .Build();

    private void Add(int session, int adr, byte control, byte point, byte m, byte s, byte f)
    {
        var descriptor = new byte[11];
        descriptor[0] = (byte)session;
        descriptor[1] = (byte)((adr << 4) | control);
        descriptor[3] = point;
        descriptor[8] = m;
        descriptor[9] = s;
        descriptor[10] = f;
        Track(session);
        _descriptors.Add(descriptor);
    }

    private void Track(int session)
    {
        _firstSession = Math.Min(_firstSession, session);
        _lastSession = Math.Max(_lastSession, session);
    }

    private static (byte M, byte S, byte F) ToMsf(int sector)
    {
        var frames = sector + 150;
        return ((byte)(frames / 4500), (byte)(frames / 75 % 60), (byte)(frames % 75));
    }
}
