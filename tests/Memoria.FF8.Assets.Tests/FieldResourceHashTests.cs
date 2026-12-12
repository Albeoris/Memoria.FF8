using System.Security.Cryptography;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Resources;
using Memoria.FF8.Assets.Remastered;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldResourceHashTests
{
    [Fact]
    public void DiscardingAnUnsealedRemasteredMountChangesTheEncodedVersionAndRejectsItsOldReader()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData([]);
        using GameAssets assets = new(directory, resources: new ResourceService(source));
        string name = assets.ReadFieldCatalog().Single(field => field.Id == 139).Name;
        ResourceKey key = new($"field/{name}/{name}.jsm");
        ResourceContent before = source.Find(key)!;
        string digest = assets.ReadFieldProgramHash(139);

        source.DiscardPreparedLooseData();

        ResourceContent after = source.Find(key)!;
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.Throws<IOException>(() => before.OpenRead());
        Assert.Equal(digest, assets.ReadFieldProgramHash(139));
    }

    [Fact]
    public void InstalledProgramAndWalkmeshHashesReadOnlyTheirEncodedLeavesAndReuseTheHashCache()
    {
        string directory = TestResources.GameDirectory;
        FieldAssets original;
        string name;
        using (GameAssets direct = new(directory))
        {
            original = direct.LoadField(139);
            name = direct.ReadFieldCatalog().Single(field => field.Id == original.Id).Name;
        }
        using CountingSource source = new(directory);
        ResourceService resources = new(source);
        using GameAssets assets = new(directory, resources: resources);
        source.OpenedKeys.Clear();

        string program = assets.ReadFieldProgramHash(original.Id);
        string walkmesh = assets.ReadFieldWalkmeshHash(original.Id);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(original.Jsm)), program);
        Assert.Equal(original.WalkmeshHash, walkmesh);
        string programKey = $"field/{name}/{name}.jsm";
        string walkmeshKey = $"field/{name}/{name}.id";
        Assert.Equal(new[] { programKey, walkmeshKey }, source.OpenedKeys);
        Assert.DoesNotContain(source.OpenedKeys, key => key == $"field/{name}.fl" || key == $"field/{name}.fi" || key == $"field/{name}.fs");

        Assert.Equal(program, assets.ReadFieldProgramHash(original.Id));
        Assert.Equal(walkmesh, assets.ReadFieldWalkmeshHash(original.Id));
        Assert.Equal(new[] { programKey, walkmeshKey }, source.OpenedKeys);
    }

    [Fact]
    public void AnInstalledProgramOverrideKeepsItsOriginalArchivePathAndNeverUsesTheOriginalHashCache()
    {
        string directory = TestResources.GameDirectory;
        FieldAssets original;
        string name;
        using (GameAssets direct = new(directory))
        {
            original = direct.LoadField(139);
            name = direct.ReadFieldCatalog().Single(field => field.Id == original.Id).Name;
        }
        using CountingSource source = new(directory);
        string selectedPath = source.FindMemberPath($"field/{name}", name + ".jsm")!.Replace('\\', '/').TrimStart('/');
        ProgramOverride replacement = new(selectedPath.Split('/')[^1], [1, 2, 3]);
        using GameAssets assets = new(directory, replacement, new ResourceService(source));
        source.OpenedKeys.Clear();

        string first = assets.ReadFieldProgramHash(original.Id);
        replacement.Bytes = [4, 5, 6, 7];
        string second = assets.ReadFieldProgramHash(original.Id);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(new byte[] { 1, 2, 3 })), first);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(replacement.Bytes)), second);
        Assert.NotEqual(first, second);
        Assert.Equal(2, replacement.AppliedPaths.Count);
        Assert.All(replacement.AppliedPaths, path => Assert.Equal(selectedPath, path));
        Assert.DoesNotContain($"field/{name}/{name}.jsm", source.OpenedKeys);
        Assert.DoesNotContain($"field/{name}.fs", source.OpenedKeys);
    }

    private sealed class CountingSource(string directory) : IResourceSource, IGameArchiveSource, IGameArchiveMetadata
    {
        private readonly IResourceSource original = GameDataSourceFactory.Open(directory);

        public ResourceSourceDescriptor Descriptor => original.Descriptor;
        public List<string> OpenedKeys { get; } = [];

        public ResourceContent? Find(ResourceKey key)
        {
            ResourceContent? content = original.Find(key);
            if (content is null)
            {
                return null;
            }
            return content with
            {
                OpenRead = () =>
                {
                    OpenedKeys.Add(key.Path);
                    return content.OpenRead();
                }
            };
        }

        public string? FindMemberPath(string archivePath, string basename)
        {
            return ((IGameArchiveMetadata)original).FindMemberPath(archivePath, basename);
        }

        public IReadOnlyList<string> ListMemberPaths(string archivePath)
        {
            return ((IGameArchiveMetadata)original).ListMemberPaths(archivePath);
        }

        public IFlArchive OpenArchive(string family)
        {
            return ((IGameArchiveSource)original).OpenArchive(family);
        }

        public void Dispose()
        {
            original.Dispose();
        }
    }

    private sealed class ProgramOverride(string basename, byte[] bytes) : IAssetOverrideSource
    {
        public byte[] Bytes { get; set; } = bytes;
        public List<string> AppliedPaths { get; } = [];

        public bool TryRead(string logicalPath, out byte[] content)
        {
            if (logicalPath.Replace('\\', '/').Split('/')[^1].Equals(basename, StringComparison.OrdinalIgnoreCase))
            {
                AppliedPaths.Add(logicalPath);
                content = Bytes;
                return true;
            }
            content = [];
            return false;
        }
    }
}
