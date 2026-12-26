using System.Buffers.Binary;
using System.Text;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private const long TextId = -5_000_000_001;
    private const string SamplePath = "assets/data/sample.bytes";

    public static void Run(string? gameRoot)
    {
        TestBundle();
        TestPixels();
        TestTypeTrees();
        TestSceneRecords();
        TestRotationTiming();
        TestSpriteClock();
        TestShaderLayouts();
        TestFieldMapManifest();
        TestCardSheets();
        TestManifests();
        if (gameRoot is not null)
        {
            TestInstalled(gameRoot);
            TestInstalledFieldMaps(gameRoot);
            TestInstalledLayouts(gameRoot);
        }
    }

    private static void TestBundle()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] bundle = BuildBundle();
            File.WriteAllBytes(path, bundle);
            long textOffset;
            long catalogOffset;
            using (UnityArchive archive = UnityArchive.Open(path))
            {
                UnityObject text = archive.Assets[SamplePath.ToUpperInvariant()];
                textOffset = text.Offset;
                catalogOffset = archive.Objects[1].Offset;
                UnityBundleCatalog catalog = (UnityBundleCatalog)archive.Containers.Single();
                Require(archive.Bundle is { HeaderSize: 60, DirectorySize: 20, FileOffset: 20, LevelsRequired: 1 } info && info.MinimumStreamedBytes == bundle.Length &&
                    info.FileSize + info.HeaderSize + info.FileOffset == bundle.Length && archive.UserInformation.Length == 0, "UnityRaw streaming and physical sizes");
                Require(catalog.Name == "sample" && catalog.BundleName == "test" && catalog.MainAsset.Asset.PathId == TextId && catalog.Dependencies.Single() == "base", "bundle catalog and dependencies");
                Require(catalog.Entries.Count == 2 && catalog.Entries[1].Preloads.Span[0].PathId == 2 && catalog.MainAsset.Preloads.Length == 2, "shared preload slices");
                Require(archive.UnityVersion == "5.2.3p2" && archive.Objects.Count == 3 && text.PathId == TextId, "serialized file index");
                Require(archive.Entries.Count == 2 && archive.Assets.Count == 1 && archive.Entries[1].Value.ClassId == UnityObject.Texture2D, "subassets in container order");
                Require(archive.ReadName(text) == "odd" && archive.ReadTextAsset(text).SequenceEqual(new byte[] { 0xFE, 0, 0xAB }), "aligned binary TextAsset");
                Require(archive.ReadObject(text).AsSpan().SequenceEqual(bundle.AsSpan((int)textOffset, text.Size)), "absolute object offset");
                UnityTexture2D texture = archive.ReadTexture2D(archive.Objects[2]);
                Require(texture.Name == "image" && texture.Width == 1 && texture.Height == 2 && texture.MipCount == 2, "Texture2D metadata");
                Require(texture.DecodeRgba32().SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), "top-down ARGB conversion and mip selection");
                Require(texture.DecodeRgba32(1).SequenceEqual(new byte[4]) && texture.Settings.Anisotropy == 1, "texture settings and smallest mip");
                Expect<ArgumentOutOfRangeException>(() => texture.DecodeRgba32(2));
                Expect<InvalidDataException>(() => archive.ReadTexture2D(text));
                using UnityArchive other = UnityArchive.Open(path);
                Expect<ArgumentException>(() => other.ReadTextAsset(text));
            }

            // A corrupt array length must not consume the next object.
            BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan((int)textOffset + 8), 20);
            File.WriteAllBytes(path, bundle);
            using (UnityArchive archive = UnityArchive.Open(path))
            {
                Expect<InvalidDataException>(() => archive.ReadTextAsset(archive.Objects[TextId]));
            }

            BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan((int)catalogOffset + 16), 1);
            File.WriteAllBytes(path, bundle);
            Expect<InvalidDataException>(() => UnityArchive.Open(path).Dispose());
            BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan((int)catalogOffset + 16), 0);
            int pathEnd = bundle.AsSpan().IndexOf(Encoding.UTF8.GetBytes(SamplePath)) + SamplePath.Length;
            BinaryPrimitives.WriteInt32LittleEndian(bundle.AsSpan((pathEnd + 3) & ~3), int.MaxValue);
            File.WriteAllBytes(path, bundle);
            Expect<InvalidDataException>(() => UnityArchive.Open(path).Dispose());

            File.WriteAllBytes(path, BuildBundle()[..^1]);
            Expect<InvalidDataException>(() => UnityArchive.Open(path).Dispose());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void TestPixels()
    {
        // Two constant BC3 blocks in Unity's bottom-up storage order.
        byte[] blocks = new byte[32];
        blocks[0] = 255;
        blocks[9] = 0xF8;
        blocks[16] = 128;
        blocks[24] = 0x1F;
        UnityTexture2D texture = new("test", 4, 8, 12, 1, blocks);
        byte[] pixels = texture.DecodeRgba32();
        Require(pixels.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 255, 128 }) && pixels.AsSpan(^4).SequenceEqual(new byte[] { 255, 0, 0, 255 }), "DXT5 color, alpha and row order");
        CheckPixel(1, [64], [255, 255, 255, 64]);
        CheckPixel(2, [0x43, 0xA7], [119, 68, 51, 170]);
        CheckPixel(3, [5, 6, 7], [5, 6, 7, 255]);
        CheckPixel(4, [5, 6, 7, 8], [5, 6, 7, 8]);
        CheckPixel(7, [0xE0, 7], [0, 255, 0, 255]);
        CheckPixel(10, [0, 0xF8, 0, 0, 0, 0, 0, 0], [255, 0, 0, 255]);
        Expect<InvalidDataException>(() => (texture with { Data = blocks[..^1] }).DecodeRgba32());
        Expect<InvalidDataException>(() => (texture with { Width = int.MaxValue }).DecodeRgba32());
        Expect<NotSupportedException>(() => (texture with { Format = 999 }).DecodeRgba32());
    }

    private static void CheckPixel(int format, byte[] input, byte[] expected)
    {
        UnityTexture2D texture = new("pixel", 1, 1, format, 1, input);
        Require(texture.DecodeRgba32().SequenceEqual(expected), $"texture format {format}");
    }

    private static void TestInstalled(string root)
    {
        string streaming = Path.Combine(root, "StreamingAssets");
        using UnityArchive events = UnityArchive.Open(Path.Combine(streaming, "p0data7.bin"));
        UnityObject opening = events.Assets["assets/resources/commonasset/eventengine/eventbinary/field/us/evt_alex1_ts_opening.eb.bytes"];
        Require(events.ReadTextAsset(opening).AsSpan().StartsWith("EV"u8), "installed event payload");
        FieldLighting[] lighting = events.Entries
            .Where(item => item.Key.StartsWith("assets/resources/commonasset/mapconfigdata/", StringComparison.OrdinalIgnoreCase))
            .Select(item => FieldLighting.Parse(events.ReadTextAsset(item.Value)))
            .ToArray();
        Require(lighting.Length == 818 && lighting.Sum(entry => entry.ActiveZoneCount) == 3101 && lighting.Sum(entry => entry.ActiveModelCount) == 5492, "installed map lighting profiles");
        Require(lighting.All(entry => entry.Models.Any(model => model.Model == ushort.MaxValue)), "default field actor profile");

        using UnityArchive fields = UnityArchive.Open(Path.Combine(streaming, "p0data11.bin"));
        UnityObject atlas = fields.Assets["assets/resources/fieldmaps/fbg_n00_tshp_map001_th_cgr_0/atlas.png"];
        UnityTexture2D texture = fields.ReadTexture2D(atlas);
        Require(texture.Format == 12 && texture.DecodeRgba32().Length == 4 * texture.Width * texture.Height, "installed field atlas");

        string data = new[] { "x64", "x86" }.Select(arch => Path.Combine(root, arch, "FF9_Data", "resources.assets")).First(File.Exists);
        using UnityArchive resources = UnityArchive.Open(data);
        KeyValuePair<string, UnityObject> entry = resources.Entries.First(pair => pair.Value.ClassId == UnityObject.TextAsset && pair.Key.StartsWith("embeddedasset/", StringComparison.Ordinal));
        Require(resources.ReadTextAsset(entry.Value).Length > 0 && resources.Entries.Count > resources.Assets.Count, "player mainData resource references");
    }

    private static byte[] BuildBundle(bool withTrees = false, int lastClass = 28, byte[]? lastObject = null)
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        writer.Write("UnityRaw\0"u8);
        WriteBigEndian(3);
        writer.Write("5.x.x\0"u8);
        writer.Write("5.2.3p2\0"u8);
        int sizes = (int)data.Position;
        WriteBigEndian(0);
        WriteBigEndian(60);
        WriteBigEndian(1);
        WriteBigEndian(1);
        WriteBigEndian(0);
        WriteBigEndian(0);
        WriteBigEndian(0);
        WriteBigEndian(20);
        writer.Write((byte)0);
        WriteBigEndian(1);
        writer.Write("sample\0"u8);
        WriteBigEndian(20);
        WriteBigEndian(0);
        writer.Write((byte)0);

        int start = (int)data.Position;
        writer.Write(new byte[20]);
        writer.Write("5.2.3p2\0"u8);
        writer.Write(5);
        writer.Write(withTrees);
        int[] classes = [142, 49, lastClass];
        long[] ids = [1, TextId, 2];
        writer.Write(classes.Length);
        foreach (int id in classes)
        {
            writer.Write(id);
            writer.Write(new byte[16]);
            if (withTrees)
            {
                WriteTree(writer, id);
            }
        }
        writer.Write(classes.Length);
        int[] offsets = new int[classes.Length];
        for (int i = 0; i < classes.Length; i++)
        {
            Align();
            writer.Write(ids[i]);
            offsets[i] = (int)data.Position;
            writer.Write(0L);
            writer.Write(classes[i]);
            writer.Write((ushort)classes[i]);
            writer.Write((short)-1);
            writer.Write((byte)0);
        }
        writer.Write(0); // Script references
        writer.Write(0); // External files
        writer.Write((byte)0);
        int metadataSize = (int)data.Position - start - 20;
        Align();
        int objects = (int)data.Position;
        WriteString("sample");
        writer.Write(2);
        foreach (long id in ids[1..])
        {
            writer.Write(0);
            writer.Write(id);
        }
        writer.Write(2);
        for (int i = 0; i < 2; i++)
        {
            WriteString(SamplePath);
            writer.Write(i);
            writer.Write(1);
            writer.Write(0);
            writer.Write(ids[i + 1]);
        }
        writer.Write(0);
        writer.Write(2);
        writer.Write(0);
        writer.Write(TextId);
        writer.Write(1);
        WriteString("test");
        writer.Write(1);
        WriteString("base");
        writer.Write(0);
        int text = (int)data.Position;
        WriteString("odd");
        writer.Write(3);
        writer.Write(new byte[] { 0xFE, 0, 0xAB, 0 });
        WriteString("");
        int image = (int)data.Position;
        if (lastObject != null)
        {
            writer.Write(lastObject);
        }
        else
        {
            WriteString("image");
            foreach (int field in new[] { 1, 2, 12, 5, 2, 0, 1, 2, 1, 1, 0, 0, 0, 1, 12 })
            {
                writer.Write(field);
            }
            writer.Write(new byte[] { 8, 5, 6, 7, 4, 1, 2, 3, 0, 0, 0, 0 });
        }

        int total = (int)data.Length;
        int[] positions = [objects, text, image, total];
        for (int i = 0; i < classes.Length; i++)
        {
            data.Position = offsets[i];
            writer.Write(positions[i] - objects);
            writer.Write(positions[i + 1] - positions[i]);
        }
        data.Position = sizes;
        WriteBigEndian(total);
        data.Position = sizes + 16;
        WriteBigEndian(total - 60);
        WriteBigEndian(total - 60);
        WriteBigEndian(total);
        data.Position = start - 5;
        WriteBigEndian(total - start);
        data.Position = start;
        WriteBigEndian(metadataSize);
        WriteBigEndian(total - start);
        WriteBigEndian(15);
        WriteBigEndian(objects - start);
        return data.ToArray();

        void WriteBigEndian(int value)
        {
            writer.Write(BinaryPrimitives.ReverseEndianness(value));
        }

        void Align()
        {
            while (data.Position % 4 != 0)
            {
                writer.Write((byte)0);
            }
        }

        void WriteString(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
            Align();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Unity reader check failed for {message}.");
        }
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidDataException($"Expected {typeof(T).Name}.");
    }
}
