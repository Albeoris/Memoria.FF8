using System.Buffers.Binary;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static class BattleTests
{
    public static void Run(string? gameRoot)
    {
        TestSceneLayout();
        TestEffectDirectory();
        if (gameRoot is not null)
        {
            TestInstalled(gameRoot);
        }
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
