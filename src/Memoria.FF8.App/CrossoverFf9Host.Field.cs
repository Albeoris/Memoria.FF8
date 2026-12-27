using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private sealed record FieldGuest(PartyMember Stats, int Row, CrossoverFf7Guest? Seven);

    private readonly Dictionary<int, FieldGuest> field = [];

    private NativeCharacterVitals EightVitals(GameAssets game)
    {
        NativeCharacterVitals source = document!.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        return CrossoverGuestRecord.WithLoadoutMaximumHp(source, document.BattleLoadouts);
    }

    PartyMember? IBattleGuestProvider.FieldMember(int storySlot)
    {
        if (!mappings.TryGetValue(storySlot, out CharacterAppearanceMapping? mapping))
        {
            return null;
        }
        if (!field.TryGetValue(storySlot, out FieldGuest? guest))
        {
            int identity = mapping.AppearanceCharacter;
            if (mapping.AppearanceGame == SessionGame.Ff7)
            {
                CrossoverFf7Guest member = new(appearance!.Ff7!, Current.Ff7!, identity);
                guest = new FieldGuest(SevenStats(member), identity, member);
            }
            else
            {
                GameAssets game = appearance!.Ff8!;
                using BattleAssets resources = new(options.GameDirectory, game.Resources, appearance.Ff8Host);
                NativeCharacterVitals source = EightVitals(game);
                CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(source, resources, identity, source: document);
                guest = new FieldGuest(EightStats(kit, source.Records[kit.RecordRow]), kit.RecordRow, null);
            }
            field.Add(storySlot, guest);
        }
        return guest.Stats;
    }

    void IBattleGuestProvider.SetFieldVitals(int storySlot, int hp, int mp, int status)
    {
        if (seven.Count != 0 || eight.Count != 0)
        {
            throw new InvalidOperationException("Field recovery is unavailable during an encounter.");
        }
        FieldGuest guest = field[storySlot];
        if (guest.Seven is { } member)
        {
            Current = Current with { Ff7 = member.Apply(Current.Ff7!, hp, mp, 0, 0) };
            // The VII projection verifies the full native record before every write.
            field.Remove(storySlot);
            return;
        }
        GameplaySaveCharacters characters = document!.Characters;
        NativeCharacterVital[] records = [.. characters.Records];
        NativeCharacterVital saved = records[guest.Row];
        ushort health = checked((ushort)hp);
        BattleCondition conditions = (BattleCondition)status;
        if (hp == 0)
        {
            conditions |= BattleCondition.Death;
        }
        records[guest.Row] = saved with { HitPoints = new(health, health), Status = CrossoverFf9Affinity.ToEight(conditions, saved.Status) };
        GameplaySaveComponentDocument next = document with { Characters = characters with { Records = records } };
        Current = CrossoverSaveAdapter.WithFf8(Current, next);
        document = next;
    }
}
