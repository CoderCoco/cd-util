namespace CdUtil.Core.Window;

public sealed partial class MainViewModel
{
    /// <summary>The help card beside the sections to rate.</summary>
    // @spec UI-317
    public RatingGuideViewModel RatingGuide { get; } = new();
}
