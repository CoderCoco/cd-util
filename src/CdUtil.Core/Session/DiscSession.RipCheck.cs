using CdUtil.Core.Contracts;

namespace CdUtil.Core.Session;

public sealed partial class DiscSession
{
    // @spec SES-193
    public async Task SetCompareWithOtherRipsAsync(bool compare, CancellationToken cancellationToken)
    {
        _settings = _settings with { CompareWithOtherRips = compare };
        await _settingsStore.SaveAsync(_settings, cancellationToken);
        Changed();
    }

    // @spec SES-194
    public void RipCheckChanged(DiscIdentity disc) => Run(Changed);
}
