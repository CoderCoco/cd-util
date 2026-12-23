using System.Text.Json;

namespace CdUtil.Core.DataVersions;

/// <summary>The version the app's saved files are written in, on one number line for all of them.</summary>
// @spec DATA-001, DATA-002
public static class DataVersion
{
    public const int Current = 2;

    /// <summary>Data older than this has no upgrade step left.</summary>
    public const int Oldest = 1;

    public const string PropertyName = "schemaVersion";
}
