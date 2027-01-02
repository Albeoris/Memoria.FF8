using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.Battle.Profiles;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum CrossoverBattleActorKind { Character, Enemy }
internal enum CrossoverBattleAbilityKind { Attack, Spell, Draw, Card, Limit }

internal readonly record struct CrossoverBattleActorId(SessionGame Origin, CrossoverBattleActorKind Kind, int NativeId, int Occurrence);
internal readonly record struct CrossoverBattleAbilityId(SessionGame Origin, CrossoverBattleAbilityKind Kind, ushort NativeId);
internal sealed record CrossoverBattleBinding(int HostSlot, int StoryCharacter, int GuestCharacter);
internal sealed record CrossoverBattleParticipant(int HostSlot, CrossoverBattleActorId Story, CrossoverBattleActorId Presentation, CrossoverBattleActorId Combat, bool ProvidesDrawStock = false, bool ProvidesCardConversion = false);

internal sealed record CrossoverBattleRoster(int Version, Guid EncounterId, long HostRequestId, int HostFormationId, ImmutableArray<CrossoverBattleParticipant> Participants)
{
    public const int CurrentVersion = 1;

    internal BattleModelOwner ReadModelOwner(int slot)
    {
        CrossoverBattleActorId actor = Participants.Single(participant => participant.HostSlot == slot).Story;
        BattleForeignPresentationKey key = new(FormattableString.Invariant($"{EncounterId:N}:{actor.Origin}:{actor.Kind}:{actor.NativeId}:{actor.Occurrence}"));
        return actor.Kind == CrossoverBattleActorKind.Character ? new BattleForeignPartyModel(key) : new BattleForeignEnemyModel(key);
    }

    public static CrossoverBattleRoster Create(Guid encounterId, Ff7BattleSnapshot host, IReadOnlyList<CrossoverBattleBinding> bindings, IReadOnlyList<CharacterAppearanceMapping> appearances)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(appearances);
        if (bindings.Count is < 1 or > 3 || bindings.Any(binding => binding.GuestCharacter is < 0 or > 10))
        {
            throw new NotSupportedException("A mixed roster requires one to three mapped FFVIII combatants.");
        }
        if (bindings.Select(binding => binding.HostSlot).Distinct().Count() != bindings.Count || bindings.Select(binding => binding.GuestCharacter).Distinct().Count() != bindings.Count)
        {
            throw new NotSupportedException("Each FFVIII combatant and FFVII party slot may be mapped once per encounter.");
        }
        foreach (CrossoverBattleBinding binding in bindings)
        {
            if (binding.HostSlot is < 0 or > 2 || !host.Actors.Any(actor => actor.Actor.Slot == binding.HostSlot && actor.Identity == binding.StoryCharacter))
            {
                throw new InvalidDataException("The mixed combat binding does not match an occupied FFVII story slot.");
            }
        }

        ImmutableArray<CrossoverBattleParticipant>.Builder roster = ImmutableArray.CreateBuilder<CrossoverBattleParticipant>(host.Actors.Length);
        foreach (Ff7BattleActorState actor in host.Actors)
        {
            int slot = actor.Actor.Slot;
            bool party = slot < 3;
            CrossoverBattleActorId story = new(SessionGame.Ff7, party ? CrossoverBattleActorKind.Character : CrossoverBattleActorKind.Enemy, actor.Identity, slot);
            CharacterAppearanceMapping? appearance = party ? appearances.SingleOrDefault(mapping => mapping.StoryGame == SessionGame.Ff7 && mapping.StoryCharacter == actor.Identity) : null;
            CrossoverBattleActorId presentation = appearance is null ? story : new(appearance.AppearanceGame, CrossoverBattleActorKind.Character, appearance.AppearanceCharacter, slot);
            CrossoverBattleBinding? binding = bindings.SingleOrDefault(candidate => candidate.HostSlot == slot);
            CrossoverBattleActorId combat = binding is null ? story : new(SessionGame.Ff8, CrossoverBattleActorKind.Character, binding.GuestCharacter, slot);
            roster.Add(new(slot, story, presentation, combat));
        }
        CrossoverBattleRoster result = new(CurrentVersion, encounterId, host.RequestId, host.FormationId, roster.MoveToImmutable());
        result.Validate();
        return result;
    }

    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new NotSupportedException($"Mixed battle execution version {Version} is unsupported.");
        }
        if (EncounterId == Guid.Empty || HostRequestId < 1 || HostFormationId is < 0 or > 1023 || Participants.IsDefaultOrEmpty || Participants.Any(actor => actor is null) || Participants.Select(actor => actor.HostSlot).Distinct().Count() != Participants.Length)
        {
            throw new InvalidDataException("Mixed battle roster lacks stable encounter and actor slot identities.");
        }

        int guests = 0;
        HashSet<(SessionGame Origin, int NativeId)> activeCharacters = [];
        foreach (CrossoverBattleParticipant actor in Participants)
        {
            if (actor.HostSlot is < 0 or 3 or > 9 || actor.Story.Origin != SessionGame.Ff7 || actor.Story.Occurrence != actor.HostSlot || actor.Presentation.Occurrence != actor.HostSlot || actor.Combat.Occurrence != actor.HostSlot)
            {
                throw new InvalidDataException("Mixed battle roster has an invalid physical occurrence.");
            }
            if (actor.Presentation != actor.Story && (actor.HostSlot >= 3 || actor.Presentation.Origin != SessionGame.Ff8 || actor.Presentation.Kind != CrossoverBattleActorKind.Character || actor.Presentation.NativeId is < 0 or > 10))
            {
                throw new InvalidDataException("Mixed battle roster has an invalid presentation identity.");
            }
            if (actor.HostSlot < 3)
            {
                if (actor.Story.Kind != CrossoverBattleActorKind.Character || actor.Story.NativeId is < 0 or > 8 || actor.Combat.Kind != CrossoverBattleActorKind.Character || !activeCharacters.Add((actor.Combat.Origin, actor.Combat.NativeId)))
                {
                    throw new InvalidDataException("Mixed battle party contains duplicate or malformed character ownership.");
                }
                if (actor.Combat.Origin == SessionGame.Ff8 && actor.Combat.NativeId is >= 0 and <= 10)
                {
                    guests++;
                }
                else if (actor.Combat != actor.Story)
                {
                    throw new InvalidDataException("Mixed battle party contains an unbound combat identity.");
                }
            }
            else if (actor.Story.Kind != CrossoverBattleActorKind.Enemy || actor.Story.NativeId < 0 || actor.Combat != actor.Story || actor.ProvidesDrawStock || actor.ProvidesCardConversion)
            {
                throw new InvalidDataException("An FFVII encounter enemy requires its original combat identity and capabilities.");
            }
        }
        if (guests == 0)
        {
            throw new InvalidDataException("The mixed roster requires at least one original FFVIII combat owner.");
        }
    }

    [JsonIgnore]
    public IEnumerable<CrossoverBattleParticipant> Guests => Participants.Where(actor => actor.Combat.Origin == SessionGame.Ff8);

    [JsonIgnore]
    public CrossoverBattleParticipant Guest => Guests.Single();

    public CrossoverBattleParticipant GuestAt(int hostSlot) => Guests.Single(actor => actor.HostSlot == hostSlot);
}

internal sealed record CrossoverGuestEquipment(byte Costume, byte Weapon);

internal sealed record CrossoverFf8BattleKit(int RecordRow, ushort HitPoints, int MaximumHitPoints, int Level, byte Weapon, BattlePlayerStats Stats, NativeBattleStatusAllocation Statuses, BattleNativeAction Attack, BattleNativeLimitDefinition Limit, byte FinisherFlags, ImmutableArray<byte> Commands, ImmutableArray<BattleNativeAction> Spells)
{
    public byte CharacterId { get; init; }
    public uint StatusPassives { get; init; }
    public Ff8ElementRule ElementRule { get; init; }
    public byte RenzokukenPower { get; init; }
    public CrossoverGuestEquipment? Equipment { get; init; }
    public byte? MaximumHpWeapon { get; init; }
    public bool UsesEffectiveEquipment { get; init; }
    public BattleWeaponProfile? WeaponProfile { get; init; }
    public bool HasGunblade => WeaponProfile?.Supports(BattleWeaponCapabilities.Gunblade) ?? NativeGunbladeAttack.HasTrigger(CharacterId);
    public byte Costume => Equipment?.Costume ?? 0;
    public string? AttackLoadoutUnsupportedReason { get; init; }
    public string? LimitLoadoutUnsupportedReason { get; init; }
    public bool LoadoutLimitsDisabled { get; init; }
    public ImmutableArray<BattleNativeLimitFamilyDefinition> LimitFamilies { get; init; }

    public IReadOnlyList<BattleNativeLimitFamilyDefinition> AssignedLimitFamilies => LoadoutLimitsDisabled ? [] : LimitFamilies.IsDefault
        ? BattleLimitFamilyRules.NativeFamilies(Limit.CharacterId).Select(family => new BattleNativeLimitFamilyDefinition(family, Limit)).ToArray()
        : LimitFamilies;

    public BattleNativeLimitDefinition? ReadLimitFamily(BattleLimitFamily family)
    {
        return AssignedLimitFamilies.FirstOrDefault(entry => entry.Family == family)?.Definition;
    }

    public bool HasLimitFamily(BattleLimitFamily family)
    {
        BattleWeaponCapabilities required = BattleLimitFamilyRules.RequiredWeapon(family);
        return ReadLimitFamily(family) is not null && (required == BattleWeaponCapabilities.None || (WeaponProfile?.Supports(required) ?? true));
    }

    public string? LimitWeaponUnavailable(BattleLimitFamily family)
    {
        return HasLimitFamily(family) ? null : BattleLimitFamilyRules.RequiredWeapon(family) switch
        {
            BattleWeaponCapabilities.Gunblade => "Requires a gunblade.",
            BattleWeaponCapabilities.ShotFirearm => "Requires a Shot-compatible firearm.",
            BattleWeaponCapabilities.MachineGun => "Requires a compatible machine gun.",
            BattleWeaponCapabilities.PairedBlades => "Requires paired blades.",
            BattleWeaponCapabilities.ThrowingSpear => "Requires a compatible throwing spear.",
            _ => null
        };
    }

    public string? OpeningCombatUnavailableReason()
    {
        return Attack.AttackType is 1 or 9 or 10 ? null : $"FFVIII physical attack type {Attack.AttackType} has no mixed battle contract.";
    }

    internal static string? SavedRecordUnavailableReason(NativeCharacterVital[] records, bool extendedRosterEnabled, int characterId, out int row)
    {
        row = CrossoverGuestRecord.FindOriginalRow(records, extendedRosterEnabled, characterId);
        if (row < 0)
        {
            return "Enable the extended FFVIII roster to map this character.";
        }
        return records[row].HitPoints.Minimum != records[row].HitPoints.Maximum
            ? "Mixed combat requires the selected FFVIII character's exact saved HP."
            : null;
    }

    internal static void ValidateWorldSwitchMappings(CombinedSessionSave destination, string directory)
    {
        if (destination.Ff8GuestsInFf7.Length == 0)
        {
            return;
        }
        GameplaySaveComponentDocument source = CrossoverSaveAdapter.ReadFf8(destination);
        if (source.Progression?.Clocks.GlobalRandom is null)
        {
            throw new NotSupportedException("Save FFVIII with its current gameplay codec before switching with a combat mapping.");
        }
        using GameAssets origin = new(directory);
        using BattleAssets battle = new(directory);
        NativeCharacterVitals vitals = source.RestoreCharacterVitals(origin.ReadNewGameCharacterVitals());
        foreach (int characterId in destination.Ff8GuestsInFf7.Select(mapping => mapping.AppearanceCharacter).Distinct())
        {
            CrossoverFf8BattleKit kit = Read(vitals, battle, characterId, source: source);
            if (kit.OpeningCombatUnavailableReason() is { } unsupported)
            {
                throw new NotSupportedException(unsupported);
            }
        }
    }

    public static CrossoverFf8BattleKit Read(NativeCharacterVitals vitals, BattleAssets resources, int characterId, int? admittedRow = null, GameplaySaveComponentDocument? source = null, CrossoverGunbladeHostSnapshot? snapshot = null, byte? maximumHpWeapon = null)
    {
        ArgumentNullException.ThrowIfNull(vitals);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentOutOfRangeException.ThrowIfNegative(characterId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(characterId, 10);
        vitals.Validate();
        int row;
        if (admittedRow is int savedRow)
        {
            if (!CrossoverGuestRecord.OwnsBattleRow(vitals, savedRow, characterId))
            {
                throw new InvalidDataException("The suspended FFVIII record differs from the admitted battle guest.");
            }
            row = savedRow;
        }
        else
        {
            if (SavedRecordUnavailableReason(vitals.Records, vitals.ExtendedRosterEnabled, characterId, out row) is { } unavailable)
            {
                throw new NotSupportedException(unavailable);
            }
        }
        vitals = CrossoverGuestRecord.ProjectIdentity(vitals, row, characterId);
        // Old private encounter checkpoints retain the equipment they already had when admitted.
        if (source is null || snapshot is { Equipment: null })
        {
            if (maximumHpWeapon.HasValue)
            {
                throw new InvalidDataException("Saved guest maximum HP equipment has no admitted FFVIII loadout.");
            }
            return ReadKit(vitals, resources, characterId, row, null, null);
        }

        // The native battle body table has two costume selectors for each character.
        byte costume = source.Progression?.Collections.Dresses is { } dresses && row < dresses.Length && dresses[row] <= 1 ? dresses[row] : (byte)0;
        if (costume != 0)
        {
            try
            {
                _ = resources.LoadPlayer(characterId, costume);
            }
            catch (Exception error) when (error is NotSupportedException or FileNotFoundException)
            {
                costume = 0;
            }
        }

        byte baseWeapon = vitals.GetBattleWeapon(row);
        byte weapon = baseWeapon;
        byte? assignedHpWeapon = null;
        string? weaponUnsupported = null;
        string? limitUnsupported = null;
        bool limitDisabled = false;
        ImmutableArray<BattleNativeLimitFamilyDefinition> families = default;
        if (source.BattleLoadouts is { } assignments)
        {
            BattleResolvedLoadout loadout = resources.ResolveBattleLoadout(characterId, weapon, assignments);
            if (loadout.Weapon.Id != baseWeapon)
            {
                byte assignedWeapon = checked((byte)loadout.Weapon.Id);
                if (vitals.Definitions.EquipmentStatBonuses is { } bonuses && bonuses.Bonus(characterId, baseWeapon, NativeEquipmentBonusStat.HitPoints) != bonuses.Bonus(characterId, assignedWeapon, NativeEquipmentBonusStat.HitPoints))
                {
                    assignedHpWeapon = assignedWeapon;
                }
                BattleNativeAction attack = resources.ReadPlayerNativeAttackData(vitals, row, loadout.Weapon.Id);
                if (attack.AttackType is not (1 or 9 or 10))
                {
                    weaponUnsupported = $"The equipped FFVIII weapon uses attack type {attack.AttackType}, which mixed battles do not support.";
                }
                else if (snapshot is { UsesEffectiveEquipment: false } && loadout.WeaponProfile.ResourceOwner != resources.WeaponDefinitions[weapon].CharacterId)
                {
                    weaponUnsupported = "This encounter was saved with the original weapon style. The equipped style will enter combat in the next encounter.";
                }
                else
                {
                    weapon = assignedWeapon;
                }
            }

            BattleLimitFamily[] native = BattleLimitFamilyRules.NativeFamilies(characterId);
            families = loadout.Families.ToImmutableArray();
            if (assignments.Get(characterId)?.LimitFamilies is { } configured)
            {
                limitDisabled = configured.Length == 0;
                if (snapshot is { UsesEffectiveEquipment: false } && !limitDisabled && !configured.SequenceEqual(native))
                {
                    limitUnsupported = "The FFVIII save assigns a different Limit configuration, which mixed battles do not support.";
                }
            }
            if (snapshot is { UsesEffectiveEquipment: false } && !limitDisabled && limitUnsupported is null && weaponUnsupported is not null && native.Any(family => BattleLimitFamilyRules.RequiredWeapon(family) != BattleWeaponCapabilities.None))
            {
                limitUnsupported = weaponUnsupported;
            }
        }

        CrossoverGuestEquipment equipment = new(costume, weapon);
        if (snapshot?.Equipment is { } retained && retained != equipment)
        {
            throw new InvalidDataException("Saved guest equipment differs from the admitted FFVIII loadout.");
        }
        if (maximumHpWeapon is byte retainedHpWeapon && retainedHpWeapon != assignedHpWeapon)
        {
            throw new InvalidDataException("Saved guest maximum HP equipment differs from the admitted FFVIII loadout.");
        }
        if (admittedRow is null)
        {
            maximumHpWeapon = assignedHpWeapon;
        }
        return ReadKit(vitals, resources, characterId, row, equipment, maximumHpWeapon) with { UsesEffectiveEquipment = snapshot?.UsesEffectiveEquipment ?? true, AttackLoadoutUnsupportedReason = weaponUnsupported, LimitLoadoutUnsupportedReason = limitUnsupported, LoadoutLimitsDisabled = limitDisabled || limitUnsupported is not null, LimitFamilies = families };
    }

    public CrossoverFf8BattleKit Reproject(NativeCharacterVitals vitals, BattleAssets resources)
    {
        if (!CrossoverGuestRecord.OwnsBattleRow(vitals, RecordRow, CharacterId))
        {
            throw new InvalidDataException("The suspended FFVIII record differs from the admitted battle guest.");
        }
        NativeCharacterVitals projected = CrossoverGuestRecord.ProjectIdentity(vitals, RecordRow, CharacterId);
        return ReadKit(projected, resources, CharacterId, RecordRow, Equipment, MaximumHpWeapon) with
        {
            UsesEffectiveEquipment = UsesEffectiveEquipment,
            AttackLoadoutUnsupportedReason = AttackLoadoutUnsupportedReason,
            LimitLoadoutUnsupportedReason = LimitLoadoutUnsupportedReason,
            LoadoutLimitsDisabled = LoadoutLimitsDisabled,
            LimitFamilies = LimitFamilies
        };
    }

    private static CrossoverFf8BattleKit ReadKit(NativeCharacterVitals vitals, BattleAssets resources, int characterId, int row, CrossoverGuestEquipment? equipment, byte? maximumHpWeapon)
    {
        NativeCharacterVital saved = vitals.Records[row];
        if (saved.HitPoints.Minimum != saved.HitPoints.Maximum)
        {
            throw new InvalidDataException("Mixed combat requires the admitted guest's exact saved HP.");
        }
        byte weapon = equipment?.Weapon ?? vitals.GetBattleWeapon(row);
        BattleWeaponProfile profile = resources.ReadWeaponProfile(weapon);
        BattleNativePlayerStatRules rules = resources.ReadPlayerNativeStatRules(vitals, row, weapon);
        ImmutableArray<BattleNativeAction> spells = resources.NativeActions.Where(action => action.Command == 2 && action.KernelSection == 1 && action.ActionId != 0).ToImmutableArray();
        return new(row, saved.HitPoints.Minimum, vitals.GetMagicMaximumHitPoints(row, maximumHpWeapon), rules.EffectiveLevel, weapon, resources.ReadPlayerStats(vitals, row, weapon), resources.ReadPlayerNativeStatusData(vitals, row), resources.ReadPlayerNativeAttackData(vitals, row, weapon), resources.ReadNativeLimitDefinition(characterId), profile.RenzokukenFinisherMask, resources.ReadPlayerNativeCommandSlots(vitals, row), spells)
        {
            CharacterId = (byte)characterId,
            ElementRule = NativeBattleDamage.ElementRule(resources.NativeDamageStages, resources.NativeDamagePreparation),
            Equipment = equipment,
            MaximumHpWeapon = maximumHpWeapon,
            WeaponProfile = profile,
            StatusPassives = rules.NativeStatusPassiveFlags ?? throw new InvalidDataException("The native character ability passives are missing."),
            RenzokukenPower = rules.CharacterRecord[33]
        };
    }
}

internal sealed record CrossoverBattleAction(long Ordinal, CrossoverBattleActorId Actor, CrossoverBattleActorId Target, CrossoverBattleAbilityId Ability, int OriginRow, string? StockReservation);
internal sealed record CrossoverBattleAdmission(CrossoverBattleAction? Action, BattleNativeAction? NativeAction, NativeCharacterVitals Vitals, string? Reason);

internal sealed record CrossoverBattleStockSnapshot(Guid EncounterId, string InitOutSha256, string KernelSha256, NativeCharacterVital[] Records, MagicSystemState Magic)
{
    public static CrossoverBattleStockSnapshot Capture(CrossoverBattleRoster roster, NativeCharacterVitals working)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(working);
        roster.Validate();
        working.Validate();
        NativeCharacterVitals copy = working.DeepCopy();
        return new(roster.EncounterId, copy.InitOutSha256, copy.KernelSha256, copy.Records, copy.MagicSystem);
    }

    public NativeCharacterVitals Restore(CrossoverBattleRoster roster, NativeCharacterVitals suspendedOrigin)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(suspendedOrigin);
        roster.Validate();
        suspendedOrigin.Validate();
        if (EncounterId != roster.EncounterId || Records is null || Magic is null || !Records.Select(record => record?.CharacterId).SequenceEqual(suspendedOrigin.Records.Select(record => (byte?)record.CharacterId)))
        {
            throw new InvalidDataException("Mixed magic continuation does not match its suspended world and physical character owners.");
        }
        if (InitOutSha256 != suspendedOrigin.InitOutSha256 || KernelSha256 != suspendedOrigin.KernelSha256)
        {
            throw new NotSupportedException("Mixed magic continuation requires its original native FFVIII resource profile.");
        }
        NativeCharacterVitals result = suspendedOrigin with { Records = Records, MagicSystem = Magic };
        result.Validate();
        if (Magic.Reservations.Any(reservation => !reservation.ActionId.StartsWith($"mixed:{EncounterId:N}:", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("Mixed magic continuation contains a reservation from a different encounter.");
        }
        return result.DeepCopy();
    }
}

internal static class CrossoverBattleBridge
{
    public static MagicCastQuote QuoteStockedMagic(NativeCharacterVitals vitals, CrossoverFf8BattleKit kit, int spell, BattleDrawPolicy? drawPolicy, int? resistance, string? actionId = null)
    {
        bool preservesStock = drawPolicy?.PreservesStock(kit.StatusPassives) == true;
        MagicCastQuote quote = vitals.HasEquippedCommand(kit.RecordRow, EngineGuardianAbilities.BloodMagic)
            ? BattleBloodMagic.Quote(vitals, kit.RecordRow, spell)
            : MagicCastingService.Quote(vitals, kit.RecordRow, spell, MagicCastContext.Battle, actionId, kit.CharacterId, preservesStock);
        return drawPolicy?.ApplyStockedSpellRequirement(quote, kit.Stats.Magic, resistance) ?? quote;
    }

    public static CrossoverBattleAdmission Prepare(CrossoverBattleRoster roster, CrossoverFf8BattleKit kit, NativeCharacterVitals vitals, long ordinal, CrossoverBattleAbilityId ability, CrossoverBattleActorId targetId, BattleDrawPolicy? drawPolicy = null, int? spellResistance = null)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(vitals);
        roster.Validate();
        if (ordinal < 1 || ability.Origin != SessionGame.Ff8 || !Enum.IsDefined(ability.Kind))
        {
            throw new InvalidDataException("Mixed action requires a valid action occurrence and native FFVIII ability identity.");
        }
        CrossoverBattleParticipant guest = roster.Guests.SingleOrDefault(actor => actor.Combat.NativeId == kit.CharacterId) ?? throw new InvalidDataException("The native action kit does not belong to an FFVIII guest in this encounter.");
        ValidateGuestOwner(vitals, kit.RecordRow, guest.Combat.NativeId);
        CrossoverBattleParticipant target = roster.Participants.SingleOrDefault(actor => actor.Combat == targetId) ?? throw new InvalidDataException("Mixed action target has no combat occurrence in the active encounter.");
        if (ability.Kind == CrossoverBattleAbilityKind.Draw && !target.ProvidesDrawStock)
        {
            return Denied("This target has no native FFVIII Draw supply.");
        }
        if (ability.Kind == CrossoverBattleAbilityKind.Card && !target.ProvidesCardConversion)
        {
            return Denied("This target has no native FFVIII Card conversion.");
        }
        BattleNativeAction? action = ability.Kind switch
        {
            CrossoverBattleAbilityKind.Attack when kit.Commands is [1, ..] && ability.NativeId == kit.Attack.ActionId => kit.Attack,
            CrossoverBattleAbilityKind.Spell when kit.Commands.Contains((byte)2) => kit.Spells.SingleOrDefault(spell => spell.ActionId == ability.NativeId),
            _ => null
        };
        if (action is null)
        {
            return Denied("The native guest kit cannot prepare this ability.");
        }
        NativeCharacterVitals working = vitals;
        string? reservation = null;
        if (ability.Kind == CrossoverBattleAbilityKind.Spell)
        {
            reservation = ReservationKey(roster, ordinal);
            if (vitals.MagicSystem.CommittedActionIds.Contains(reservation, StringComparer.Ordinal))
            {
                return Denied("This mixed action has already committed its origin stock.");
            }
            if (vitals.MagicSystem.Reservations.Any(item => item.ActionId == reservation))
            {
                return Denied("This mixed action already owns an active stock reservation.");
            }
            MagicCastQuote quote = QuoteStockedMagic(vitals, kit, ability.NativeId, drawPolicy, spellResistance, reservation);
            if (!quote.Allowed)
            {
                return Denied(quote.Reason ?? "The FFVIII guest has no available stock for this spell.");
            }
            if (vitals.HasEquippedCommand(kit.RecordRow, EngineGuardianAbilities.BloodMagic))
            {
                reservation = null;
            }
            else
            {
                working = MagicCastingService.Reserve(vitals, kit.RecordRow, ability.NativeId, MagicCastContext.Battle, reservation, characterId: kit.CharacterId, preservesStock: drawPolicy?.PreservesStock(kit.StatusPassives) == true);
            }
        }
        return new(new(ordinal, guest.Combat, targetId, ability, kit.RecordRow, reservation), action, working, null);

        CrossoverBattleAdmission Denied(string reason) => new(null, null, vitals, reason);
    }

    public static NativeCharacterVitals CommitStock(CrossoverBattleRoster roster, NativeCharacterVitals working, CrossoverBattleAction action)
    {
        string? reservation = ValidateActionOwner(roster, working, action);
        return reservation is null ? working : MagicCastingService.Commit(working, reservation);
    }

    public static NativeCharacterVitals ReleaseStock(CrossoverBattleRoster roster, NativeCharacterVitals working, CrossoverBattleAction action)
    {
        string? reservation = ValidateActionOwner(roster, working, action);
        return reservation is null ? working : MagicCastingService.Release(working, reservation);
    }

    public static bool HasCommittedStock(CrossoverBattleRoster roster, NativeCharacterVitals working, CrossoverBattleAction action)
    {
        string? reservation = ValidateActionOwner(roster, working, action);
        return reservation is not null && working.MagicSystem.CommittedActionIds.Contains(reservation, StringComparer.Ordinal);
    }

    private static string? ValidateActionOwner(CrossoverBattleRoster roster, NativeCharacterVitals working, CrossoverBattleAction action)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(working);
        ArgumentNullException.ThrowIfNull(action);
        roster.Validate();
        ValidateGuestOwner(working, action.OriginRow, action.Actor.NativeId);
        string? expected = action.Ability.Kind == CrossoverBattleAbilityKind.Spell && !working.HasEquippedCommand(action.OriginRow, EngineGuardianAbilities.BloodMagic) ? ReservationKey(roster, action.Ordinal) : null;
        if (action.Ordinal < 1 || !roster.Guests.Any(guest => guest.Combat == action.Actor) || action.Ability.Origin != action.Actor.Origin || action.Ability.Kind is not (CrossoverBattleAbilityKind.Attack or CrossoverBattleAbilityKind.Spell) || !roster.Participants.Any(actor => actor.Combat == action.Target) || action.StockReservation != expected)
        {
            throw new InvalidDataException("Mixed action does not belong to its saved actor and encounter.");
        }
        if (expected is not null && working.MagicSystem.Reservations.SingleOrDefault(item => item.ActionId == expected) is { } reserved && (reserved.ActorRow != action.OriginRow || reserved.SpellId != action.Ability.NativeId || reserved.Context != MagicCastContext.Battle || reserved.Count != 1))
        {
            throw new InvalidDataException("Mixed magic action differs from its origin stock reservation.");
        }
        return expected;
    }

    private static void ValidateGuestOwner(NativeCharacterVitals vitals, int row, int characterId)
    {
        if (!CrossoverGuestRecord.OwnsBattleRow(vitals, row, characterId))
        {
            throw new InvalidDataException("The mixed guest requires one original character record in the suspended FFVIII world.");
        }
    }

    private static string ReservationKey(CrossoverBattleRoster roster, long ordinal) => $"mixed:{roster.EncounterId:N}:{ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}
