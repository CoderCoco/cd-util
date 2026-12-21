using System.Text.Json;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Text form of a disc description that loads back to an identical description.</summary>
// @spec DISC-007
public sealed class DiscDescriptionSerializer : IDiscDescriptionSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Serialize(DiscDescription description) => JsonSerializer.Serialize(description, Options);

    public DiscDescription Deserialize(string text)
        => JsonSerializer.Deserialize<DiscDescription>(text, Options)
           ?? throw new JsonException("The text holds no disc description.");
}
