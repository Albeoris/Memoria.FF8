using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace Memoria.FF8.Assets.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class CombatFormulaResourceTests
{
    private static byte[] Kernel()
    {
        const int start = 4 + 56 * 4;
        byte[] kernel = new byte[start + 3 * 24];
        BinaryPrimitives.WriteInt32LittleEndian(kernel, 56);
        for (int section = 0; section < 56; section++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(kernel.AsSpan(4 + 4 * section), section <= 7 ? start : kernel.Length);
        }
        kernel[start + 24 + 6] = 37;
        kernel[start + 48 + 6] = 37;
        kernel[start + 48 + 7] = 2;
        return kernel;
    }

    private static byte[] Contribution(byte[] kernel, string id, int item, string expression)
    {
        string digest = Convert.ToHexString(SHA256.HashData(kernel.AsSpan(228 + 24 * item, 24)));
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            extensions = new[] { new { id, kind = "Physical", expression } },
            bindings = new[] { new { family = "item", id = item, recordSha256 = digest, extension = id } }
        });
    }

    [Fact]
    public void SeparateAuthorsCanReuseTheSameRawAttackType()
    {
        byte[] kernel = Kernel();
        byte[] first = Contribution(kernel, "one.grenade", 1, "actor.str * power");
        byte[] second = Contribution(kernel, "two.grenade", 2, "target.maxHp / 4");
        byte[] result = CombatFormulaResources.Compose([first, second], kernel);
        using JsonDocument document = JsonDocument.Parse(result);
        var linked = document.RootElement.GetProperty("bindings").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetInt32(), row => row.GetProperty("extension").GetString());
        Assert.Equal("one.grenade", linked[1]);
        Assert.Equal("two.grenade", linked[2]);
        Assert.Throws<InvalidDataException>(() => CombatFormulaResources.Compose([first, Contribution(kernel, "two.grenade", 1, "1")], kernel));
        Assert.Throws<InvalidDataException>(() => CombatFormulaResources.Compose([first, Contribution(kernel, "one.grenade", 2, "1")], kernel));
        kernel[^17]++;
        Assert.Throws<InvalidDataException>(() => CombatFormulaResources.Compose([second], kernel));
        kernel[^18] = 1;
        Assert.Throws<InvalidDataException>(() => CombatFormulaResources.Compose([Contribution(kernel, "two.grenade", 2, "1")], kernel));
    }

    [Fact]
    public void RulesCombineByPurposeAndRejectDuplicateOwners()
    {
        byte[] healing = """{"schemaVersion":1,"rules":{"missingHpHealing":"actor.maxHp - actor.hp"}}"""u8.ToArray();
        byte[] cover = """{"schemaVersion":1,"rules":{"cover":{"chancePercent":"actor.vit","damage":"amount / 2"}}}"""u8.ToArray();
        CombatFormulaResources.Validate(CombatFormulaResources.Compose([healing, cover], Kernel()));
        Assert.Throws<InvalidDataException>(() => CombatFormulaResources.Compose([healing, healing], Kernel()));
    }
}
