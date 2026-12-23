using System.Windows.Media;
using CdUtil.App.Views;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Tests.Views;

public class UnsettledColourTests
{
    // @spec UI-277
    [Fact]
    public void Audio_not_agreed_yet_has_a_colour_of_its_own()
    {
        static Color Of(DiscMapStatus status) => ((SolidColorBrush)DiscMapElement.BrushFor(status)).Color;

        var others = Enum.GetValues<DiscMapStatus>().Where(s => s != DiscMapStatus.Unsettled).Select(Of);

        Assert.DoesNotContain(Of(DiscMapStatus.Unsettled), others);
    }
}
