using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CdUtil.Core.Contracts;
using CdUtil.Core.DiscRecord;
using CdUtil.Tests.DiscRecord;

namespace CdUtil.Tests.DataVersions;

public sealed class KeptDetailsTests
{
    // @spec DATA-003
    [Fact]
    public async Task A_change_to_a_record_keeps_details_this_build_does_not_know()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), CancellationToken.None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        root["entry"]!["onEntry"] = 1;
        root["entry"]!["parts"]![0]!["onPart"] = 2;
        root["entry"]!["parts"]![0]!["items"]![0]!["onItem"] = 3;
        root["entry"]!["description"]!["drive"]!["value"]!["onDrive"] = 4;
        world.Fs.WriteAllBytes(path, Encoding.UTF8.GetBytes(root.ToJsonString()));

        store = await world.StartAppAsync();
        await store.UpdateAsync(Sample.DiscA, e => e with { SetAside = true }, CancellationToken.None);

        var saved = JsonNode.Parse(world.Fs.ReadAllBytes(path))!["entry"]!;
        Assert.Equal(1, saved["onEntry"]!.GetValue<int>());
        Assert.Equal(2, saved["parts"]![0]!["onPart"]!.GetValue<int>());
        Assert.Equal(3, saved["parts"]![0]!["items"]![0]!["onItem"]!.GetValue<int>());
        Assert.Equal(4, saved["description"]!["drive"]!["value"]!["onDrive"]!.GetValue<int>());
    }

    // @spec DATA-003
    [Fact]
    public void Every_kind_of_object_in_a_record_keeps_unknown_details()
    {
        var seen = new HashSet<Type>();
        var missing = new List<string>();

        void Visit(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray) { Visit(type.GetElementType()!); return; }
            if (type.IsGenericType) { foreach (var argument in type.GetGenericArguments()) Visit(argument); }
            if (type.Namespace?.StartsWith("CdUtil", StringComparison.Ordinal) != true || type.IsEnum || !seen.Add(type)) return;

            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            // A value type here holds one value by design.
            if (type.IsClass && !type.IsAbstract && !properties.Any(p => p.IsDefined(typeof(JsonExtensionDataAttribute))))
            {
                missing.Add(type.Name);
            }

            foreach (var property in properties) Visit(property.PropertyType);
        }

        Visit(typeof(DiscRecordEntry));
        Visit(typeof(ProblemEntry));

        Assert.True(missing.Count == 0, "No place for unknown details: " + string.Join(" ", missing));
    }
}
