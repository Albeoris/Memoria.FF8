using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class NativeFieldResourceLayoutTests
{
    [Theory]
    [InlineData(95, 23_140)]
    [InlineData(104, 103_308)]
    [InlineData(263, 72_128)]
    [InlineData(264, 186_560)]
    [InlineData(265, 54_600)]
    public void OriginalFieldFilesRetainTheirNativePreModelAllocationCursor(int fieldId, int expectedCursor)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        MethodInfo method = typeof(GameAssets).GetMethod("ReadNativePreModelCursor", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingMethodException(typeof(GameAssets).FullName, "ReadNativePreModelCursor");
        int cursor = Assert.IsType<int>(method.Invoke(assets, [fieldId]));
        Assert.Equal(expectedCursor, cursor);
    }

    [Fact]
    public void OriginalCurrentLoadSlabProvidesBothEmptyInstanceTerminalWords()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        int[] bindings = [0, 1, 2, -1, -1];
        IReadOnlyList<ushort?> terminals = assets.ReadNativeEmptyAnimationTerminals(264, bindings);
        using IDisposable lease = assets.PinField(264, out FieldAssets field);
        Assert.Equal(terminals, assets.ReadNativeEmptyAnimationTerminals(field, bindings));
        Assert.Throws<InvalidDataException>(() => assets.ReadNativeEmptyAnimationTerminals(field, [int.MaxValue, -1]));
        Assert.Equal(5, terminals.Count);
        Assert.Null(terminals[0]);
        Assert.Null(terminals[1]);
        Assert.Null(terminals[2]);
        Assert.Equal((ushort?)257, terminals[3]);
        Assert.Equal((ushort?)57121, terminals[4]);
    }

    [Fact]
    public void TerminalLayoutUsesTheSelectedFieldGenerationWithoutChangingTheBorrowedField()
    {
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        ResourceService resources = new(source);
        using GameAssets original = new(TestResources.GameDirectory, resources: resources);
        using IDisposable originalLease = original.PinField(264, out FieldAssets first);
        int[] bindings = [0, 1, 2, -1, -1];
        IReadOnlyList<ushort?> before = original.ReadNativeEmptyAnimationTerminals(first, bindings);
        ResourceKey presentation = new($"field/{first.Name}/{first.Name}.pmd");
        byte[] selected = resources.Read(presentation).Length == 4 ? new byte[8] : new byte[4];
        EncodedResource replacementMember = new(presentation, "pmd", 1, "test", selected);
        Assert.Throws<ResourceReloadRequiredException>(() => resources.Prepare(null, encodedResources: [replacementMember]));
        ResourceService replacementResources = new(source);
        replacementResources.Prepare(null, encodedResources: [replacementMember]).Commit();
        using GameAssets replacement = new(TestResources.GameDirectory, resources: replacementResources);
        using IDisposable replacementLease = replacement.PinField(264, out FieldAssets second);
        Assert.Equal(24_356, Math.Abs(second.NativeRegistration!.Loader!.AllocationPrefixBytes - first.NativeRegistration!.Loader!.AllocationPrefixBytes));
        Assert.Equal(replacement.ReadNativeEmptyAnimationTerminals(264, bindings), replacement.ReadNativeEmptyAnimationTerminals(second, bindings));
        Assert.Equal(before, original.ReadNativeEmptyAnimationTerminals(first, bindings));
    }

}
