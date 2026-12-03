using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Memoria.FF8;

internal sealed record CrossoverGuestStatus(string Weapon, IReadOnlyDictionary<string, int> Statistics, IReadOnlyList<string> Commands, IReadOnlyList<string> Conditions, int? RemainingExperience);

internal sealed class CrossoverGuestFieldVitals : IFf7GuestFieldVitals, IDisposable
{
    private const int MaximumCachedPayloadBytes = 1024 * 1024;
    private readonly GameAssets assets;
    private readonly Func<CombinedSessionSave> read;
    private readonly Action<CombinedSessionSave> publish;
    private ReadProjection? projection;
    private StatusProjection? statusProjection;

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

    internal CrossoverGuestStatus? ReadStatus(int storyCharacter, GameAssets originAssets, LiveMenuCatalog catalog, Func<string, string, string> localize, string? language = null)
    {
        CombinedSessionSave source = read();
        IReadOnlyList<Ff7MixedCombatBinding> bindings = source.GetMixedCombatBindings();
        if (!bindings.Any(binding => binding.StoryCharacter == storyCharacter))
        {
            return null;
        }
        long resourceGeneration = originAssets.Resources.Generation;
        if (source.Ff8PayloadFormat != CrossoverSaveAdapter.Ff8Codec || source.Ff8Payload is not { Length: > 0 } payload)
        {
            throw new NotSupportedException("Guest status requires the suspended FFVIII continuation.");
        }
        // Combined saves may expose mutable arrays, so cache by content rather than array identity.
        Span<byte> payloadHash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, payloadHash);
        if (statusProjection is not { } current || !ReferenceEquals(current.Assets, originAssets) || !ReferenceEquals(current.Catalog, catalog) || current.ResourceGeneration != resourceGeneration || current.Language != language || !payloadHash.SequenceEqual(current.PayloadHash) || !bindings.SequenceEqual(current.Bindings))
        {
            GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
            NativeCharacterVitals vitals = document.RestoreCharacterVitals(originAssets.ReadNewGameCharacterVitals());
            Ff7MixedCombatBinding[] currentBindings = bindings.ToArray();
            IReadOnlyDictionary<int, CrossoverGuestStatus> guests = currentBindings.ToImmutableDictionary(binding => binding.StoryCharacter, binding => ProjectStatus(document, vitals, binding, catalog, localize));
            current = new(originAssets, catalog, resourceGeneration, language, payloadHash.ToArray(), currentBindings, guests);
            statusProjection = current;
        }
        return current.Guests[storyCharacter];
    }

    private static CrossoverGuestStatus ProjectStatus(GameplaySaveComponentDocument document, NativeCharacterVitals vitals, Ff7MixedCombatBinding binding, LiveMenuCatalog catalog, Func<string, string, string> localize)
    {
        int row = ReadGuestRow(vitals, binding.OriginCharacter);
        vitals = CrossoverGuestRecord.ProjectIdentity(vitals, row, binding.OriginCharacter);
        NativeCharacterVital character = vitals.Records[row];
        int weapon = document.BattleLoadouts?.ResolveWeaponId(character.CharacterId) ?? vitals.GetBattleWeapon(row);
        BattleNativePlayerStatRules rules = catalog.ReadStatRules(vitals, row, weapon);
        IReadOnlyDictionary<string, int> statistics = LiveMenuData.Statistics(rules, character, vitals.GetMagicInventory(row)).ToImmutableDictionary(StringComparer.Ordinal);
        string weaponName = catalog.WeaponName(weapon) ?? catalog.FormatSystemText("fallback.weapon.name", "Weapon {0}", weapon);
        int basicCommand = (rules.NativeStatusPassiveFlags.GetValueOrDefault() & 1) != 0 ? 12 : 1;
        ImmutableArray<string>.Builder commands = ImmutableArray.CreateBuilder<string>();
        commands.Add(catalog.CommandName(basicCommand) ?? (basicCommand == 12 ? "Mug" : localize("fallback.command.attack", "Attack")));
        bool guardianForms = document.Progression?.Rules.Preferences.GuardianFormsEnabled == true;
        bool supportsSummon = character.Junction.GuardianForceAssignments.Any(id => NativeAbilityMenuMetadata.SupportsSummon(id, guardianForms, catalog.FindGuardianForm)) && vitals.JunctionLearnedAbilities(row).Contains(21);
        for (int slot = 0; slot < NativeCharacterJunction.EquippedCommandCount; slot++)
        {
            int command = unchecked((byte)(character.Junction.Commands >> (8 * slot)));
            if (command is >= 20 and < 39)
            {
                string name = catalog.AbilityName(command) ?? catalog.FormatSystemText("fallback.command-ability.name", "Command ability {0}", command);
                commands.Add(NativeAbilityMenuMetadata.CommandName(command, name, supportsSummon, localize));
            }
        }
        ImmutableArray<string>.Builder conditions = ImmutableArray.CreateBuilder<string>();
        for (int statusId = (int)NativeStatusId.Ko; statusId <= (int)NativeStatusId.Zombie; statusId++)
        {
            if ((character.Status & (1 << statusId)) != 0)
            {
                NativeStatusId status = (NativeStatusId)statusId;
                string name = status == NativeStatusId.Ko ? "KO" : status.ToString();
                conditions.Add(localize("battle.status." + name.ToLowerInvariant(), name));
            }
        }
        int? remainingExperience = rules.Level < vitals.MaximumCharacterLevel ? LiveMenuData.ExperienceToNextLevel(character.Experience, vitals.Definitions.Characters[character.CharacterId], vitals.MaximumCharacterLevel) : null;
        return new(weaponName, statistics, commands.ToImmutable(), conditions.ToImmutable(), remainingExperience);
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
        statusProjection = null;
        assets.Dispose();
    }

    private sealed record ReadProjection(byte[] Payload, IReadOnlyList<Ff7MixedCombatBinding> Bindings, IReadOnlyList<Ff7GuestFieldVitalsView> Views);
    private sealed record StatusProjection(GameAssets Assets, LiveMenuCatalog Catalog, long ResourceGeneration, string? Language, byte[] PayloadHash, IReadOnlyList<Ff7MixedCombatBinding> Bindings, IReadOnlyDictionary<int, CrossoverGuestStatus> Guests);
}
