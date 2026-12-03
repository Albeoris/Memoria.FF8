using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7AutoPlayFieldRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HealthyPartyPollsWithoutAllocatingOrRebuildingGuestViews(bool includeGuests)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave saved = original.Capture();
        int[] party = [9, 1, 2];
        byte[] variables = saved.Vm.PersistentVariables.ToArray();
        variables[0x109] = 9;
        variables[0x10A] = 1;
        variables[0x10B] = 2;
        Ff7CharacterState[] characters = saved.Progress.Characters.Select(character =>
        {
            byte[] record = character.NativeRecord.ToArray();
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), 300);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), 400);
            return character with { HitPoints = 300, NativeRecord = record };
        }).ToArray();
        Ff7Progress progress = saved.Progress with { Party = party, Characters = characters };
        using Ff7Session session = Ff7Session.Restore(installation, saved with { Progress = progress, Vm = saved.Vm with { PersistentVariables = variables }, Process = saved.Process with { MenuDisabled = false, PlayerLocked = false } });
        Assert.True(session.CanUsePlayerMenu);
        CountingGuests? guests = includeGuests ? new() : null;
        session.GuestFieldVitals = guests;
        for (int warm = 0; warm < 4096; warm++)
        {
            Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        }

        const int count = 1024;
        int readsBefore = guests?.ReadCount ?? 0;
        Ff7Progress before = session.Progress;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        bool changed = false;
        for (int poll = 0; poll < count; poll++)
        {
            changed |= Ff7Scene.TryApplyAutoPlayFieldRecovery(session);
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.False(changed);
        Assert.Same(before, session.Progress);
        Assert.Equal(0, allocated);
        if (guests is not null)
        {
            Assert.Equal(count, guests.ReadCount - readsBefore);
        }
    }

    [Fact]
    public void KnockedOutYoungCloudCanBrowseLifeButCannotSpendItOnHimself()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave saved = original.Capture();
        int[] party = [9, 255, 255];
        byte[] variables = saved.Vm.PersistentVariables.ToArray();
        variables[0x109] = 9;
        variables[0x10A] = 255;
        variables[0x10B] = 255;
        Ff7CharacterState young = saved.Progress.Characters.Single(character => character.Id == 6);
        byte[] record = young.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 55);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), 100);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), 400);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(58), 100);
        Ff7Progress progress = saved.Progress with { Party = party, Inventory = [], Characters = saved.Progress.Characters.Select(character => character.Id == young.Id ? young with { HitPoints = 0, MagicPoints = 100, NativeRecord = record } : character).ToArray() };
        using Ff7Session session = Ff7Session.Restore(installation, saved with { Progress = progress, Vm = saved.Vm with { PersistentVariables = variables }, Process = saved.Process with { MenuDisabled = false, PlayerLocked = false } });
        Assert.True(session.CanUsePlayerMenu, $"Field menu unavailable on {saved.FieldName} with command {session.Host.Process.GlobalCommand}.");
        Assert.Contains(session.ReadFieldMagic(9), spell => spell.AttackId == 7);
        Assert.False(session.ReadFieldMagicOptions(9).Single(option => option.Spell.AttackId == 7).CanTarget(9));
        Assert.False(session.CanCastFieldMagic(9, 7, 9));
        Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        Ff7CharacterState knockedOut = Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 9)!;
        Assert.Equal(0, knockedOut.HitPoints);
        Assert.Equal(100, knockedOut.MagicPoints);
        Assert.Equal(saved.Progress.Characters.Single(character => character.Id == 0).HitPoints, session.Progress.Characters.Single(character => character.Id == 0).HitPoints);
    }

    [Fact]
    public void OriginalExhaustedPartyUsesNativePhsWhenRevivalIsUnavailable()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_AUTOPLAY_PARTY_RESERVE_SAVE");
        Assert.SkipUnless(ff7 is not null && ff8 is not null && path is not null, "Select original resources and an external party-reserve continuation.");
        byte[] bytes = File.ReadAllBytes(path!);
        using MemoryStream input = new(bytes, writable: false);
        CombinedSessionSave source = CombinedSessionCodec.Read(input);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session session = Ff7Session.Restore(installation, source.Ff7!);
        using GameAssets assets = new(ff8!);
        CrossoverSuspendedGuestState owner = new(source);
        CrossoverGuestFieldVitals guests = new(owner, source.GetMixedCombatBindings(), assets.ReadNewGameCharacterVitals);
        session.GuestFieldVitals = guests;
        Ff7SessionSave before = session.Capture();
        int[] knockedOut = before.Progress.Party.Where(id => !guests.StoryCharacters.Contains(id) && before.Progress.Characters.Single(character => character.Id == id).HitPoints == 0).ToArray();
        Assert.Equal(2, knockedOut.Length);
        Assert.True(session.CanUseMenuPhs);
        Assert.True(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        Assert.True(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        Assert.All(knockedOut, id => Assert.DoesNotContain(id, session.Progress.Party));
        Assert.All(knockedOut, id => Assert.Equal(0, session.Progress.Characters.Single(character => character.Id == id).HitPoints));
        Assert.All(guests.StoryCharacters, id => Assert.Contains(id, session.Progress.Party));
        Assert.Equal(before.Progress.Inventory, session.Progress.Inventory);
        Assert.Equal(before.Progress.Gil, session.Progress.Gil);
        Assert.Equal(before.Progress.CompletedBattles, session.Progress.CompletedBattles);
        Assert.Equal(before.Progress.LockedCharacters, session.Progress.LockedCharacters);
        Assert.Equal(before.Progress.AvailableCharacters, session.Progress.AvailableCharacters);
        var afterVm = session.Capture().Vm;
        for (int offset = 0; offset < before.Vm.PersistentVariables.Length; offset++)
        {
            if (offset is not (0x109 or 0x10A or 0x10B or 122))
            {
                Assert.Equal(before.Vm.PersistentVariables[offset], afterVm.PersistentVariables[offset]);
            }
        }
        Assert.Equal(JsonSerializer.Serialize(before.Vm), JsonSerializer.Serialize(afterVm with { PersistentVariables = before.Vm.PersistentVariables }));
        Assert.All(guests.StoryCharacters, id => Assert.Equal(before.Progress.Characters.Single(character => character.Id == id), session.Progress.Characters.Single(character => character.Id == id)));
        using Ff7Session cold = Ff7Session.Restore(installation, session.Capture());
        cold.GuestFieldVitals = guests;
        Assert.Equal(session.Progress.Party, cold.Progress.Party);
        Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(cold));
        Assert.Equal(0, owner.Revision);
        Assert.Equal(bytes, File.ReadAllBytes(path!));
    }

    [Fact]
    public void OriginalPartyRecoversThroughNativeMenuCommandsBeforeWalking()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_AUTOPLAY_FIELD_RECOVERY_SAVE");
        Assert.SkipUnless(ff7 is not null && ff8 is not null && path is not null, "Select original resources and an external field-recovery continuation.");
        byte[] bytes = File.ReadAllBytes(path!);
        using MemoryStream input = new(bytes, writable: false);
        CombinedSessionSave source = CombinedSessionCodec.Read(input);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session session = Ff7Session.Restore(installation, source.Ff7!);
        using GameAssets assets = new(ff8!);
        CrossoverSuspendedGuestState owner = new(source);
        CrossoverGuestFieldVitals guests = new(owner, source.GetMixedCombatBindings(), assets.ReadNewGameCharacterVitals);
        session.GuestFieldVitals = guests;
        Ff7SessionSave before = session.Capture();
        int[] knockedOut = before.Progress.Party.Where(id => id is >= 0 and <= 8 && !guests.StoryCharacters.Contains(id) && before.Progress.Characters.Single(character => character.Id == id).HitPoints == 0).ToArray();
        Assert.NotEmpty(knockedOut);
        int commands = 0;
        while (commands < 32 && Ff7Scene.TryApplyAutoPlayFieldRecovery(session))
        {
            commands++;
        }
        Assert.InRange(commands, 1, 31);
        Assert.All(knockedOut, id => Assert.True(session.Progress.Characters.Single(character => character.Id == id).HitPoints > 0));
        Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(session));
        Assert.Equal(JsonSerializer.Serialize(before.Vm), JsonSerializer.Serialize(session.Capture().Vm));
        Assert.Equal(before.Progress.Gil, session.Progress.Gil);
        Assert.Equal(before.Progress.CompletedBattles, session.Progress.CompletedBattles);
        Assert.Equal(before.Progress.Inventory.Where(slot => slot.ItemId == 7).Sum(slot => slot.Quantity) - knockedOut.Length, session.Progress.Inventory.Where(slot => slot.ItemId == 7).Sum(slot => slot.Quantity));
        Assert.All(guests.StoryCharacters, id => Assert.Equal(before.Progress.Characters.Single(character => character.Id == id), session.Progress.Characters.Single(character => character.Id == id)));
        using MemoryStream snapshot = new();
        CombinedSessionCodec.Write(snapshot, source with { Ff7 = session.Capture() });
        snapshot.Position = 0;
        using Ff7Session cold = Ff7Session.Restore(installation, CombinedSessionCodec.Read(snapshot).Ff7!);
        cold.GuestFieldVitals = guests;
        Assert.Equal(JsonSerializer.Serialize(session.Progress), JsonSerializer.Serialize(cold.Progress));
        Assert.False(Ff7Scene.TryApplyAutoPlayFieldRecovery(cold));
        Assert.Equal(0, owner.Revision);
        Assert.Equal(bytes, File.ReadAllBytes(path!));
    }

    private sealed class CountingGuests : IFf7GuestFieldRecovery
    {
        private readonly Ff7GuestFieldVitalsView[] views = [new(1, "First guest", 10, 390, 400), new(2, "Second guest", 10, 390, 400)];
        public int ReadCount { get; private set; }
        public IReadOnlyList<int> StoryCharacters { get; } = [1, 2];

        public Ff7GuestFieldVitalsView Read() => throw new InvalidOperationException("The recovery probe has multiple guests.");

        public IReadOnlyList<Ff7GuestFieldVitalsView> ReadAll()
        {
            ReadCount++;
            return views;
        }

        public void Recover(bool clearStatuses) => throw new InvalidOperationException("A healthy guest does not require recovery.");
        public void AddHitPoints(short amount) => throw new InvalidOperationException("A healthy guest does not require recovery.");
        public void SetFieldHitPoints(int storyCharacter, ushort hitPoints) => throw new InvalidOperationException("A healthy guest does not require recovery.");
    }
}
