using System.Text;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeGunbladeTriggerResourceTests
{
    [Fact]
    public void Trigger_table_requires_valid_model_and_inclusive_per_contact_spans()
    {
        const string table = """{"schemaVersion":1,"profile":{"modelId":2,"attack":{"start":16,"end":23},"barLead":6,"promptLead":2,"effects":[{"magicId":31,"windows":[{"start":7,"end":26}]}]}}""";
        Assert.Equal(NativeGunbladeTriggerResources.Key, NativeGunbladeTriggerResources.Validate(Encoding.UTF8.GetBytes(table)));
        foreach (string invalid in new[]
        {
            table.Replace("Version\":1", "Version\":2"),
            table.Replace("modelId\":2", "modelId\":16"),
            table.Replace("modelId\":2", "modelId\":2,\"attackPoseDivisor\":3"),
            table.Replace("start\":16", "start\":23"),
            table.Replace("end\":26", "end\":34"),
            table.Replace("promptLead\":2", "promptLead\":-1"),
            table.Replace("magicId\":31", "magicId\":0"),
            table.Replace("[{\"start\":7,\"end\":26}]", "[]"),
            table.Replace("effects\":[", "effects\":[{\"magicId\":31,\"windows\":[{\"start\":2,\"end\":3}]},")
        })
        {
            Assert.Throws<InvalidDataException>(() => NativeGunbladeTriggerResources.Validate(Encoding.UTF8.GetBytes(invalid)));
        }
    }
}
