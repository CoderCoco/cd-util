using CdUtil.Core.DataVersions;

namespace CdUtil.Tests.Session.Fakes;

internal sealed class FakeDataUpgrade : IDataUpgrade
{
    public UpgradeResult Result { get; set; } = UpgradeResult.Nothing;

    public Task<UpgradeResult> RunAsync(CancellationToken cancellationToken) => Task.FromResult(Result);
}
