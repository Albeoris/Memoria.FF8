using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleTests
{
    public static void Run(string? gameRoot)
    {
        TestSceneLayout();
        TestEffectDirectory();
        TestDrawPackets();
        TestTexturePage();
        TestMotion();
        TestObjectPackets();
        if (gameRoot is not null)
        {
            TestInstalled(gameRoot);
            TestSceneBounds(gameRoot);
            TestModel(gameRoot);
        }
    }

    public static void TestSceneBounds(string root)
    {
        using Ff9Resources resources = new(root);
        GeometryCatalog geometry = resources.Catalog.Geometry;
        Require(geometry.Dimensions(443) == new GeometryDimensions(356, 154, 19), "field model dimensions from the logical geometry");
        Require(geometry.Dimensions(428).Radius == 449 && geometry.Dimensions(429).Radius == 264, "independent model radii");
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, 1];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], seed: 1, pattern: 0);
        byte[] init = Ff9BattleEffectNative.MakeScene(battle);
        Require(init.Length == 352 && battle.Units.Count > 3, "battle with multiple enemy records");
        foreach ((int index, BattleUnit unit) in battle.Units.Index())
        {
            ReadOnlySpan<byte> record = init.AsSpan(8 + 32 * index, 32);
            int spell = BinaryPrimitives.ReadInt32LittleEndian(record[8..]);
            int model = BinaryPrimitives.ReadInt32LittleEndian(record[12..]);
            int height = BinaryPrimitives.ReadInt32LittleEndian(record[16..]);
            Require(BinaryPrimitives.ReadInt16LittleEndian(record[20..]) == unit.Mask && record[3] == unit.Position, "the dense battle mask and original party position remain separate");
            Require((spell, model, height) == (unit.IsPlayer ? (256, 256, 512) : (720, 449, 1440)), $"leader bounds for {unit.Slot} were {spell}, {model}, {height}");
        }

        BattleAction action = new(0, BattleActionKind.Attack, 0, 16, 0, 1, 0, false, false);
        Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, new BattleEffectCue(100));
        Require(Callback(121) == 9, "battle membership uses original party positions");
        battle.Units[1].Active = false;
        Require(Callback(121) == 9 && Callback(123) == 1, "membership is retained when a unit leaves the active roster");
        battle.Units[1].Expelled = true;
        Require(Callback(121) == 1, "expulsion clears the original party position");
        Callback(114, -1);
        Require(Callback(115) == 1, "the command status is a single flag");
        Callback(114, 0);
        Require(Callback(115) == 0, "the command status can be cleared");
        Callback(118, 256);
        Require(Callback(117) == 0, "background intensity is an unsigned byte");

        int Callback(int operation, int value = 0)
        {
            return native.Handle(operation << 24, value, 0, 0, 0, 0);
        }
    }

    private static void TestDrawPackets()
    {
        byte[] source = new byte[52];
        source[3] = 12;
        source[7] = 0x4A;
        source[14] = 53;
        source[26] = 0x42;
        source[27] = 1;
        source[40] = 207;
        source[44] = 254;
        source[45] = 255;
        source[49] = 110;
        BattleDrawPacket copy = new(source);
        Require(copy.ScreenCopy && copy.Textured && copy.SemiTransparent && copy.PolygonSize == 4 && copy.Shaded, "screen copy command shape");
        Require(copy.Palette == 53 && copy.Page(44) == 322 && BattleDrawPacket.IsDisplay(copy.Page(44)), "per-primitive texture and palette");
        Require(copy.PolygonPosition(3).X == -2 && copy.PolygonTexel(3).Y == 110 && copy.Color(3).X == 207, "last interleaved vertex");
        source[3] = 4;
        source[7] = 0xE7;
        source[8] = 254;
        source[9] = 255;
        source[10] = 7;
        source[12] = 10;
        source[16] = 2;
        source[18] = 3;
        BattleDrawPacket move = new(source);
        Require(move.Length == 20 && move.ImageMove == new BattleImageMove(7, -2, 53, 10, 3, 2), "signed display copy with trailing data");
        source[7] = 0x66;
        BattleDrawPacket sprite = new(source);
        Require(sprite.Page(123) == 123 && sprite.SpriteSize.X == 2 && sprite.SpriteSize.Y == 3, "sprite size and inherited page");
        source[7] = 0x3C;
        try
        {
            _ = new BattleDrawPacket(source);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted a short textured four-vertex packet.");
    }

    private static void TestObjectPackets()
    {
        byte[] geometry = new byte[304];
        geometry[2] = geometry[3] = 1;
        Word(12, 20);
        Word(16, 24);
        for (int kind = 0; kind < 8; kind++)
        {
            Word(26 + 2 * kind, 1);
        }
        Word(44, 64);
        Word(48, 68);
        Word(52, 100);
        Word(56, 272);
        Word(60, 300);
        Word(64, 4);
        geometry[300] = 211;
        PsgFace[] faces = PsgObject.Read(geometry).Model.Meshes.Single().Faces;
        Require(faces.Length == 8 && faces.Count(f => f.D.HasValue) == 4 && faces.Count(f => f.Texture.HasValue) == 4, "all PSG primitive kinds");
        Require(faces.Select(f => f.A.Color.X).SequenceEqual([0f, 0, 211, 211, 211, 211, 0, 0]), "shared and inline PSG colors");
        Word(100 + 24 + 20 + 16, 1);
        try
        {
            PsgObject.Read(geometry);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted an invalid PSG vertex color index.");

        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(geometry.AsSpan(offset), value);
    }

    private static void TestTexturePage()
    {
        TestVram memory = new();
        memory.Words[0] = 0x7fff;
        memory.Words[1] = 0x8000;
        memory.Words[PsxTexturePage.Width] = 0x0010;
        memory.Words[PsxTexturePage.Width * 256] = 0x1110;
        byte[] image = new byte[256 * 256 * 4];
        PsxTexturePage.DecodeRgba32(memory, 0x90, 0x7fff, image);
        Require(image.AsSpan(0, 8).SequenceEqual<byte>([248, 248, 248, 255, 0, 0, 0, 255]), "palette wraps from the final VRAM row and preserves high-bit black");
        PsxTexturePage.DecodeRgba32(memory, 0, 0, image);
        Require(image[3] == 0, "transparent zero in a four-bit palette");
        PsxTexturePage.DecodeRgba32(memory, 0x10f, 0, image);
        Require(image[64 * 4] == 128, "direct page continues on the next VRAM row");
    }

    private sealed class TestVram : IPsxTextureSource
    {
        public ushort[] Words { get; } = new ushort[PsxTexturePage.Width * PsxTexturePage.Height];

        public void CopyRow(int x, int y, Span<ushort> destination)
        {
            Words.AsSpan(y * PsxTexturePage.Width + x, destination.Length).CopyTo(destination);
        }
    }

    private static void TestMotion()
    {
        byte[] bytes = new byte[43];
        bytes[2] = 2;
        bytes[4] = 36;
        bytes[10] = 6;
        bytes[12] = 20;
        bytes[16] = 28;
        bytes[20] = 40;
        bytes[26] = 6;
        bytes[28] = 42;
        bytes[34] = 6;
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(36), -100);
        bytes[38] = 80;
        bytes[40] = 3;
        bytes[41] = 4;
        bytes[42] = 0xa7;
        PshMotion clip = new(bytes, 1);
        Require(clip.Translation(0).X == -100 && clip.Translation(1).X == 80, "signed translation keys");
        Require(clip.Rotation(0, 0).X == 55 * (MathF.Tau / 4096) && clip.Rotation(1, 0).X == 74 * (MathF.Tau / 4096), "packed rotation keys");
        try
        {
            _ = new PshMotion(bytes.AsMemory(0, 42), 1);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted a truncated PSH rotation track.");
    }

    private static void TestModel(string root)
    {
        using Ff9Resources resources = new(root);
        ReadOnlySpan<BattleEffectStyle> styles = resources.BattleEffectStyles;
        Require(styles.Length == 511 && resources.BattleEffectAlpha.SequenceEqual([63, 127, 127, 31]), "installed blend settings");
        Require(styles[1] == new BattleEffectStyle(2, 0.0295f, false, 2), "default effect style");
        Require(styles[86].Threshold == 0.05f && styles[381] is { Intensity: 1.5f, SubtractOrder: 0 }, "effect coverage and intensity");
        Require(styles[149].Transfer == EffectImageTransfer.Ignore && styles[274].Transfer == EffectImageTransfer.Capture && styles[293].Transfer == EffectImageTransfer.Move, "image transfers and one-shot snapshots");
        BattleEffectStyle track = styles[381];
        Require(track.SubtractOrderAt(1003) == 0 && track.SubtractOrderAt(1004) == 2 && track.SubtractOrderAt(1192) == 2 && track.SubtractOrderAt(1193) == 0, "native frame boundaries of the subtractive pass");
        Require(styles[490] is { AddFirst: true, SubtractOrder: 1 }, "combination of independent render-order flags");
        const string name = "GEO_MON_B3_196";
        PsgModel model = resources.ReadEffectModel(name);
        Require(model.Meshes.Sum(mesh => mesh.Vertices.Length) == 399, "PSG vertex groups");
        PsgFace[] faces = model.Meshes.SelectMany(mesh => mesh.Faces).ToArray();
        Require(faces.Count(face => face.D.HasValue) == 60 && faces.Count(face => !face.D.HasValue) == 544, "PSG quad and triangle packets");
        PshMotion clip = resources.ReadEffectMotion("ANH_MON_B3_196_000", model);
        Require(clip.Frames == 1 && clip.Translation(0) == default && clip.Rotation(0, 0).X == 2047 * (MathF.Tau / 4096), "PSH static pose");
        for (int i = 0; i < 3; i++)
        {
            IndexedTim texture = resources.ReadEffectTexture(name, i);
            Require(texture is { Width: 128, Height: 128 } && texture.PaletteY == 224 + i && texture.DecodeRgba32().Length == 65536, "PSG texture sheet");
        }

        BattleEffectGroup group = BattleEffectArchive.Read(resources.ReadBattleEffect(179)!).Groups.Single();
        PsgModelBank bank = group.ReadModels().Single();
        Require(bank.Model.Bones.Length == 77 && bank.Motions.Select(m => m.Frames).SequenceEqual([21, 72, 63, 151, 30]), "PSH offsets from the texture directory into model data");
        Require(bank.Pages[0] == new PsgPage(147, 128, 14736) && bank.Pages[1] == new PsgPage(147, 0, 14800), "PSG image bands and separate CLUT rows");
        Require(bank.Textures.DecodeRgba32(bank.Pages[0].Page, bank.Pages[0].Palette).Count(value => value != 0) == 249240, "PSG packed page upload");
        Require(group.ReadSupplements().Count() == 16, "effect supplement offsets end before the sector padding");
        PsgObject shaded = ((EffectSupplement.Geometry)group.ReadAttachments().ElementAt(6)).Object;
        Require(shaded.UsesTextureList && shaded.Surfaces[1] == new PsgSurface(149, 15872, default), "SO surface and palette addresses");
        PsgFace face = shaded.Model.Meshes[0].Faces[72];
        Require(face.Gouraud && face.Texture.HasValue && face.A.Uv.Y == 111 && face.A.Color.X == 128 && face.D?.Color.X == 192, "SO shaded quad colors and UVs");
        TestAttachments(resources);
        byte[] directory = group.Sections.Single(s => s.Kind == BattleEffectSectionKind.ModelTextures).Primary.ToArray();
        ReadOnlyMemory<byte> geometry = group.Sections.Single(s => s.Kind == BattleEffectSectionKind.Model).Primary;
        Array.Clear(directory, 384, 4);
        try
        {
            PsgModelBank.Read(directory, geometry);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted a PSH motion overlapping the directory.");
    }

    private static void TestAttachments(Ff9Resources resources)
    {
        BattleEffectGroup paths = BattleEffectArchive.Read(resources.ReadBattleEffect(210)!).Groups.Single();
        EffectSupplement[] records = paths.ReadAttachments().ToArray();
        var points = (EffectSupplement.Samples)records[0];
        Require(points.Tracks.Length == 9 && points.Tracks[0].Count == 7 && points.Tracks[0].Sample(0).SequenceEqual<short>([68, 0, -1094]), "nested three-axis paths");
        var poses = (EffectSupplement.Samples)records[16];
        Require(poses.Tracks.Length == 6 && poses.Tracks[0].Count == 16 && poses.Tracks[0].Sample(0).SequenceEqual<short>([1191, 6, -2000, 0, 2049, 0]), "paired effect vectors");
        var factors = (EffectSupplement.Samples)records[15];
        Require(factors.Tracks.Single().Sample(0)[0] == 4096, "scalar effect samples");

        BattleEffectGroup particles = BattleEffectArchive.Read(resources.ReadBattleEffect(494)!).Groups.Single();
        FieldTextureTrack[] animations = particles.ReadModels().Single().TextureAnimations;
        Require(animations.Length == 9 && animations.All(track => track.Destination == 2) && animations[3].Frames.Length == 3, "summon texture animation directory and page binding");
        EffectEmitter[] emitters = particles.ReadAttachments().Cast<EffectEmitter>().ToArray();
        Require(emitters[3].Slots[0] is { Primary.Image: EffectGradient, Secondary.Image: EffectCells }, "paired particle graphics");
        EffectEmitterSlot[] slots = emitters[4].Slots;
        Require(slots[0].Primary.Image is EffectScaledSprite && ReferenceEquals(slots[0].Primary, slots[1].Primary), "shared particle sprite");
        EffectRing ring = (EffectRing)slots[2].Secondary!.Image;
        Require(ring.Map is { Page: 155, Palette: 15936 } && ring.Directions.Length == 41 && ring.Directions[0] == ring.Directions[^1], "textured ring geometry starts after per-frame shifts");
        byte[] truncated = particles.ReadSupplements().Last()[..^4].ToArray();
        try
        {
            EffectSupplement.Read(truncated);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted a truncated effect ring.");
    }

    private static void TestEffectDirectory()
    {
        const int sector = 2048;
        byte[] file = new byte[sector * 19];
        ushort[] header = [1, 0, 3, 0x100, 9, 0x101, 8, 3, 1];
        for (int i = 0; i < header.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(i * 2), header[i]);
        }
        file[1024] = 1;
        file[1025] = 23;
        file[sector] = 12;
        file[sector + 4] = 28;
        file[sector + 12] = 28;
        file[sector + 16] = 1;
        file[sector + 24] = 64;
        file[sector + 27] = 1;
        file[sector + 28] = 31;
        file[sector + 28 + 16384] = 31;
        file[10 * sector + 1] = 124;
        file[18 * sector] = 65;
        BattleEffectArchive effect = BattleEffectArchive.Read(file);
        Require(effect.Instructions.Single() == new BattleEffectInstruction(1, 23, 0), "three-byte effect sequence");
        BattleEffectGroup group = effect.Groups.Single();
        Require(group.Program.Length == sector && group.Program.Span[0] == 65, "effect program boundary");
        byte[] page = group.ReadTextureBank().DecodeRgba32(256, 0);
        int next = 128 * 256 * 4;
        Require(page[0] == 248 && page[next] == 0 && page[next + 2] == 248, "a texture continuation skips the previous transfer's padding");
        RejectArchive(file.AsMemory(0, file.Length - sector));
        file.AsSpan(1024, 1024).Fill(1);
        RejectArchive(file);

        static void RejectArchive(ReadOnlyMemory<byte> data)
        {
            try
            {
                BattleEffectArchive.Read(data);
            }
            catch (InvalidDataException)
            {
                return;
            }
            throw new InvalidOperationException("Accepted an invalid effect archive.");
        }
    }

    private static void TestSceneLayout()
    {
        const int monster = 8 + 2 * 56;
        const int attack = monster + 116;
        byte[] bytes = new byte[attack + 16];
        bytes[0] = 7;
        bytes[1] = 2;
        bytes[2] = 1;
        bytes[3] = 1;
        bytes[4] = 0x20;
        bytes[5] = 0x20;
        bytes[9] = 1;
        bytes[17] = 3;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 0x83000012);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), -123);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(26), -2048);
        bytes[28] = 0xFF; // Unused slot
        bytes[65] = 2;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(monster), 0x80000001);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(monster + 12), 60000);
        bytes[monster + 24] = 77;
        bytes[monster + 62] = 4;
        bytes[monster + 86] = 0xFE;
        bytes[monster + 92] = 0x80;
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(monster + 108), -300);
        uint command = 0x80000000u | (0xACDu << 17) | (0x123u << 8) | 0x94;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(attack), command);
        bytes[attack + 4] = 9;
        bytes[attack + 5] = 220;

        BattleScene scene = BattleScene.Read(bytes);
        Require(scene.Flags == (BattleSceneFlags.NoEscape | BattleSceneFlags.FieldMusic), "16-bit flags");
        Require(scene.Patterns.Count == 2 && scene.Patterns[0].AbilityPoints == 0x83000012 && scene.Patterns[1].Spawns.Count == 2, "fixed formation stride and active slots");
        BattleSpawn placement = scene.Patterns[0].Spawns.Single();
        Require(placement is { Targetable: true, Multiple: true, X: -123, Rotation: -2048 }, "placement fields");
        BattleMonster type = scene.Monsters.Single();
        Require(type.ImmuneStatuses == 0x80000001 && type.MaxHp == 60000 && type.StealItems[0] == 77 && type.Elements.Half == 4, "monster parameters");
        Require(type.Icons[0] is { Y: -2, Z: -128 } && type.Shadow.OffsetZ == -300, "signed icon and shadow offsets");
        Require(scene.Attacks.Single() is { Cursor: 4, DefaultCursor: true, SubWindow: 4, VisualId: 0x123, SoundId: 0xACD, DefaultDead: true, Program: 9, Power: 220 }, "packed command and attack fields");
        Reject(bytes[..^1]);
        bytes[16] = 1;
        Reject(bytes);
        bytes[16] = 0;
        bytes[9] = 5;
        Reject(bytes);
    }

    private static void TestInstalled(string root)
    {
        using UnityArchive archive = UnityArchive.Open(Path.Combine(root, "StreamingAssets", "p0data2.bin"));
        int sceneCount = 0;
        foreach ((string path, UnityObject asset) in archive.Entries)
        {
            if (path.EndsWith("/dbfile0000.raw16.bytes", StringComparison.OrdinalIgnoreCase))
            {
                BattleScene.Read(archive.ReadTextAsset(asset));
                sceneCount++;
            }
        }
        Require(sceneCount == 562, "installed battle database count");

        const string directory = "assets/resources/battlemap/battlescene/evt_battle_th_e001/";
        Require(archive.Assets.ContainsKey(directory + "336.raw17.bytes"), "opening battle sequence reference");
        BattleScene opening = BattleScene.Read(archive.ReadTextAsset(archive.Assets[directory + "dbfile0000.raw16.bytes"]));
        BattlePattern pattern = opening.Patterns.Single();
        Require(pattern.Spawns.Select(spawn => spawn.MonsterIndex).SequenceEqual(new byte[] { 0, 1, 2 }), "opening formation order");
        Require(pattern.Spawns.All(spawn => spawn is { Targetable: true, X: -400, Y: 0, Z: 400 }), "opening placements");
        BattleMonster[] monsters = pattern.Spawns.Select(spawn => opening.Monsters[spawn.MonsterIndex]).ToArray();
        Require(monsters[0] is { ModelId: 428, MaxHp: 10188, MaxMp: 223, Level: 1, Gil: 805, InitialStatuses: 128 }, "Masked Man scene parameters before scripts");
        Require(monsters[1] is { ModelId: 429, MaxHp: 35 } && monsters[2] is { ModelId: 430, MaxHp: 37 }, "mask parameters");
        Require(opening.Attacks.Count == 8 && opening.Attacks[0] is { Program: 8, Power: 8, Rate: 100 }, "opening attacks");
    }

    private static void Reject(byte[] data)
    {
        try
        {
            BattleScene.Read(data);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidDataException("Malformed battle scene accepted.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Battle scene check failed for {message}.");
        }
    }
}
