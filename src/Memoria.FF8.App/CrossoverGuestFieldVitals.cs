using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;

namespace Memoria.FF8;

internal sealed class CrossoverGuestFieldVitals : IFf7GuestFieldVitals, IDisposable
{
    private const int MaximumCachedPayloadBytes = 1024 * 1024;
    private readonly GameAssets assets;
    private readonly Func<CombinedSessionSave> read;
    private readonly Action<CombinedSessionSave> publish;
    private ReadProjection? projection;

    public CrossoverGuestFieldVitals(string directory, Func<CombinedSessionSave> read, Action<CombinedSessionSave> publish)
    {
        assets = new(directory);
        this.read = read;
        this.publish = publish;
    }

    public IReadOnlyList<int> StoryCharacters => read().GetMixedCombatBindings().Select(binding => binding.StoryCharacter).ToArray();

    public Ff7GuestFieldVitalsView Read() => ReadAll().Single();

    public IReadOnlyList<Ff7GuestFieldVitalsView> ReadAll()
    {
        CombinedSessionSave source = read();
        IReadOnlyList<Ff7MixedCombatBinding> bindings = source.GetMixedCombatBindings();
        if (projection is { } current && source.Ff8PayloadFormat == CrossoverSaveAdapter.Ff8Codec && source.Ff8Payload.AsSpan().SequenceEqual(current.Payload) && bindings.SequenceEqual(current.Bindings))
        {
            return current.Views;
        }
        projection = null;
        // The envelope can expose mutable arrays. Keep an exact, bounded snapshot of the inputs used for a reusable projection.
        bool cache = source.Ff8Payload is { Length: > 0 and <= MaximumCachedPayloadBytes };
        byte[]? payload = cache ? source.Ff8Payload!.ToArray() : source.Ff8Payload;
        if (cache)
        {
            bindings = bindings.ToArray();
            source = source with { Ff8Payload = payload };
        }
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        IReadOnlyList<Ff7GuestFieldVitalsView> views = bindings.Select(binding => ReadGuest(document, vitals, binding)).ToImmutableArray();
        if (cache)
        {
            projection = new(payload!, bindings, views);
        }
        return views;
    }

    public void Recover(bool clearStatuses) => RecoverCharacters(StoryCharacters, clearStatuses);
    public void RecoverCharacters(IReadOnlyCollection<int> storyCharacters, bool clearStatuses) => Update(storyCharacters, null, clearStatuses);
    public void AddHitPoints(short amount) => AddHitPoints(StoryCharacters.Single(), amount);
    public void AddHitPoints(int storyCharacter, short amount) => Update([storyCharacter], amount, false);

    public void SubtractHitPoints(short amount) => SubtractHitPoints(StoryCharacters.Single(), amount);
    public void SubtractHitPoints(int storyCharacter, short amount) => Update([storyCharacter], amount, false, subtract: true);

    private void Update(IReadOnlyCollection<int> storyCharacters, short? amount, bool clearStatuses, bool subtract = false)
    {
        CombinedSessionSave source = read();
        Ff7MixedCombatBinding[] affected = source.GetMixedCombatBindings().Where(binding => storyCharacters.Contains(binding.StoryCharacter)).ToArray();
        if (affected.Length == 0)
        {
            return;
        }
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        NativeCharacterVital[] rows = (NativeCharacterVital[])document.Characters.Records.Clone();
        foreach (Ff7MixedCombatBinding binding in affected)
        {
            int row = ReadGuestRow(vitals, binding.OriginCharacter);
            NativeCharacterVital saved = rows[row];
            ushort maximum = CrossoverGuestRecord.MaximumHitPoints(vitals, row, binding.OriginCharacter);
            ushort hp = maximum;
            if (amount is short delta)
            {
                hp = subtract ? Ff7NativePartyRecovery.SubtractHitPointWord(saved.HitPoints.Minimum, delta) : checked((ushort)Math.Clamp((int)saved.HitPoints.Minimum + delta, 0, maximum));
            }
            ushort statuses = (ushort)(saved.Status & ~(clearStatuses ? Ff7GuestBattleStatuses.SupportedOrigin : 1));
            if (hp == 0)
            {
                statuses |= 1;
            }
            rows[row] = saved with { HitPoints = new(hp, hp), Status = statuses };
        }
        using MemoryStream destination = new();
        GameplaySaveCodec.Write(destination, document with { Characters = document.Characters with { Records = rows } });
        publish(source with { Ff8Payload = destination.ToArray() });
    }

    private static Ff7GuestFieldVitalsView ReadGuest(GameplaySaveComponentDocument document, NativeCharacterVitals vitals, Ff7MixedCombatBinding binding)
    {
        int row = ReadGuestRow(vitals, binding.OriginCharacter);
        NativeCharacterVital saved = vitals.Records[row];
        int level = NativeStatDefinitions.Level(saved.Experience, vitals.Definitions.Characters[binding.OriginCharacter], vitals.MaximumCharacterLevel);
        return new(binding.StoryCharacter, ReadGuestName(document, binding.OriginCharacter), level, saved.HitPoints.Minimum, CrossoverGuestRecord.MaximumHitPoints(vitals, row, binding.OriginCharacter)) { Experience = saved.Experience };
    }

    internal static string ReadGuestName(GameplaySaveComponentDocument document, int character)
    {
        int subject = GameNames.CharacterSubject(character);
        return document.Progression?.SceneFacts?.Names.GetValueOrDefault(subject) ?? document.Progression?.OriginalResidue?.Names.GetValueOrDefault(subject) ?? GameNames.DefaultName(subject);
    }

    private static int ReadGuestRow(NativeCharacterVitals vitals, int character)
    {
        int row = CrossoverGuestRecord.FindOriginalRow(vitals, character);
        if (row < 0)
        {
            throw new NotSupportedException($"The suspended FFVIII save has no {CrossoverCharacterCatalog.AppearanceNames[character]} record.");
        }
        return row;
    }

    public void Dispose()
    {
        projection = null;
        assets.Dispose();
    }

    private sealed record ReadProjection(byte[] Payload, IReadOnlyList<Ff7MixedCombatBinding> Bindings, IReadOnlyList<Ff7GuestFieldVitalsView> Views);
}
