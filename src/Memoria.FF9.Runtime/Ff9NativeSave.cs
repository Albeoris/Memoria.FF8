using System.Buffers.Text;
using System.Text.Json.Serialization;
using Memoria.FF9.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    // Keep imported settings, achievement lists, unused fields and reserved bytes with their originating playthrough.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal byte[]? NativeSaveData { get; set; }
}

public sealed partial class Ff9Session
{
    internal static Ff9Session EnterNativeMap(Ff9Resources resources, GameProgress progress, FieldState field, byte[] globals, bool retainEffectGraphics)
    {
        // The PC format stores the map and global variables. As on a normal field transition,
        // the loaded map's own entry script allocates actors and chooses its entry point.
        Ff9Session session = new(resources, progress, field, globals, retainEffectGraphics);
        session.Machine.BindParty(progress.Party.Slots);
        return session;
    }

    internal Ff9Resources NativeSaveResources()
    {
        if (failed || nextMap != null || Battle != null || GameOver || State.Ending != null || State.Movie is { Playing: true, Ended: false } ||
            State.QuadMist != null || State.ReturningFromBattle || BattleGuests != null)
        {
            throw new InvalidOperationException("A native FFIX save requires a completed field or world map tick with a local party.");
        }
        return resources;
    }
}

/// <summary>Steam FFIX v1. The PC serializer sorts fields by key within each module, preserves array order and packs values without alignment.</summary>
internal static partial class Ff9NativeSave
{
    private const int GlobalCount = 2048;
    private const int Event = 4 + 19;
    private const int MiniGame = Event + 4096 + 4;
    private const int CardSize = 11;
    private const int Scores = MiniGame + 100 * CardSize;
    private const int Common = Scores + 6;
    private const int Items = Common + 10;
    private const int Players = Items + 256 * 2;
    private const int PlayerSize = 244;
    private const int RareItems = Players + 9 * PlayerSize;
    private const int Party = RareItems + 64;
    private const int Settings = Party + 8;
    private const int Sound = Settings + 15 * 8 + 10 * (128 + 4) + 4;
    private const int LegacyTime = Sound - 4;
    private const int World = Sound + 4;
    private const int Achievements = World + 23;
    private const int Extensions = Achievements + (221 + 100 + 17 + 63 + 300 + 11) * 4;
    private const int CapacityBonuses = Extensions + 3 * 512;
    private const int Time = Extensions + 4 * 512;
    private const int Summons = Extensions + 7 * 512 + 4;
    internal const int DataSize = Extensions + 8 * 512 + 1536 - 4;

    // The PC serializer sorts keys 000010 through 000017 after abnormal_status and before 00002.
    private static readonly int[] SummonAbilities = [67, 55, 72, 60, 58, 74, 62, 64, 49, 51, 53, 70, 68, 69, 71, 66];

    internal static ulong WindowType(ReadOnlySpan<byte> data) => ReadUInt64LittleEndian(data[(Sound - 12)..]);

    internal static Ff9Session Restore(Ff9Resources resources, byte[] data, bool retainEffectGraphics)
    {
        CheckRecord(data);
        ReadOnlySpan<byte> bytes = data;
        int map = data[11] switch
        {
            1 => ReadInt16LittleEndian(bytes[9..]),
            3 => ReadInt16LittleEndian(bytes[21..]),
            _ => throw new NotSupportedException($"Unsupported FFIX save mode {data[11]}.")
        };
        if (data[11] == 3 ? map is < 9000 or > 9012 : !resources.Catalog.Locations.ContainsKey(map))
        {
            throw new InvalidDataException($"Invalid FFIX map {map} for mode {data[11]}.");
        }
        byte[] globals = ReadGlobals(bytes);
        float timer = ReadSingleLittleEndian(bytes[13..]);
        int bgm = ReadInt32LittleEndian(bytes[Sound..]);
        uint hint = ReadUInt32LittleEndian(bytes[(World + 19)..]);
        if (!float.IsFinite(timer) || timer < 0 || timer >= int.MaxValue / Ff9Session.FieldTicksPerSecond || data[17] > 1 || data[18] > 1)
        {
            throw new InvalidDataException("Invalid FFIX timer.");
        }
        if (hint > byte.MaxValue)
        {
            throw new NotSupportedException($"Unsupported FFIX Chocograph index {hint}.");
        }
        GameProgress progress = new()
        {
            NativeSaveData = data,
            LastBattle = ReadInt16LittleEndian(bytes[4..]),
            TimerTicks = (int)Math.Round((double)timer * Ff9Session.FieldTicksPerSecond),
            TimerRunning = data[17] != 0,
            TimerVisible = data[18] != 0,
            Steps = ReadInt32LittleEndian(bytes[(Event + 4096)..]),
            DragonCount = ReadInt16LittleEndian(bytes[Common..]),
            EscapeCount = ReadUInt16LittleEndian(bytes[(Common + 2)..]),
            FrogCount = ReadInt16LittleEndian(bytes[(Common + 4)..]),
            Gil = ReadInt32LittleEndian(bytes[(Common + 6)..]),
            StealCount = ReadInt16LittleEndian(bytes[(Party + 4)..]),
            Ticks = ReadPlayTicks(bytes),
            World = data[11] == 3 ? ReadWorld(bytes[World..], ReadUInt16LittleEndian(globals)) : null,
            Chocograph = (byte)hint,
            Music = bgm < 0 ? default : new FieldMusicState(new FieldTrack(bgm), null)
        };
        for (int i = 0; i < SummonAbilities.Length; i++)
        {
            if (data[Summons + i] != 0)
            {
                progress.SeenSummons.Add(SummonAbilities[i]);
            }
        }
        ReadInventory(bytes, progress);
        ReadParty(bytes, progress, resources.Party, ReadUInt16LittleEndian(globals));
        ReadCards(bytes, progress);
        FieldState field = new() { Map = map };
        progress.ValidateInventory();
        progress.Party.ValidateAndRestore(resources.Party);
        progress.ValidateCards(field, resources);
        return Ff9Session.EnterNativeMap(resources, progress, field, globals, retainEffectGraphics);
    }

    private static void CheckRecord(ReadOnlySpan<byte> data)
    {
        if (data.Length != DataSize + 4 || !data.StartsWith("SAVE"u8))
        {
            throw new InvalidDataException("Invalid FFIX save record.");
        }
    }

    internal static long ReadPlayTicks(ReadOnlySpan<byte> data)
    {
        CheckRecord(data);
        // The player consults the double-precision extension only when the original setting is negative.
        float original = ReadSingleLittleEndian(data[LegacyTime..]);
        double duration = original >= 0 ? original : ReadDoubleLittleEndian(data[Time..]);
        double ticks = duration * Ff9Session.FieldTicksPerSecond;
        if (!double.IsFinite(ticks) || ticks < 0 || ticks >= (double)long.MaxValue)
        {
            throw new InvalidDataException("Invalid FFIX elapsed play time.");
        }
        return (long)Math.Round(ticks);
    }

    private static WorldState ReadWorld(ReadOnlySpan<byte> data, ushort scenario)
    {
        float degrees = ReadSingleLittleEndian(data);
        int raise = ReadInt16LittleEndian(data[12..]);
        int rate = ReadInt32LittleEndian(data[15..]);
        if (!float.IsFinite(degrees) || raise is < 0 or > 4096 || data[14] > 1)
        {
            throw new InvalidDataException("Invalid FFIX world camera.");
        }

        // Native map entry completes an in-flight tilt. Standalone snapshots resume it frame by frame.
        int height = rate < 0 ? 0 : rate > 0 ? 4096 : raise;
        return new WorldState
        {
            Scenario = scenario,
            CameraYaw = (int)MathF.Round(degrees % 360 * 4096 / 360) & 4095,
            CameraRaise = height,
            CameraDescentPending = data[14] != 0 && height > 0
        };
    }

    private static void WriteWorldCamera(Span<byte> data, WorldState world)
    {
        WriteSingleLittleEndian(data, world.CameraYaw * (360f / 4096));
        WriteInt16LittleEndian(data[12..], checked((short)world.CameraRaise));
        data[14] = (byte)(world.CameraDescentForced ? 1 : 0);
        WriteInt32LittleEndian(data[15..], world.CameraRaiseRate);
    }

    internal static byte[] ReadGlobals(ReadOnlySpan<byte> data)
    {
        CheckRecord(data);
        byte[] globals = new byte[GlobalCount];
        ReadOnlySpan<byte> text = data.Slice(Event, 4096).TrimEnd((byte)0);
        if (Base64.DecodeFromUtf8(text, globals, out int consumed, out int written) != System.Buffers.OperationStatus.Done || consumed != text.Length || written != GlobalCount)
        {
            throw new InvalidDataException("Invalid FFIX event globals.");
        }
        return globals;
    }

    internal static byte[] Capture(Ff9Session session)
    {
        Ff9Resources resources = session.NativeSaveResources();
        GameProgress progress = session.Progress;
        progress.ValidateInventory();
        progress.ValidateCards(session.State, resources);
        byte[] data = progress.NativeSaveData?.ToArray() ?? NewRecord();
        CheckRecord(data);
        Span<byte> bytes = data;
        WriteInt16LittleEndian(bytes[4..], checked((short)progress.LastBattle));
        if (session.World == null)
        {
            WriteInt16LittleEndian(bytes[7..], checked((short)resources.Catalog.Locations[session.Field.Id]));
            WriteInt16LittleEndian(bytes[9..], checked((short)session.Field.Id));
            data[11] = 1;
        }
        else
        {
            WriteInt16LittleEndian(bytes[21..], checked((short)session.Field.Id));
            data[11] = 3;
            WriteWorldCamera(bytes[World..], progress.World!);
        }
        WriteSingleLittleEndian(bytes[13..], (float)progress.TimerTicks / Ff9Session.FieldTicksPerSecond);
        data[17] = (byte)(progress.TimerRunning ? 1 : 0);
        data[18] = (byte)(progress.TimerVisible ? 1 : 0);
        Span<byte> globals = bytes.Slice(Event, 4096);
        globals.Clear();
        if (session.Machine.Globals.Length != GlobalCount || Base64.EncodeToUtf8(session.Machine.Globals, globals, out _, out _) != System.Buffers.OperationStatus.Done)
        {
            throw new InvalidDataException("Invalid FFIX event globals.");
        }
        WriteInt32LittleEndian(bytes[(Event + 4096)..], progress.Steps);
        WriteInt16LittleEndian(bytes[Common..], checked((short)progress.DragonCount));
        WriteUInt16LittleEndian(bytes[(Common + 2)..], checked((ushort)progress.EscapeCount));
        WriteInt16LittleEndian(bytes[(Common + 4)..], progress.FrogCount);
        WriteInt32LittleEndian(bytes[(Common + 6)..], progress.Gil);
        WriteInt16LittleEndian(bytes[(Party + 4)..], checked((short)progress.StealCount));
        WriteInt32LittleEndian(bytes[Sound..], progress.Music.Current?.Id ?? -1);
        WriteUInt32LittleEndian(bytes[(World + 19)..], progress.Chocograph);
        WriteSingleLittleEndian(bytes[LegacyTime..], -1);
        WriteDoubleLittleEndian(bytes[Time..], (double)progress.PlayTicks / Ff9Session.FieldTicksPerSecond);
        for (int i = 0; i < SummonAbilities.Length; i++)
        {
            data[Summons + i] = (byte)(progress.SeenSummons.Contains(SummonAbilities[i]) ? 1 : 0);
        }
        WriteCards(bytes, progress, resources);
        WriteInventory(bytes, progress);
        WriteParty(bytes, session);
        return data;
    }

    private static byte[] NewRecord()
    {
        byte[] data = new byte[DataSize + 4];
        "SAVE"u8.CopyTo(data);
        // Stock configuration: active time, battle speed, field messages, camera skip and vibration.
        data[Settings] = 1;
        data[Settings + 8] = 1;
        data[Settings + 1368] = 3;
        data[Settings + 1392] = 1;
        data[Settings + 1424] = 1;
        // Empty ability and card-win lists use signed -1 entries.
        data.AsSpan(Achievements, 221 * 4).Fill(255);
        data.AsSpan(Achievements + (221 + 100 + 6 + 17) * 4, (63 + 300) * 4).Fill(255);
        return data;
    }

    // Older session snapshots retain the use flags only in their original native record.
    internal static HashSet<int> ViewedImportantItems(byte[]? data)
    {
        HashSet<int> viewed = [];
        if (data != null)
        {
            CheckRecord(data);
            for (int id = 0; id < 256; id++)
            {
                if ((data[RareItems + id / 4] & (2 << (id % 4 * 2))) != 0)
                {
                    viewed.Add(id);
                }
            }
        }
        return viewed;
    }

    private static void ReadInventory(ReadOnlySpan<byte> data, GameProgress progress)
    {
        for (int i = 0; i < 256; i++)
        {
            if ((data[RareItems + i / 4] & (1 << (i % 4 * 2))) != 0)
            {
                progress.ImportantItems.Add(i);
            }
            int count = data[Items + i * 2];
            int id = data[Items + i * 2 + 1];
            if (count != 0 && !progress.Inventory.TryAdd(id, count))
            {
                throw new InvalidDataException($"Duplicate FFIX item stack {id}.");
            }
        }
        // A spent item leaves a hole for the next new stack. Native empty cells can share
        // an id, while the runtime's ordered inventory requires unique keys.
        int vacant = 0;
        for (int i = 0; i < progress.Inventory.Count; i++)
        {
            if (data[Items + i * 2] != 0)
            {
                continue;
            }
            int id = data[Items + i * 2 + 1];
            if (id == 255 || progress.Inventory.ContainsKey(id))
            {
                while (vacant < 255 && progress.Inventory.ContainsKey(vacant))
                {
                    vacant++;
                }
                id = vacant;
            }
            if (id >= 255)
            {
                throw new NotSupportedException("The saved FFIX inventory has too many distinct positions.");
            }
            progress.Inventory.Insert(i, id, 0);
        }
    }

    private static void WriteInventory(Span<byte> data, GameProgress progress)
    {
        data.Slice(Items, 256 * 2).Clear();
        int offset = Items;
        foreach ((int id, int count) in progress.Inventory)
        {
            data[offset++] = (byte)count;
            data[offset++] = (byte)id;
        }
        data.Slice(RareItems, 64).Clear();
        foreach (int id in progress.ViewedImportantItems)
        {
            data[RareItems + id / 4] |= (byte)(2 << (id % 4 * 2));
        }
        foreach (int id in progress.ImportantItems)
        {
            data[RareItems + id / 4] |= (byte)(1 << (id % 4 * 2));
        }
    }

    private static void ReadCards(ReadOnlySpan<byte> data, GameProgress progress)
    {
        QuadMistCollection collection = progress.CardCollection;
        collection.Draws = ReadInt16LittleEndian(data[Scores..]);
        collection.Losses = ReadInt16LittleEndian(data[(Scores + 2)..]);
        collection.Wins = ReadInt16LittleEndian(data[(Scores + 4)..]);
        for (int i = 0; i < 100; i++)
        {
            ReadOnlySpan<byte> card = data.Slice(MiniGame + i * CardSize, CardSize);
            if (card[3] == 255)
            {
                continue;
            }
            int type = ReadInt32LittleEndian(card[7..]);
            if ((uint)type > 3 || card[3] >= 100)
            {
                throw new InvalidDataException("Invalid FFIX Tetra Master card.");
            }
            progress.Cards.Add(card[3]);
            collection.Pieces.Add(new QuadMistPiece(card[3], card[1], (byte)type, card[5], card[4], card[0]));
        }
    }

    private static void WriteCards(Span<byte> data, GameProgress progress, Ff9Resources resources)
    {
        QuadMistCollection collection = progress.CardCollection;
        WriteInt16LittleEndian(data[Scores..], checked((short)collection.Draws));
        WriteInt16LittleEndian(data[(Scores + 2)..], checked((short)collection.Losses));
        WriteInt16LittleEndian(data[(Scores + 4)..], checked((short)collection.Wins));
        // Newly awarded cards may still be unrolled. Use a copy so saving never consumes gameplay RNG.
        GameplayRandom random = new() { State = collection.Random.State };
        for (int i = 0; i < 100; i++)
        {
            Span<byte> card = data.Slice(MiniGame + i * CardSize, CardSize);
            if (i >= progress.Cards.Count)
            {
                card[..7].Fill(255);
                WriteInt32LittleEndian(card[7..], 255);
                continue;
            }
            QuadMistPiece piece = i < collection.Pieces.Count ? collection.Pieces[i] : QuadMistPiece.Deal(resources.CardRules, progress.Cards[i], random);
            if (card[3] != piece.Id)
            {
                card[2] = 0;
            }
            card[0] = piece.Arrows;
            card[1] = piece.Attack;
            card[3] = piece.Id;
            card[4] = piece.Magical;
            card[5] = piece.Physical;
            card[6] = 0;
            WriteInt32LittleEndian(card[7..], piece.Type);
        }
    }
}
