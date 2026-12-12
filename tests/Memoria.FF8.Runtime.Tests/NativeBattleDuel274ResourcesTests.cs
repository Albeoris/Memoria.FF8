using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleDuel274ResourcesTests
{
    [Fact]
    public void BoundedResourceReadCopiesItsImmutableResultOnlyOnce()
    {
        byte[] bytes = new byte[NativeBattleDuel274Resources.EndAddress - NativeBattleDuel274Resources.Address];
        bytes[123] = 0xA5;
        NativeBattleDuel274Resources resources = new(bytes.ToImmutableArray(), []);
        _ = resources.Read(NativeBattleDuel274Resources.Address, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        ImmutableArray<byte> result = resources.Read(NativeBattleDuel274Resources.Address + 100, 65536);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0xA5, result[23]);
        Assert.True(allocated < 70000, $"A resource slice allocated {allocated} bytes.");
        Assert.Throws<NotSupportedException>(() => resources.Read(NativeBattleDuel274Resources.Address - 1, 1));
        Assert.Throws<NotSupportedException>(() => resources.Read(NativeBattleDuel274Resources.EndAddress, 1));
        Assert.Throws<NotSupportedException>(() => resources.Read(NativeBattleDuel274Resources.Address, -1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetainedResourceValidationDoesNotCopyItsImage(bool restored)
    {
        NativeBattleDuel274Resources resources = Resources();
        if (restored)
        {
            resources = JsonSerializer.Deserialize<NativeBattleDuel274Resources>(JsonSerializer.Serialize(resources))!;
        }
        byte[]? image = ImmutableCollectionsMarshal.AsArray(resources.StaticData);
        resources.Validate();
        long before = GC.GetAllocatedBytesForCurrentThread();
        resources.Validate();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 4096, $"Bounds validation allocated {allocated} bytes for a retained resource image.");
        Assert.Same(image, ImmutableCollectionsMarshal.AsArray(resources.StaticData));
        Assert.Equal(0xA5, resources.Read(NativeBattleDuel274Resources.Address + 123, 1)[0]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void RetainedResourceValidationRejectsInvalidImageLength(int difference)
    {
        NativeBattleDuel274Resources resources = Resources();
        ImmutableArray<byte> image = difference == 0 ? default : new byte[resources.StaticData.Length + difference].ToImmutableArray();
        Assert.Throws<NotSupportedException>(() => (resources with { StaticData = image }).Validate());
    }

    [Fact]
    public void RetainedResourceValidationPreservesRequiredOwners()
    {
        NativeBattleDuel274Resources resources = Resources();
        Assert.Throws<InvalidDataException>(() => (resources with { Sprites = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Sprites = resources.Sprites.SetItem(5, resources.Sprites[0]) }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Meshes = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Files = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (resources with { Files = resources.Files.SetItem(0, resources.Files[1]) }).Validate());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EffectMemoryValidationRetainsResourceRangeChecks(bool restored)
    {
        NativeBattleEffectMemory memory = new(null, 0, 0, ImmutableArray.CreateRange(new NativeBattleEffectHeapAllocation?[256]), 0, 0, 0, 0)
        {
            Duel274 = new(false) { Resources = Resources() }
        };
        if (restored)
        {
            memory = JsonSerializer.Deserialize<NativeBattleEffectMemory>(JsonSerializer.Serialize(memory))!;
        }
        memory.Validate();
        NativeBattleDuel274Resources resources = memory.Duel274!.Resources!;
        NativeBattleEffectMemory invalid = memory with { Duel274 = memory.Duel274 with { Resources = resources with { StaticData = [] } } };
        Assert.Throws<NotSupportedException>(() => invalid.Validate());
        Assert.Same(resources, memory.Duel274.Resources);
    }

    private static NativeBattleDuel274Resources Resources()
    {
        byte[] image = new byte[NativeBattleDuel274Resources.EndAddress - NativeBattleDuel274Resources.Address];
        image[123] = 0xA5;
        return new(image.ToImmutableArray(), Enumerable.Range(0, 6).Select(index => new NativeBattleSearchSpriteResource((uint)index, [])).ToImmutableArray())
        {
            Meshes = Enumerable.Range(0, 3).Select(index => new NativeBattleStaticMeshResource((byte)index, (uint)index, [])).ToImmutableArray(),
            Files = [new(715, "first", []), new(716, "second", [])]
        };
    }
}
