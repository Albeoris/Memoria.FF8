using System.Buffers.Binary;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7GuestFieldRecoveryTests
{
    [Fact]
    public void HostInventoryAndCasterPayForTheGuestAndBothOwnersRestore()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_AUTOPLAY_FIELD_RECOVERY_SAVE");
        string? host = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(File.Exists(path) && Directory.Exists(host), "Select the mixed field recovery continuation and FFVII installation.");
        using FileStream input = File.OpenRead(path!);
        CombinedSessionSave original = CombinedSessionCodec.Read(input);
        Ff7SessionSave saved = original.Ff7!;
        Ff7Progress progress = saved.Progress;
        var bindings = original.GetMixedCombatBindings();
        int guestId = bindings.First(binding => progress.Party.Contains(binding.StoryCharacter)).StoryCharacter;
        int casterId = progress.Party.First(id => id != 255 && !bindings.Any(binding => binding.StoryCharacter == id));
        Ff7CharacterState caster = Ff7NativeCharacterIdentity.ActiveRecord(progress, casterId)!;
        byte[] record = caster.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(255);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 53);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), 20);
        progress = progress with { Characters = progress.Characters.Select(row => row.Id == caster.Id ? caster with { NativeRecord = record, HitPoints = 1, MagicPoints = 20 } : row).ToArray(), Inventory = [new(0, 2), new(3, 1), new(5, 2), new(7, 1)] };
        Ff7Installation installation = Ff7Installation.Discover(host!);
        using var session = Ff7Session.Restore(installation, saved with { Progress = progress });
        using GameAssets assets = new(TestResources.GameDirectory);
        CrossoverSuspendedGuestState owner = new(original);
        CrossoverGuestFieldVitals guests = new(owner, bindings, assets.ReadNewGameCharacterVitals);
        session.GuestFieldVitals = guests;
        guests.SetFieldHitPoints(guestId, 0);
        Assert.False(session.TryUseFieldItem(0, guestId));
        Assert.False(session.TryUseFieldItem(3, guestId));
        Assert.True(session.TryUseFieldItem(7, guestId));
        var revived = guests.ReadAll().Single(row => row.StoryCharacter == guestId);
        Assert.Equal(revived.MaximumHp / 4, revived.Hp);
        Assert.DoesNotContain(session.Progress.Inventory, slot => slot.ItemId == 7);
        Assert.True(session.TryUseFieldItem(0, guestId));
        Assert.Equal(1, session.Progress.Inventory.Single(slot => slot.ItemId == 0).Quantity);
        guests.SetFieldHitPoints(guestId, 1);
        Assert.True(session.ReadFieldMagicOptions(casterId).Single(option => option.Spell.AttackId == 0).CanTarget(guestId));
        Assert.True(session.TryCastFieldMagic(casterId, 0, guestId));
        Assert.Equal(15, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, casterId)!.MagicPoints);
        Assert.True(guests.ReadAll().Single(row => row.StoryCharacter == guestId).Hp > 1);
        Assert.Equal(Ff7NativeCharacterIdentity.ActiveRecord(progress, guestId), Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, guestId));
        Assert.False(session.TryUseFieldItem(3, guestId));
        Assert.False(session.TryCastFieldMagic(guestId, 0, casterId));
        Assert.True(session.TryUseFieldItem(5, guestId));
        var filled = guests.ReadAll().Single(row => row.StoryCharacter == guestId);
        Assert.Equal(filled.MaximumHp, filled.Hp);
        var revision = owner.Revision;
        Assert.False(session.TryUseFieldItem(5, guestId));
        Assert.False(session.TryCastFieldMagic(casterId, 0, guestId));
        Assert.Equal(1, session.Progress.Inventory.Single(slot => slot.ItemId == 5).Quantity);
        Assert.Equal(revision, owner.Revision);
        using MemoryStream payload = new();
        CombinedSessionCodec.Write(payload, owner.Capture(original with { Ff7 = session.Capture() }));
        payload.Position = 0;
        CombinedSessionSave cold = CombinedSessionCodec.Read(payload);
        var restored = new CrossoverGuestFieldVitals(new CrossoverSuspendedGuestState(cold), bindings, assets.ReadNewGameCharacterVitals);
        Assert.Equal(guests.ReadAll(), restored.ReadAll());
        Assert.Equal(session.Progress.Inventory, cold.Ff7!.Progress.Inventory);
        Assert.Equal(15, Ff7NativeCharacterIdentity.ActiveRecord(cold.Ff7.Progress, casterId)!.MagicPoints);
    }
}
