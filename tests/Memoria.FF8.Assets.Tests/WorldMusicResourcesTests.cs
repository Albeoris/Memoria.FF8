using System.Buffers.Binary;
using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class WorldMusicResourcesTests
{
    [Fact]
    public void ReadsOnlyTheSelectedMusicResourcesAndAuthenticatesTheirPayloads()
    {
        using MusicSource source = new();
        WorldMusicResources reader = new(new ResourceService(source, "fr"));
        Assert.Empty(source.Opens);
        Assert.Throws<NotSupportedException>(() => reader.ReadMusicResource(89));
        Assert.Empty(source.Opens);

        NativeWorldMusicResource file = reader.ReadMusicFileResource(5);
        Assert.Equal([new ResourceKey("world/music5.obj")], source.Opens);
        Assert.Equal((byte)89, file.MusicId);
        Assert.Equal("dat/music5.obj", file.File!.RelativePath);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(source.File.AsSpan(8))), file.Sha256);

        NativeWorldMusicResource first = reader.ReadMusicResource(41);
        NativeWorldMusicResource second = reader.ReadMusicResource(24);
        ResourceKey settings = NativeResourceNames.WorldSettings("fr");
        Assert.Equal([new ResourceKey("world/music5.obj"), settings, settings], source.Opens);
        Assert.Equal((42, Convert.ToHexString(SHA256.HashData(source.Settings.AsSpan(196, 16)))), (first.Section, first.Sha256));
        Assert.Equal((44, Convert.ToHexString(SHA256.HashData(source.Settings.AsSpan(212, 16)))), (second.Section, second.Sha256));

        source.File[12] = 0;
        Assert.Throws<InvalidDataException>(() => reader.ReadMusicFileResource(5));
        source.Settings[200] = 0;
        Assert.Throws<InvalidDataException>(() => reader.ReadMusicResource(41));
    }

    private sealed class MusicSource : IResourceSource, IGameNativeMemorySource
    {
        private const uint FilenameAddress = 0xC76000;
        private static ReadOnlySpan<byte> Filename => "dat\\music5.obj;1\0"u8;

        public MusicSource()
        {
            BinaryPrimitives.WriteInt32LittleEndian(File, 8);
            BinaryPrimitives.WriteInt32LittleEndian(File.AsSpan(4), 24);
            WriteAkao(File.AsSpan(8), 89);
            for (int section = 0; section < 48; section++)
            {
                int offset = section <= 42 ? 196 : section <= 44 ? 212 : 228;
                BinaryPrimitives.WriteInt32LittleEndian(Settings.AsSpan(section * sizeof(uint)), offset);
            }
            WriteAkao(Settings.AsSpan(196), 41);
            WriteAkao(Settings.AsSpan(212), 24);
        }

        public ResourceSourceDescriptor Descriptor { get; } = new("synthetic-world-music", GameDataEdition.Classic, []);
        public byte[] File { get; } = new byte[24];
        public byte[] Settings { get; } = new byte[229];
        public List<ResourceKey> Opens { get; } = [];
        public string SourceHash => throw new NotSupportedException();

        public ResourceContent? Find(ResourceKey key)
        {
            byte[] bytes = key.Path switch
            {
                "world/music5.obj" => File,
                "world/wmsetfr.obj" => Settings,
                _ => throw new InvalidOperationException($"Unexpected world music resource {key}.")
            };
            return new ResourceContent(key, "obj", 1, Descriptor.Id, () =>
            {
                Opens.Add(key);
                return new MemoryStream(bytes, writable: false);
            });
        }

        public byte[] Read(uint address, int count)
        {
            if (address == 0xC75EF0 && count == sizeof(uint))
            {
                byte[] pointer = new byte[sizeof(uint)];
                BinaryPrimitives.WriteUInt32LittleEndian(pointer, FilenameAddress);
                return pointer;
            }
            return Filename.Slice(checked((int)(address - FilenameAddress)), count).ToArray();
        }

        public byte[] ReadLoader(uint address, int count)
        {
            throw new NotSupportedException();
        }

        public void Dispose()
        {
        }

        private static void WriteAkao(Span<byte> payload, byte music)
        {
            "AKAO"u8.CopyTo(payload);
            payload[4] = checked((byte)(music + 1));
        }
    }
}
