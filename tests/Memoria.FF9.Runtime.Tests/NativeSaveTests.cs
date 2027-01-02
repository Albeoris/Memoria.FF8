using System.Text;
using Memoria.FF9.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF9.Runtime.Tests;

internal static class NativeSaveTests
{
    internal static void Run(string? root)
    {
        TestLayout();
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("FFIX save layout checks passed. Installed player checks skipped.");
            return;
        }
        using Ff9Resources resources = new(root);
        TestBank(resources);
        TestPlayTime(resources);
        TestWorld(resources);
        Console.WriteLine("FFIX native save layout, Steam bank and map entry checks passed.");
    }

    private static void TestLayout()
    {
        Require(Ff9NativeSaveBank.FileSize == 2937152 && Ff9NativeSaveBank.SlotCount == 10 && Ff9NativeSaveBank.SaveCount == 15, "bank dimensions");
        Reject<InvalidDataException>(() => Ff9NativeSaveBank.Decode(string.Empty, [0]));
        byte[] header = new byte[288];
        "SAVE"u8.CopyTo(header);
        WriteSingleLittleEndian(header.AsSpan(4), 1);
        WriteInt32LittleEndian(header.AsSpan(8), 17966);
        Ff9NativeSaveBank.ValidateHeader(header);
        header[12] = 10;
        Reject<InvalidDataException>(() => Ff9NativeSaveBank.ValidateHeader(header));
        header[12] = 0;
        header[8]++;
        Reject<NotSupportedException>(() => Ff9NativeSaveBank.ValidateHeader(header));

        byte[] preview = new byte[965];
        "NONE"u8.CopyTo(preview);
        Require(Ff9NativeSaveBank.ReadPreview(preview) == null, "empty preview");
        "PREV"u8.CopyTo(preview);
        preview[4] = 1;
        WriteInt64LittleEndian(preview.AsSpan(5), 73903);
        WriteUInt64LittleEndian(preview.AsSpan(13), 2910);
        Encoding.UTF8.GetBytes("リンドブルム", preview.AsSpan(29));
        WriteInt32LittleEndian(preview.AsSpan(157), -1);
        WriteInt32LittleEndian(preview.AsSpan(293), 2);
        WriteInt32LittleEndian(preview.AsSpan(297), 19);
        Encoding.UTF8.GetBytes("ビビ", preview.AsSpan(301));
        WriteDoubleLittleEndian(preview.AsSpan(701), 15123456.25);
        Require(Ff9NativeSaveBank.ReadPreview(preview) == new Ff9NativeSavePreview("ビビ", 19, 73903, 2910, "リンドブルム", 15123456.25), "UTF-8 preview with a vacant leader slot");
        Reject<InvalidDataException>(() => Ff9NativeSaveBank.ReadPreview(preview.AsSpan(1)));
        WriteDoubleLittleEndian(preview.AsSpan(701), double.NaN);
        Reject<InvalidDataException>(() => Ff9NativeSaveBank.ReadPreview(preview));

        byte[] record = new byte[17970];
        "SAVE"u8.CopyTo(record);
        WriteDoubleLittleEndian(record.AsSpan(14386), 12.5);
        Require(Ff9NativeSave.ReadPlayTicks(record) == 0, "zero is a valid original play time");
        WriteSingleLittleEndian(record.AsSpan(9459), -1);
        Require(Ff9NativeSave.ReadPlayTicks(record) == 375, "a negative time selects the double-precision extension");
        WriteDoubleLittleEndian(record.AsSpan(14386), (double)long.MaxValue / Ff9Session.FieldTicksPerSecond);
        Reject<InvalidDataException>(() => Ff9NativeSave.ReadPlayTicks(record));
        byte[] globals = new byte[2048];
        globals[0] = 32;
        globals[^1] = 97;
        Encoding.ASCII.GetBytes(Convert.ToBase64String(globals), record.AsSpan(23));
        Require(Ff9NativeSave.ReadGlobals(record).AsSpan().SequenceEqual(globals), "event variables survive fixed-size string padding");
        record[23] = 0;
        Reject<InvalidDataException>(() => Ff9NativeSave.ReadGlobals(record));
    }

    private static void TestBank(Ff9Resources resources)
    {
        Ff9NativeSaveBank empty = Ff9NativeSaveBank.Create(resources.RootDirectory);
        Require(empty.LatestSlot == -1 && empty.LatestSave == -1 && empty.GetPreview(9, 14) == null, "empty native bank");
        Reject<ArgumentOutOfRangeException>(() => empty.GetPreview(0, 15));
        Reject<InvalidDataException>(() => empty.Restore(resources, 9, 14));
        Ff9Session game = Ff9Session.NewGame(resources);
        GameProgress progress = game.Progress;
        game.Machine.Globals[^1] = 218;
        progress.Names[0] = "Łukasz";
        progress.Gil = 123456;
        progress.Ticks = 32145;
        progress.BattleTicks = 17;
        progress.TimerTicks = 112;
        progress.TimerRunning = true;
        progress.TimerVisible = true;
        progress.Steps = 23;
        progress.StealCount = 46;
        progress.DragonCount = 52;
        progress.EscapeCount = 7;
        progress.FrogCount = 3;
        progress.SeenSummons.UnionWith([49, 64, 67, 71]);
        progress.Chocograph = 6;
        progress.Music = new FieldMusicState(new FieldTrack(17), null);
        progress.Inventory.Clear();
        progress.Inventory.Add(236, 5);
        progress.Inventory.Add(0, 0);
        progress.Inventory.Add(231, 2);
        progress.ImportantItems.UnionWith([1, 23, 255]);
        progress.Party.Slots = [0, -1, 2, 1];
        game.Machine.BindParty(progress.Party.Slots);
        progress.Party.Members[0].Hp--;
        progress.Party.Members[0].AbilityPoints[0] = 4;
        progress.Party.Members[0].CapacityGrowth = 29;
        progress.Party.Members[0].VictoryPose = 0;
        progress.CardCollection.Wins = 6;
        progress.CardCollection.Draws = 9;
        progress.Cards.Add(23);
        progress.CardCollection.Materialize(progress.Cards, resources.CardRules);
        progress.Cards.Add(1);
        byte[] initial = game.Capture();
        byte[] original = empty.Encode();
        Ff9NativeSaveBank saved = empty.WithSave(9, 14, game);
        byte[] encoded = saved.Encode();
        Require(initial.AsSpan().SequenceEqual(game.Capture()), "writing to a native bank does not change RNG, actors or unrolled cards");
        Require(empty.GetPreview(9, 14) == null && original.AsSpan(320, 149 * 1024).SequenceEqual(encoded.AsSpan(320, 149 * 1024)), "unselected previews untouched");
        Require(original.AsSpan(153920, 150 * 18432).SequenceEqual(encoded.AsSpan(153920, 150 * 18432)), "autosave and all other data blocks untouched");
        Ff9NativeSaveBank bank = Ff9NativeSaveBank.Decode(resources.RootDirectory, encoded);
        Require(bank.LatestSlot == 9 && bank.LatestSave == 14 && bank.GetPreview(9, 14) is { Name: "Łukasz", Level: 1, Gil: 123456, ElapsedSeconds: 1072 }, "last slot and preview");
        Ff9Session loaded = bank.Restore(resources, 9, 14);
        GameProgress restored = loaded.Progress;
        Require(loaded.Field.Id == game.Field.Id && loaded.State.Frame == 0 && loaded.Machine.Globals.AsSpan().SequenceEqual(game.Machine.Globals), "native map and event globals");
        Require(restored.PlayTicks == progress.PlayTicks && restored.TimerTicks == 112 && restored.TimerRunning && restored.TimerVisible && restored.Music.Current?.Id == 17, "play duration, countdown and music");
        Require(restored.Gil == 123456 && restored.Steps == 23 && restored.StealCount == 46 && restored.DragonCount == 52 && restored.EscapeCount == 7 && restored.FrogCount == 3 && restored.Chocograph == 6, "gameplay counters");
        Require(restored.SeenSummons.SetEquals(progress.SeenSummons) && restored.Inventory.SequenceEqual(progress.Inventory) && restored.ImportantItems.SetEquals(progress.ImportantItems), "summons and inventory");
        Require(restored.Party.Slots.SequenceEqual(progress.Party.Slots) && restored.Names[0] == "Łukasz" && restored.Party.Members[0].Hp == progress.Party.Members[0].Hp && restored.Party.Members[0].AbilityPoints[0] == 4 &&
            restored.Party.Members[0].CapacityGrowth == 29 && restored.Party.Members[0].VictoryPose == 0 && restored.Party.Members[0].Equipment.SequenceEqual(progress.Party.Members[0].Equipment), "party and ability progress");
        Require(restored.Cards.SequenceEqual(progress.Cards) && restored.CardCollection.Pieces.Count == 2 && restored.CardCollection.Pieces[0] == progress.CardCollection.Pieces[0] &&
            restored.CardCollection.Wins == 6 && restored.CardCollection.Draws == 9, "card stats and scores");

        byte[] source = restored.NativeSaveData!;
        Require(source.Length == 17970 && ReadInt32LittleEndian(source.AsSpan(5235)) == 123456 && source[5751 + 185] == 4 && source[5751 + 47] == 0, "PC common and player offsets");
        Require(ReadUInt32LittleEndian(source.AsSpan(15922)) == 0 && source[15926] == 1 && source[15933] == 1 && source[15934] == 1 && source[15940] == 1, "PC summon flags follow the abnormal status word in key order");
        source[^1] = 119;
        Ff9Session continued = Ff9Session.Restore(resources, loaded.Capture());
        continued.Progress.AddItem(88, 1);
        Require(continued.Progress.Inventory.GetAt(1).Key == 88 && Ff9NativeSave.Capture(continued)[^1] == 119, "vacancy reuse and preservation of native-only data across a standalone save");
        source[11] = 2;
        Reject<NotSupportedException>(() => Ff9NativeSave.Restore(resources, source, false));
        source[11] = 1;
        source[5751 + 46] = 3;
        Reject<InvalidDataException>(() => Ff9NativeSave.Restore(resources, source, false));
        continued.Tick();
        Require(continued.State.Frame == 1 && continued.Progress.TimerTicks == 111 && continued.Progress.ItemCount(88) == 1, "first field event tick after load");
    }

    private static void TestPlayTime(Ff9Resources resources)
    {
        byte[] record = Ff9NativeSave.Capture(Ff9Session.NewGame(resources));
        WriteSingleLittleEndian(record.AsSpan(9459), 61.5f);
        WriteDoubleLittleEndian(record.AsSpan(14386), 99);
        Ff9Session loaded = Ff9NativeSave.Restore(resources, record, false);
        Require(loaded.Progress.PlayTicks == 1845 && loaded.Progress.PlaySeconds == 61, "the original play time takes priority over the extension");
        loaded.Tick();
        byte[] saved = Ff9NativeSave.Capture(loaded);
        Require(ReadSingleLittleEndian(saved.AsSpan(9459)) == -1 && ReadSingleLittleEndian(record.AsSpan(9459)) == 61.5f, "a new save retires the original play time without altering the source");
        Require(Ff9NativeSave.Restore(resources, saved, false).Progress.PlayTicks == 1846, "the elapsed tick survives a second native load");
    }

    private static void TestWorld(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        byte[] globals = game.Machine.Globals;
        WriteUInt16LittleEndian(globals, 2540);
        globals[92] = 4;
        globals[100] = 1;
        WriteInt32LittleEndian(globals.AsSpan(64), 311341);
        WriteInt16LittleEndian(globals.AsSpan(67), -864);
        WriteInt32LittleEndian(globals.AsSpan(69), -191812);
        globals[72] = 28;
        game.ChangeField(9002);
        byte[] data = Ff9NativeSave.Capture(game);
        WriteSingleLittleEndian(data.AsSpan(9467), -90);
        WriteInt16LittleEndian(data.AsSpan(9479), 1024);
        WriteInt32LittleEndian(data.AsSpan(9482), 256);
        Ff9Session restored = Ff9NativeSave.Restore(resources, data, false);
        Require(restored.Field.Id == 9002 && restored.World != null && WorldEntry.FromGlobals(restored.Machine.Globals) == WorldEntry.FromGlobals(globals), "world map entry");
        Require(restored.Progress.World is { CameraYaw: 3072, CameraRaise: 4096 }, "world entry restores a signed camera angle and completes an upward tilt");
        for (int i = 0; i < 20 && !restored.State.UserControl; i++)
        {
            restored.Tick();
        }
        Require(restored.State.UserControl && restored.WorldPosition != null, "world script granted control after native load");
        FieldActor player = restored.State.Actors[restored.Machine.ControlId];
        float x = player.Position.X;
        for (int i = 0; i < 12 && player.Position.X == x; i++)
        {
            restored.Tick(new FieldInput(0, 0, 1));
        }
        Require(player.Position.X > x, "the first forward input follows the loaded camera");
        WorldState world = restored.Progress.World!;
        world.CameraYaw = 1024;
        world.CameraRaise = 4096;
        world.AdvanceCameraTilt(12);
        Ff9Session pending = Ff9NativeSave.Restore(resources, Ff9NativeSave.Capture(restored), false);
        Require(pending.Progress.World is { CameraRaise: 4096, CameraDescentPending: true }, "a scheduled descent is distinct from a moving camera");
        world.AdvanceCameraTilt(12);
        world.CameraRaise = 768;
        byte[] saved = Ff9NativeSave.Capture(restored);
        Require(ReadSingleLittleEndian(saved.AsSpan(9467)) == 90 && ReadInt16LittleEndian(saved.AsSpan(9479)) == 768 &&
            saved[9481] == 1 && ReadInt32LittleEndian(saved.AsSpan(9482)) == -128, "the current world camera replaces imported camera fields");
        Require(Ff9NativeSave.Restore(resources, saved, false).Progress.World is { CameraYaw: 1024, CameraRaise: 0 }, "native entry completes a downward tilt");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"FFIX native save check failed for {description}.");
        }
    }
}
