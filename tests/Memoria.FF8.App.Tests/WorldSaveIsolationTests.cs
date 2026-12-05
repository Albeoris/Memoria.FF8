using System.Buffers.Binary;
using Memoria.FF7.Events;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldSaveIsolationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "memoria-world-save-isolation-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void FF7_autosaves_keep_the_combined_envelope_and_do_not_appear_in_FF8()
    {
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        byte[] payload = [2, 3, 5, 7];
        Ff7SessionSave original = Ff7Fixture();
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff7, Ff7 = original, Ff8Payload = payload, Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
        ff7.SaveAutoFf7(AutoSaveKind.Location, 1, save);
        ff7.SaveAutoFf7(AutoSaveKind.Interval, 1, save);
        ff7.SaveAutoFf7(AutoSaveKind.Location, 1, save with { Ff7 = original with { Progress = original.Progress with { Gil = 543 } } });

        PlayerSaveMenu menu = new(Store(SessionGame.Ff7));
        menu.Open(PlayerSaveMenuMode.QuickLoad);
        PlayerSaveEntry location = Assert.Single(menu.Entries, entry => PlayerSaveStore.GetAutoSaveKind(entry.Slot) == AutoSaveKind.Location);
        PlayerSaveEntry interval = Assert.Single(menu.Entries, entry => PlayerSaveStore.GetAutoSaveKind(entry.Slot) == AutoSaveKind.Interval);
        Assert.All(menu.Entries, entry => Assert.True(entry.CanLoad));
        Assert.Equal(543u, ff7.LoadFf7(location.Slot).Ff7!.Progress.Gil);
        Assert.Equal(original.Progress.Gil, ff7.LoadFf7(interval.Slot).Ff7!.Progress.Gil);
        Assert.Equal(payload, ff7.LoadFf7(location.Slot).Ff8Payload);
        Assert.Empty(Store(SessionGame.Ff8).ReadRecentEntries());
        Assert.Empty(ff7.ReadQuickEntries());
    }

    [Fact]
    public void Legacy_FF7_slots_remain_readable_and_visible_without_mutating_them_in_FF8()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        ff8.Save(0, new GameSession(new GameState { Scene = SceneKind.Field, X = 8 }));
        string ff8Quick = ff8.GetPath(0);
        byte[] ff8QuickBytes = File.ReadAllBytes(ff8Quick);
        string legacyManual = Path.Combine(directory, "slot-01.json");
        string legacyQuick = Path.Combine(directory, "quick-0000000008.json");
        CombinedSessionSave legacy = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        CombinedSessionCodec.Save(legacyManual, legacy);
        CombinedSessionCodec.Save(legacyQuick, legacy);
        byte[] legacyManualBytes = File.ReadAllBytes(legacyManual);
        byte[] legacyQuickBytes = File.ReadAllBytes(legacyQuick);
        Assert.Equal(legacyManual, ff7.GetPath(1));
        Assert.Equal(legacyQuick, ff7.GetPath(-8));
        Assert.Equal(legacyQuick, ff7.GetPath(0));
        Assert.True(ff7.ContainsPath(legacyManual));
        Assert.True(ff7.ContainsPath(legacyQuick));
        Assert.Equal(240u, ff7.LoadFf7(1).Ff7!.Progress.Gil);
        Assert.Equal(240u, ff7.LoadFf7(-8).Ff7!.Progress.Gil);
        Assert.True(Assert.Single(ff7.ReadEntries(false), entry => entry.Slot == 1).CanLoad);
        Assert.False(Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 1).CanLoad);
        Assert.Equal(0, Assert.Single(ff8.ReadQuickEntries()).Slot);
        Assert.Equal(ff8Quick, ff8.GetPath(0));
        Assert.Equal(legacyManualBytes, File.ReadAllBytes(legacyManual));
        Assert.Equal(legacyQuickBytes, File.ReadAllBytes(legacyQuick));
        Assert.False(Directory.Exists(Path.Combine(directory, "ff7")));
        CombinedSessionSave newer = legacy with { Ff7 = legacy.Ff7! with { Progress = legacy.Ff7!.Progress with { Gil = 999 } } };
        ff7.SaveFf7(1, newer);
        Assert.Equal(Path.Combine(directory, "ff7", "slot-01.json"), ff7.GetPath(1));
        Assert.Equal(999u, ff7.LoadFf7(1).Ff7!.Progress.Gil);
        Assert.Equal(legacyManualBytes, File.ReadAllBytes(legacyManual));
        ff7.SetQuickSaveCount(1);
        ff7.SaveFf7(0, newer);
        Assert.Single(ff7.ReadQuickEntries());
        Assert.Equal(Path.Combine(directory, "ff7", "quick-0000000009.json"), ff7.GetPath(0));
        Assert.Equal(999u, ff7.LoadFf7(0).Ff7!.Progress.Gil);
        Assert.Equal(ff8QuickBytes, File.ReadAllBytes(ff8Quick));
        Assert.Equal(8, ff8.Load(0).X);
        Assert.Single(ff8.ReadQuickEntries());
        Assert.Equal(legacyManualBytes, File.ReadAllBytes(legacyManual));
    }

    [Fact]
    public void Duplicate_legacy_quick_sequence_selects_the_current_FF7_file_once()
    {
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        CombinedSessionSave legacy = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        CombinedSessionSave current = legacy with { Ff7 = legacy.Ff7! with { Progress = legacy.Ff7!.Progress with { Gil = 999 } } };
        string legacyPath = Path.Combine(directory, "quick-0000000001.json");
        string currentPath = Path.Combine(directory, "ff7", "quick-0000000001.json");
        CombinedSessionCodec.Save(legacyPath, legacy);
        CombinedSessionCodec.Save(currentPath, current);
        File.SetLastWriteTimeUtc(legacyPath, DateTime.UtcNow.AddMinutes(1));
        Assert.Single(ff7.ReadQuickEntries());
        Assert.Equal(currentPath, ff7.GetPath(0));
        Assert.Equal(currentPath, ff7.GetPath(-1));
        Assert.Equal(999u, ff7.LoadFf7(0).Ff7!.Progress.Gil);
        Assert.Equal(999u, ff7.LoadFf7(-1).Ff7!.Progress.Gil);
    }

    [Fact]
    public void Saving_FF8_overwrites_selected_FF7_manual_slot_and_preserves_unselected_quick_files()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        CombinedSessionSave legacy = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        string manual = Path.Combine(directory, "slot-01.json");
        string quick = Path.Combine(directory, "quick-0000000001.json");
        CombinedSessionCodec.Save(manual, legacy);
        CombinedSessionCodec.Save(quick, legacy);
        byte[] quickBytes = File.ReadAllBytes(quick);
        GameSession session = new(new GameState { Scene = SceneKind.Field, X = 8 });
        PlayerSaveEntry entry = Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 1);
        Assert.Equal(SessionGame.Ff7, entry.ActiveGame);
        Assert.Contains("FFVII", entry.Details);
        Assert.Contains("md1stin", entry.Details);
        Assert.Contains("Cloud", entry.Details);
        Assert.NotNull(entry.SavedAt);
        Assert.Equal("01:01:01", entry.PlayTimeText);
        Assert.False(entry.CanLoad);
        PlayerSaveMenu menu = new(ff8);
        menu.Open(PlayerSaveMenuMode.Save);
        menu.SelectSlot(1);
        menu.RequestConfirm();
        menu.Update(default, slot => ff8.Save(slot, session), _ => Assert.Fail("Unexpected load."));
        Assert.True(menu.ConfirmOverwrite);
        Assert.Equal(SessionGame.Ff7, CrossoverSaveAdapter.ReadEnvelope(manual)!.ActiveGame);
        menu.RequestConfirm();
        menu.Update(default, slot => ff8.Save(slot, session), _ => Assert.Fail("Unexpected load."));
        Assert.False(menu.IsOpen);
        Assert.Equal(8, ff8.Load(1).X);
        Assert.Equal(SessionGame.Ff8, Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 1).ActiveGame);
        ff8.Save(0, session);
        Assert.Equal(Path.Combine(directory, "quick-0000000002.json"), ff8.GetPath(0));
        Assert.Equal(quickBytes, File.ReadAllBytes(quick));
    }

    [Fact]
    public void Saving_FF7_overwrites_an_FF8_file_in_its_selected_manual_slot()
    {
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        string path = ff7.GetPath(1);
        new GameSession(new GameState { Scene = SceneKind.Field, FieldName = "ff8" }).Save(path, compact: true);
        PlayerSaveEntry entry = Assert.Single(ff7.ReadEntries(false), entry => entry.Slot == 1);
        Assert.Equal(SessionGame.Ff8, entry.ActiveGame);
        Assert.Contains("FFVIII", entry.Details);
        Assert.NotNull(entry.SavedAt);
        Assert.False(entry.CanLoad);
        CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        ff7.SaveFf7(1, saved);
        Assert.Equal("md1stin", ff7.LoadFf7(1).Ff7!.FieldName);
        Assert.Equal(SessionGame.Ff7, Assert.Single(ff7.ReadEntries(false), entry => entry.Slot == 1).ActiveGame);
    }

    [Fact]
    public void FF8_copy_overwrites_an_FF7_destination_and_refreshes_its_summary()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        ff8.Save(1, new GameSession(new GameState { Scene = SceneKind.Field, X = 42 }));
        CombinedSessionCodec.Save(ff8.GetPath(2), new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() });
        Assert.Equal(SessionGame.Ff7, Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 2).ActiveGame);
        ff8.Transfer(1, 2);
        Assert.Equal(42, ff8.Load(2).X);
        Assert.Equal(SessionGame.Ff8, Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 2).ActiveGame);
    }

    [Fact]
    public void Equal_manual_and_quick_slot_numbers_preserve_each_world_independently()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        GameSession native = new(new GameState { Scene = SceneKind.Field, FieldName = "ff8", X = 17 });
        CombinedSessionSave guest = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        ff8.Save(1, native);
        ff8.Save(0, native);
        byte[] ff8Manual = File.ReadAllBytes(ff8.GetPath(1));
        byte[] ff8Quick = File.ReadAllBytes(ff8.GetPath(0));
        ff7.SaveFf7(1, guest);
        ff7.SaveFf7(0, guest);
        Assert.NotEqual(ff8.GetPath(1), ff7.GetPath(1));
        Assert.NotEqual(ff8.GetPath(0), ff7.GetPath(0));
        Assert.Equal(ff8Manual, File.ReadAllBytes(ff8.GetPath(1)));
        Assert.Equal(ff8Quick, File.ReadAllBytes(ff8.GetPath(0)));
        Assert.Equal(17, ff8.Load(1).X);
        Assert.Equal(17, ff8.Load(0).X);
        Assert.Equal("md1stin", ff7.LoadFf7(1).Ff7!.FieldName);
        Assert.Equal(240u, ff7.LoadFf7(0).Ff7!.Progress.Gil);
        Assert.Single(ff8.ReadQuickEntries());
        Assert.Single(ff7.ReadQuickEntries());
    }

    [Fact]
    public void Quick_save_retention_and_cleanup_never_remove_the_other_world()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        GameSession native = new(new GameState { Scene = SceneKind.Field, X = 1 });
        CombinedSessionSave guest = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
        ff8.SetQuickSaveCount(3);
        ff7.SetQuickSaveCount(1);
        for (int index = 0; index < 3; index++)
        {
            ff8.Save(0, native);
            ff7.SaveFf7(0, guest);
        }
        Assert.Equal(3, ff8.ReadQuickEntries().Count);
        Assert.Single(ff7.ReadQuickEntries());
        byte[] retained = File.ReadAllBytes(ff7.GetPath(0));
        Assert.Equal(2, ff8.PreviewQuickSaveCount(1));
        ff8.CommitQuickSaveCount(1, 2, () => { });
        Assert.Single(ff8.ReadQuickEntries());
        Assert.Single(ff7.ReadQuickEntries());
        Assert.Equal(retained, File.ReadAllBytes(ff7.GetPath(0)));
    }

    [Fact]
    public void Native_bank_copy_preserves_source_and_every_other_destination_slot()
    {
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        string original = Path.Combine(directory, "native");
        Directory.CreateDirectory(original);
        ff7.SetOriginalDirectory(original);
        Ff7NativeSaveSlot source = NativeSlot(10);
        Ff7NativeSaveSlot neighbor = NativeSlot(20);
        Ff7NativeSaveBank first = Ff7NativeSaveBank.Create().WithSlot(0, source).WithSlot(1, neighbor);
        Ff7NativeSaveBank second = Ff7NativeSaveBank.Create().WithSlot(0, neighbor).WithSlot(14, neighbor);
        File.WriteAllBytes(ff7.GetPath(101), first.Encode());
        File.WriteAllBytes(ff7.GetPath(116), second.Encode());
        ff7.TransferFf7(101, 117);
        Assert.Equal(first.Encode(), File.ReadAllBytes(ff7.GetPath(101)));
        Ff7NativeSaveBank result = Ff7NativeSaveBank.Decode(File.ReadAllBytes(ff7.GetPath(116)));
        for (int slot = 0; slot < Ff7NativeSaveBank.SlotCount; slot++)
        {
            Assert.Equal(slot == 1 ? source.Encode() : second.GetSlot(slot).Encode(), result.GetSlot(slot).Encode());
        }
        ff7.TransferFf7(101, 103);
        Ff7NativeSaveBank sameBank = Ff7NativeSaveBank.Decode(File.ReadAllBytes(ff7.GetPath(101)));
        Assert.Equal(source.Encode(), sameBank.GetSlot(0).Encode());
        Assert.Equal(neighbor.Encode(), sameBank.GetSlot(1).Encode());
        Assert.Equal(source.Encode(), sameBank.GetSlot(2).Encode());
    }

    [Fact]
    public void Managed_FF7_banks_can_create_a_native_bank_in_the_save_directory()
    {
        PlayerSaveStore store = Store(SessionGame.Ff7);
        Assert.False(Directory.Exists(directory));
        store.OpenManagedOriginalDirectory();
        Assert.Equal(Path.Combine(directory, "ff7", "original"), store.OriginalDirectory);
        Ff7NativeSaveSlot source = NativeSlot(10);
        File.WriteAllBytes(store.GetPath(101), Ff7NativeSaveBank.Create().WithSlot(0, source).Encode());

        store.TransferFf7(101, 116);

        Ff7NativeSaveBank target = Ff7NativeSaveBank.Decode(File.ReadAllBytes(store.GetPath(116)));
        Assert.Equal(source.Encode(), target.GetSlot(0).Encode());
        Assert.True(target.GetSlot(1).IsEmpty);
    }

    [Theory]
    [InlineData(false, "classic")]
    [InlineData(true, "remastered")]
    public void Managed_FF8_banks_copy_original_slots_without_a_storefront_profile(bool remastered, string edition)
    {
        string game = Directory.CreateDirectory(Path.Combine(directory, "game")).FullName;
        foreach (string marker in remastered ? new[] { "main.zzz", "other.zzz", "FFVIII_EN.exe.dat" } : ["FF8_EN.exe"])
        {
            File.WriteAllText(Path.Combine(game, marker), "");
        }
        string saves = Path.Combine(directory, "saves");
        PlayerSaveStore store = new(Path.Combine(directory, "checkpoint.ffsave"), saves, loadOriginal: _ => new GameState { Scene = SceneKind.Field }, discoverOriginalSaves: false, gameDirectory: game);
        Assert.False(Directory.Exists(saves));
        store.OpenManagedOriginalDirectory();
        Assert.Equal(Path.Combine(saves, "ff8-original", edition), store.OriginalDirectory);
        byte[] block = new byte[NativePcSaveData.BlockSize];
        "SC"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(NativePcSaveData.SaveMapOffset + 2), 0x08FF);
        byte[] nativeSave = NativePcSaveCodec.Encode(new NativePcSaveData(block));
        File.WriteAllBytes(store.GetPath(101), nativeSave);

        store.Transfer(101, 131);

        Assert.Equal(nativeSave, File.ReadAllBytes(store.GetPath(131)));
        Assert.False(File.Exists(Path.Combine(store.OriginalDirectory!, OriginalSaveMetadata.FileName)));
        Assert.Empty(Directory.GetFiles(game, "*.ff8"));
    }

    [Fact]
    public void Switching_menu_store_closes_transient_operations_and_does_not_reuse_another_world_cursor()
    {
        PlayerSaveStore ff8 = Store(SessionGame.Ff8);
        PlayerSaveStore ff7 = Store(SessionGame.Ff7);
        PlayerSaveMenu menu = new(ff8);
        menu.Open(PlayerSaveMenuMode.Save);
        menu.SelectSlot(73);
        menu.SetStore(ff7);
        Assert.False(menu.IsOpen);
        menu.Open(PlayerSaveMenuMode.Save);
        Assert.Equal(0, menu.Bank);
        Assert.Equal(1, menu.SelectedSlot);
        menu.SelectSlot(25);
        menu.SetStore(ff8);
        menu.Open(PlayerSaveMenuMode.Save);
        Assert.Equal(1, menu.SelectedSlot);
        Assert.False(menu.IsTransferring);
        Assert.False(menu.ConfirmOverwrite);
    }

    private PlayerSaveStore Store(SessionGame game)
    {
        return new(Path.Combine(directory, "checkpoint.ffsave"), directory, discoverOriginalSaves: false, game: game);
    }

    private static Ff7NativeSaveSlot NativeSlot(byte marker)
    {
        byte[] data = new byte[Ff7NativeSaveSlot.Size];
        data[4] = marker;
        BinaryPrimitives.WriteUInt16LittleEndian(data, Ff7NativeSaveSlot.ComputeChecksum(data));
        return Ff7NativeSaveSlot.Decode(data);
    }

    private static Ff7SessionSave Ff7Fixture()
    {
        FieldMachine machine = new(new FieldProgram([0, 0x5F, 0x12, 1], [new ushort[32]]));
        machine.Initialize();
        return new()
        {
            ResourceProfile = "fixture",
            Language = "en",
            FieldName = "md1stin",
            Progress = new()
            {
                InitialKernelData = [1],
                Characters = [new(0, "Cloud", 6, 100, 314, 54, new byte[132])],
                Party = [0, 255, 255],
                Inventory = [new(0, 2)],
                Materia = [],
                Clock = new(3661),
                Gil = 240
            },
            Vm = machine.Capture(),
            Process = new()
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
