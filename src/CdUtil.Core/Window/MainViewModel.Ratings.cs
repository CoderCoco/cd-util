namespace CdUtil.Core.Window;

public sealed partial class MainViewModel
{
    /// <summary>The help card beside the sections to rate.</summary>
    // @spec UI-317
    public RatingGuideViewModel RatingGuide { get; } = new();

    /// <summary>Whether the Problems list shows the help card: while there is something to rate.</summary>
    // @spec UI-469
    public bool ShowsRatingGuide => _damaged.Count > 0;
}
