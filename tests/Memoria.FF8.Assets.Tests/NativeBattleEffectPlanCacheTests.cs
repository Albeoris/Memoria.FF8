using System.Collections.Immutable;
using System.Diagnostics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffectPlanCacheTests
{
    [Fact]
    public void Reopened_plan_preserves_initializer_order_and_invalidates_changed_inputs()
    {
        string directory = TestResources.ArtifactFile(nameof(Reopened_plan_preserves_initializer_order_and_invalidates_changed_inputs));
        Guid version = Guid.NewGuid();
        ImmutableArray<NativeBattleEffectBinding> expected = SamplePlan();
        NativeBattleEffectPlanCache first = new(directory, version);
        Assert.Equal(expected, first.Read("image-a", () => expected));
        NativeBattleEffectPlanCache restarted = new(directory, version);
        AssertPlan(expected, restarted.Read("image-a", UnexpectedBuild));

        ImmutableArray<NativeBattleEffectBinding> replacement = expected.SetItem(0, expected[0] with { Entry = 100 });
        Assert.Equal(replacement, new NativeBattleEffectPlanCache(directory, version).Read("image-b", () => replacement));
        AssertPlan(replacement, new NativeBattleEffectPlanCache(directory, version).Read("image-b", UnexpectedBuild));
        Assert.Equal(expected, new NativeBattleEffectPlanCache(directory, Guid.NewGuid()).Read("image-b", () => expected));
    }

    [Fact]
    public void Broken_or_unwritable_cache_uses_the_original_plan()
    {
        string directory = TestResources.ArtifactFile(nameof(Broken_or_unwritable_cache_uses_the_original_plan));
        ImmutableArray<NativeBattleEffectBinding> expected = SamplePlan();
        _ = new NativeBattleEffectPlanCache(directory).Read("image", () => expected);
        string published = Assert.Single(Directory.GetFiles(directory));
        byte[] corrupt = File.ReadAllBytes(published);
        corrupt[^1] ^= 0x80;
        File.WriteAllBytes(published, corrupt);
        Assert.Equal(expected, new NativeBattleEffectPlanCache(directory).Read("image", () => expected));
        AssertPlan(expected, new NativeBattleEffectPlanCache(directory).Read("image", UnexpectedBuild));
        Assert.Single(Directory.GetFiles(directory));
        Assert.Equal(expected, new NativeBattleEffectPlanCache(published).Read("image", () => expected));
    }

    [Fact]
    public async Task Concurrent_instances_publish_one_complete_plan()
    {
        string directory = TestResources.ArtifactFile(nameof(Concurrent_instances_publish_one_complete_plan));
        ImmutableArray<NativeBattleEffectBinding> expected = SamplePlan();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => new NativeBattleEffectPlanCache(directory).Read("image", () => expected), TestContext.Current.CancellationToken)));
        AssertPlan(expected, new NativeBattleEffectPlanCache(directory).Read("image", UnexpectedBuild));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Installed_plan_reopens_without_native_reads()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        IGameNativeImageSource image = Assert.IsAssignableFrom<IGameNativeImageSource>(game.ReadNativeMemory());
        string directory = TestResources.ArtifactFile(nameof(Installed_plan_reopens_without_native_reads));
        ImmutableArray<NativeBattleEffectBinding> expected = NativeBattleEffectCatalogReader.Read(image);
        _ = new NativeBattleEffectPlanCache(directory).Read(image);
        AssertPlan(expected, new NativeBattleEffectPlanCache(directory).Read(image.SourceHash, UnexpectedBuild));

        const int count = 101;
        double[] decode = new double[count];
        double[] reopen = new double[count];
        long decodeAllocated = 0;
        long reopenAllocated = 0;
        for (int index = 0; index < count; index++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            _ = NativeBattleEffectCatalogReader.Read(image);
            decode[index] = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
            decodeAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;

            allocated = GC.GetAllocatedBytesForCurrentThread();
            started = Stopwatch.GetTimestamp();
            _ = new NativeBattleEffectPlanCache(directory).Read(image.SourceHash, UnexpectedBuild);
            reopen[index] = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
            reopenAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        Array.Sort(decode);
        Array.Sort(reopen);
        TestContext.Current.TestOutputHelper!.WriteLine($"Native effect catalog: median original decode {decode[count / 2]:F1} us, disk reopen {reopen[count / 2]:F1} us. Managed allocations per decode {decodeAllocated / count:N0} bytes, disk reopen {reopenAllocated / count:N0} bytes, cache size {new FileInfo(Assert.Single(Directory.GetFiles(directory))).Length:N0} bytes.");
    }

    [Theory]
    [InlineData((ushort)2)]
    [InlineData((ushort)50)]
    [InlineData((ushort)201)]
    public void Reopened_plan_materializes_selected_magic_item_and_guardian_effects(ushort effect)
    {
        string installation = TestResources.GameDirectory;
        string directory = TestResources.ArtifactFile($"{nameof(Reopened_plan_materializes_selected_magic_item_and_guardian_effects)}-{effect}");
        using (GameAssets initial = new(installation))
        {
            _ = initial.ReadNativeEffectCatalogForEffects([effect], new(directory));
        }

        const int count = 11;
        double[] decode = new double[count];
        double[] reopen = new double[count];
        for (int index = 0; index < count; index++)
        {
            var original = Measure(null);
            var cached = Measure(new(directory));
            decode[index] = original.ElapsedMs;
            reopen[index] = cached.ElapsedMs;
            Assert.Equal(effect, cached.Binding.Effect);
            Assert.Equal(original.Binding.Entry, cached.Binding.Entry);
            Assert.Equal(original.Binding.Initializer, cached.Binding.Initializer);
            var originalAssets = NativeBattleEffectInitializerPolicy.Assets(original.Binding);
            var cachedAssets = NativeBattleEffectInitializerPolicy.Assets(cached.Binding);
            Assert.Equal(originalAssets.Length, cachedAssets.Length);
            for (int asset = 0; asset < originalAssets.Length; asset++)
            {
                Assert.Equal(originalAssets[asset].Name, cachedAssets[asset].Name);
                Assert.Equal(originalAssets[asset].Data.AsEnumerable(), cachedAssets[asset].Data.AsEnumerable());
            }
        }
        Array.Sort(decode);
        Array.Sort(reopen);
        TestContext.Current.TestOutputHelper!.WriteLine($"Effect {effect}: median cold materialization {decode[count / 2]:F2} ms, with persisted plan {reopen[count / 2]:F2} ms.");

        (NativeBattleEffectBinding Binding, double ElapsedMs) Measure(NativeBattleEffectPlanCache? cache)
        {
            using GameAssets game = new(installation);
            _ = game.ReadNativeMemory().SourceHash;
            long start = Stopwatch.GetTimestamp();
            NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([effect], cache)[effect - 1];
            return (binding, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    private static ImmutableArray<NativeBattleEffectBinding> UnexpectedBuild() =>
        throw new InvalidOperationException("The saved native plan should be read without decoding the image.");

    private static ImmutableArray<NativeBattleEffectBinding> SamplePlan()
    {
        ImmutableArray<NativeBattleEffectBinding> empty = [.. Enumerable.Range(1, 400).Select(effect => new NativeBattleEffectBinding((ushort)effect, 0, 0))];
        return empty.SetItem(0, new(1, 10, 0)).SetItem(1, new(2, 20, 200) { InitializerIsRet = true })
            .SetItem(2, new(3, 30, 300) { InitializerIsRet = false, InitializerResource = new("single.tim", 100), CasterRelativeModels = [1, 2] })
            .SetItem(3, new(4, 40, 400) { InitializerIsRet = false, InitializerResources = [new("first.tim", 200), new("second.tim", 204)], AuthoredModelOperands = [2, 3] });
    }

    private static void AssertPlan(ImmutableArray<NativeBattleEffectBinding> expected, ImmutableArray<NativeBattleEffectBinding> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int index = 0; index < expected.Length; index++)
        {
            NativeBattleEffectBinding source = expected[index];
            NativeBattleEffectBinding reopened = actual[index];
            Assert.Equal(source.Effect, reopened.Effect);
            Assert.Equal(source.Entry, reopened.Entry);
            Assert.Equal(source.Initializer, reopened.Initializer);
            Assert.Equal(source.InitializerIsRet, reopened.InitializerIsRet);
            Assert.Equal(NativeBattleEffectInitializerPolicy.Resources(source).AsEnumerable(), NativeBattleEffectInitializerPolicy.Resources(reopened).AsEnumerable());
            Assert.Equal(source.CasterRelativeModels.AsEnumerable(), reopened.CasterRelativeModels.AsEnumerable());
            Assert.Equal(source.AuthoredModelOperands.AsEnumerable(), reopened.AuthoredModelOperands.AsEnumerable());
        }
    }
}
