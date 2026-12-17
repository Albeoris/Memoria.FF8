using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum CastleArmoryPreparation
{
    None,
    ReturningToBridge,
    Completed,
    SeekingCellarPreparation,
    CellarPrepared
}

internal sealed record CastleRecoveryVisit(byte ReleasedSeals, bool ReturnedInside, bool FromFinalAntechamber = false, bool ForFinalReserves = false);

internal sealed partial class AutoPlayRunState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CastleArmoryPreparation ArmoryPreparation { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CastleRecoveryVisit? CastleRecovery { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastleWardTraining { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastleArmoryTraining { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastlePrisonDefenseTraining { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastlePrisonEnduranceTraining { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastlePrisonArmorTraining { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastleWardTrainingComplete { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastleWardLoadoutPrepared { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastleSphinxAttackPrepared { get; set; }
}

internal sealed partial class AutoPlayController
{
    private WorldPrisonArmorRoute? castlePrisonArmorRoute;
    private int? castlePrisonArmorWaypoint;
    private bool castlePrisonArmorReturning;
    private const byte CastleArmoryKey = 4;
    private const byte CastleArmoryDoor = 8;
    private const string CastleArmoryProgram = "39392FBA7BB53248E6918B4741846196750C0E8D87AE8E9382BAB2FC3A43BF3E";
    private const string CastleChandelierProgram = "B9BCEC69B451F161C42EDEAB38B89D34FE1ACCC270967D8D675891F72E410B12";
    private const string CastleSummoningGuardianProgram = "EBA53037A4D36C52B8E8CBDC42079D208850E4C689612042622243C2241B13CE";
    private const string CastleWaterwayProgram = "8C2D75150B17335615938780463B93A7E02FE0694F17D9B5A98C1173DD80D8E5";
    private const string CastleHatchProgram = "08C15AD31A9AF547E9D319D64CB9DA0CCB1A8510B03196B6A495625657304745";
    private const string CastleCellarProgram = "3762F6EAF60F20885AA582BC0B57CE6D45411A754A5F607057D7D6CC1302756D";
    private const string CastleFinalDoorProgram = "E47DC7E648A8E46A1ED75734F8361CB3A8CA9936007EEBC3F63C7B30D5321B52";
    private const string CastleFinalBattleProgram = "4CFC0577213D1895F1FD2BBD7B08B68F86A7DAF98049CCC1D5D412384C1121E8";
    private const byte CastleChandelierFallen = 16;
    private const byte CastleCellarGuardianCleared = 8;
    private const byte CastleArmoryGuardianCleared = 32;
    private const NativeCommandSeal CastleFinalPreparationSeals = NativeCommandSeal.Magic | NativeCommandSeal.Resurrection;
    private bool KeepsCellarLoadout => run.ArmoryPreparation is CastleArmoryPreparation.SeekingCellarPreparation or CastleArmoryPreparation.CellarPrepared &&
        session.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & 8) == 0;
    private bool KeepsCastleWardLoadout => run.CastleWardTrainingComplete &&
        (run.CastleArmoryTraining && (!run.CastleWardLoadoutPrepared || StopBeforeBattleFormation == 441 || session.State.PendingBattleEncounter?.Formation == 441) ||
            session.EventMemory.Read(334, 1).Values is [int released] && (released & (byte)NativeCommandSeal.Magic) == 0);

    private bool CanPrepareCastleFinalMagic(GameWorld world)
    {
        return StrategicCombatEnabled && world.ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram &&
            world.Events.EventMemory.Read(334, 1).Values is [int released] && (released & (byte)NativeCommandSeal.Magic) != 0 &&
            HasCastleFinalApproach(world, released);
    }

    private bool HasCastleFinalApproach(GameWorld world, int released)
    {
        // NG-083: The door admits partial seals. Phoenix also needs the prison release for its KO cure.
        return CastlePrisonReleasedResurrection(world) && (released & (byte)CastleFinalPreparationSeals) == (byte)CastleFinalPreparationSeals ||
            (released & (byte)NativeCommandSeal.Draw) != 0 && run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared;
    }

    internal static bool CanStartPrisonDefense(bool hasDiablos, bool canSummonDiablos, bool needsVitality)
    {
        return canSummonDiablos || hasDiablos && needsVitality;
    }

    private static bool CastlePrisonReleasedResurrection(GameWorld world)
    {
        const int resurrection = (byte)NativeCommandSeal.Resurrection;
        return world.Events.EventMemory.Read(334, 1).Values is [int released] && (released & resurrection) != 0 &&
            world.Events.EventMemory.Read(243, 1).Values is [int sealedCommands] && (sealedCommands & resurrection) == 0 &&
            world.ReadAutoPlayFieldProgramHash(572) == AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram;
    }

    private bool TryPrepareCastleCellar(GameWorld world)
    {
        if (run.ArmoryPreparation != CastleArmoryPreparation.SeekingCellarPreparation || world.Events.FieldId != 596 || !world.Events.CanOpenFieldMenu ||
            session.InputConfiguration?.CommandSeals != NativeCommandSeal.None)
        {
            return false;
        }
        if (!world.TryPrepareStrategicCellarLoadout())
        {
            run.ArmoryPreparation = CastleArmoryPreparation.CellarPrepared;
        }
        return true;
    }

    private bool UseCellarElementalTactics(GameWorld world)
    {
        return run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared &&
            world.Events.PendingInteractiveBattle is { FieldId: 592, ObjectId: 6, ScriptId: 27, Operation: 124, Encounter: 377, ProgramHash: CastleCellarProgram };
    }

    private ushort CastlePhysicalStatusPreference(GameWorld world)
    {
        return session.State.FieldId == 560 && WantsCastleResurrection(world, VisitKey()) && world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram
            ? (ushort)(1 << (int)NativeStatusId.Blind) : (ushort)0;
    }

    private string? CastlePreparationPassage(GameWorld world, string visit, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> available)
    {
        int field = world.Events.FieldId;
        if (CastlePrisonExperiencePassage(world, available) is { } experience)
        {
            return experience;
        }
        if (WantsCastlePrisonLoadout && field is >= 556 and < 596)
        {
            return CastleRecoveryExit(world, available) ?? (field == 569 && available("569:gateway:5") ? "569:gateway:5" : null);
        }
        if (WantsCastlePrisonBahamut && HasCastlePrisonBahamut && field == 847 && world.ReadAutoPlayFieldProgramHash(847) == DeepSeaCompletedProgram)
        {
            return new[] { "847:line:8", "847:line:9", "847:line-action:8", "847:line-action:9" }.FirstOrDefault(available);
        }
        if (WantsCastlePrisonBahamut && HasCastlePrisonAutoProtect && field == 969)
        {
            return new[] { "969:gateway:0", "969:gateway:1" }.FirstOrDefault(available);
        }
        if (WantsCastlePrisonBahamut && field == 848 && world.ReadAutoPlayFieldProgramHash(848) == DeepSeaExteriorProgram)
        {
            int line = HasCastlePrisonBahamut ? 9 : world.Events.EventMemory.Read(614, 1).Values is [>= 1] ? 7 : 8;
            return new[] { $"848:line:{line}", $"848:line-action:{line}" }.FirstOrDefault(available);
        }
        if (WantsCastlePrisonBahamut && field == 846 && world.ReadAutoPlayFieldProgramHash(846) == DeepSeaCoreProgram)
        {
            return new[] { "846:line:11", "846:line-action:11" }.FirstOrDefault(available);
        }
        if (WantsCastlePrisonBahamut && field is >= 556 and <= 598)
        {
            return field switch
            {
                569 => CastleRecoveryExit(world, available) ?? (available("569:gateway:5") ? "569:gateway:5" : null),
                596 when available("596:gateway:0") => "596:gateway:0",
                598 => CastleTrainingPortalPassage(world, available, armor: false),
                _ => CastleRecoveryExit(world, available)
            };
        }

        if (run.CastlePrisonSupportWorldCourse)
        {
            return CastlePrisonSupportWorldPassage(world, available);
        }
        if (WantsCastlePrisonSupportCourse || WantsCastlePrisonSupportRecovery)
        {
            return CastlePrisonSupportPassage(world, available);
        }
        if (WantsCastlePrisonRelicExit(world))
        {
            return CastlePrisonRelicExit(world, available);
        }
        if (WantsCastlePrisonRelic(world))
        {
            return CastlePrisonRelicPassage(world, available);
        }
        if (run.CastleWardTraining && !run.CastleWardTrainingComplete)
        {
            return field switch
            {
                569 => CastleRecoveryExit(world, available) ?? (available("569:gateway:5") ? "569:gateway:5" : null),
                >= 556 and <= 595 => CastleRecoveryExit(world, available),
                596 when available("596:gateway:0") => "596:gateway:0",
                598 => CastleTrainingPortalPassage(world, available, run.CastlePrisonArmorTraining),
                _ => null
            };
        }
        if (run.CastleWardTraining && run.CastleWardTrainingComplete)
        {
            return field switch
            {
                598 => new[] { "598:gateway:0", "598:gateway:1", "598:line:8", "598:line-action:8", "598:line:14", "598:line-action:14" }.FirstOrDefault(available),
                969 => new[] { "969:gateway:0", "969:gateway:1" }.FirstOrDefault(available),
                _ => null
            };
        }
        if (WantsCastlePrisonGuardian(world, visit))
        {
            if (field == 583 && world.ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram && world.Events.EventMemory.Read(334, 1).Values is [int maskBeforePrison])
            {
                run.CastleRecovery = new(checked((byte)maskBeforePrison), false, FromFinalAntechamber: true);
                return CastleRecoveryExit(world, available);
            }
            return CastleUpperHallApproach(world, available) ?? AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram, available) ??
                CastleGatewayToward(world, 572, available);
        }
        if (WantsCastleItemGuardian(world))
        {
            // NG-083: The native armory lock is already open for this selected guardian.
            return field == 560 ? new[] { "560:push:6", "560:talk:6" }.FirstOrDefault(available) :
                CastleUpperHallApproach(world, available) ?? CastleGatewayToward(world, 560, available);
        }
        if (ReadCastleSummoningGuardianStation(world) is int station)
        {
            if (world.Events.EventMemory.Read(334, 1).Values is [int summoningSeals])
            {
                run.CastleRecovery = AdvanceCastleRecovery(run.CastleRecovery, checked((byte)summoningSeals), field, world.Events.Scene.PreviousFieldWord84,
                    needsRecovery: station == 8 && world.HasStrategicCastlePartyKnockouts(1));
                if (run.CastleRecovery is { ReturnedInside: false })
                {
                    world.PrepareStrategicCastleRetreat();
                    return CastleRecoveryExit(world, available);
                }
            }
            // NG-083: Park the alternate party on the original chandelier lever before approaching the guardian.
            return (station, field) switch
            {
                (1, 582) => available("582:line:8") ? "582:line:8" : null,
                (1, _) => CastleUpperHallApproach(world, available) ?? CastleGatewayToward(world, 582, available),
                (6, 576) => available("576:line:7") ? "576:line:7" : null,
                (6, _) => CastleGatewayToward(world, 576, available),
                (8, 586) => available("586:push:6") ? "586:push:6" : null,
                (8, _) => CastleGatewayToward(world, 586, available),
                _ => null
            };
        }
        if (WantsCastleGallery(world) && world.Events.EventMemory.Read(334, 1).Values is [int gallerySeals])
        {
            bool localRecovery = field < 596 && CastleGalleryHasCoLocatedRecovery(world);
            if (field < 596 && run.CastleRecovery is { ReturnedInside: false } recovery && (localRecovery ||
                !world.HasStrategicCastlePartyReadinessDeficit() && (!recovery.ForFinalReserves || !world.HasStrategicFinalReserveDeficit())))
            {
                run.CastleRecovery = null;
            }
            if (localRecovery)
            {
                return CastleGalleryPassage(world, available);
            }
            run.CastleRecovery = AdvanceCastleRecovery(run.CastleRecovery, checked((byte)gallerySeals), field, world.Events.Scene.PreviousFieldWord84,
                needsRecovery: world.HasStrategicCastlePartyKnockouts(),
                needsAntechamberRecovery: field == 583 && world.HasStrategicCastlePartyReadinessDeficit(),
                needsFinalReserves: field == 583 && world.HasStrategicFinalReserveDeficit());
            if (run.CastleRecovery is { ReturnedInside: false })
            {
                if (field != 596)
                {
                    world.PrepareStrategicCastleRetreat();
                    return CastleRecoveryExit(world, available);
                }
                return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available);
            }
            return CastleGalleryPassage(world, available);
        }
        if (StrategicCombatEnabled && visit.EndsWith(":4050", StringComparison.Ordinal) && field is >= 556 and <= 595 &&
            world.ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram &&
            world.Events.EventMemory.Read(334, 1).Values is [int mask] && HasCastleFinalApproach(world, mask))
        {
            run.CastleRecovery = AdvanceCastleRecovery(run.CastleRecovery, checked((byte)mask), field, world.Events.Scene.PreviousFieldWord84,
                needsRecovery: false, needsAntechamberRecovery: field == 583 && world.HasStrategicCastlePartyReadinessDeficit(),
                needsFinalReserves: field == 583 && CanPrepareCastleFinalMagic(world) && world.HasStrategicFinalReserveDeficit());
            if (run.CastleRecovery is { ReturnedInside: false })
            {
                world.PrepareStrategicCastleRetreat();
                return CastleRecoveryExit(world, available);
            }
            NativeCommandSeal current = session.InputConfiguration?.CommandSeals ?? NativeCommandSeal.None;
            if (CanPrepareCastleFinalMagic(world))
            {
                return CastleFinalPassage(world, available);
            }
            if (field == 583)
            {
                return new[] { "583:line:6", "583:line-action:6" }.FirstOrDefault(available);
            }
            if (current.HasFlag(NativeCommandSeal.Magic) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram)
            {
                // NG-083: The cellar win leaves Magic and Item sealed. Keep the current
                // guardian objective instead of re-entering the earlier Armory route.
                return field is 569 or 570
                    ? AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsMagic: true)
                    : CastleGatewayToward(world, 570, available);
            }
            if (field is not (569 or 570 or 582 or 557 or 585 or 568 or 572) && current.HasFlag(NativeCommandSeal.Resurrection))
            {
                return CastleGatewayToward(world, 572, available);
            }
        }
        if (!WantsCastleResurrection(world, visit) && !(field == 596 && run.CastleRecovery is { ReturnedInside: false, FromFinalAntechamber: true }))
        {
            return null;
        }
        bool needsPreparation = world.HasStrategicCastlePreparationStock();
        NativeCommandSeal seals = session.InputConfiguration?.CommandSeals ?? NativeCommandSeal.None;
        if (world.ReadAutoPlayFieldProgramHash(561) == AutoPlayTraversalPolicy.CastleBridgeProgram &&
            world.Events.EventMemory.Read(334, 1).Values is [int released])
        {
            run.CastleRecovery = AdvanceCastleRecovery(run.CastleRecovery, checked((byte)released), world.Events.FieldId, world.Events.Scene.PreviousFieldWord84,
                needsPreparation && world.HasStrategicCastlePartyKnockouts());
            if (world.Events.FieldId is >= 556 and <= 595 && run.CastleRecovery is { ReturnedInside: false })
            {
                world.PrepareStrategicCastleRetreat();
                return CastleRecoveryExit(world, available);
            }
        }
        const NativeCommandSeal earlySeals = NativeCommandSeal.Magic | NativeCommandSeal.Item;
        if (world.Events.FieldId is >= 556 and <= 595 && (seals & earlySeals) == earlySeals &&
            world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram && world.ReadAutoPlayFieldProgramHash(561) == AutoPlayTraversalPolicy.CastleBridgeProgram)
        {
            if (PrioritizeCastleMagic(world))
            {
                return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsMagic: true) ??
                    CastleGatewayToward(world, 570, available);
            }
            return FindCastleArmoryPassage(world, needsPreparation, targets, available);
        }
        return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsPreparation,
            needsMagic: seals.HasFlag(NativeCommandSeal.Magic) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
    }

    private bool PrioritizeCastleMagic(GameWorld world)
    {
        // NG-083: The weapon-only armory route needs the cellar supplies. The hall guardian can release Magic first.
        return world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram &&
            world.ReadAutoPlayFieldProgramHash(572) == AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram &&
            ShouldSeekCastleMagicFirst(StopBeforeBattleFormation, KeepsCellarLoadout, world.CanPrepareStrategicCellarLoadout());
    }

    internal static bool ShouldSeekCastleMagicFirst(ushort? stopBeforeFormation, bool committedToCellar, bool canPrepareCellar)
    {
        return stopBeforeFormation is null or 363 && !committedToCellar && !canPrepareCellar;
    }

    private bool WantsCastleItemGuardian(GameWorld world)
    {
        return StopBeforeBattleFormation == 436 && StrategicCombatEnabled && session.State.Scene == SceneKind.Field &&
            world.Events.FieldId is >= 556 and <= 595 && ReadStoryWord(session.State) == 4050 &&
            world.Events.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & CastleArmoryGuardianCleared) == 0 &&
            world.Events.EventMemory.Read(374, 1).Values is [int doors] && (doors & CastleArmoryDoor) != 0 &&
            world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram;
    }

    private bool WantsCastlePrisonGuardian(GameWorld world, string visit)
    {
        if (!WantsCastleResurrection(world, visit) || world.ReadAutoPlayFieldProgramHash(572) != AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram)
        {
            return false;
        }
        return StopBeforeBattleFormation == 441 || StopBeforeBattleFormation is null && (run.CastlePrisonMedicinePrepared ||
            world.Events.EventMemory.Read(334, 1).Values is [(int)NativeCommandSeal.Magic] && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
    }

    private int? ReadCastleSummoningGuardianStation(GameWorld world)
    {
        if (StopBeforeBattleFormation != 372 || !StrategicCombatEnabled || session.State.Scene != SceneKind.Field ||
            world.Events.FieldId is < 556 or > 595 || ReadStoryWord(session.State) != 4050 ||
            world.Events.EventMemory.Read(372, 1).Values is not [int guardians] || (guardians & 2) != 0 ||
            world.Events.EventMemory.Read(370, 1).Values is not [int station] || station is not (1 or 6 or 8) ||
            world.ReadAutoPlayFieldProgramHash(576) != CastleHatchProgram ||
            world.ReadAutoPlayFieldProgramHash(582) != CastleGallerySwitchProgram ||
            world.ReadAutoPlayFieldProgramHash(586) != CastleSummoningGuardianProgram)
        {
            return null;
        }
        return station;
    }

    internal static int? CastleSummoningGuardianChoice(int field, int station, DialogueState dialogue) => (field, station) switch
    {
        (582, 1) when dialogue is { Channel: 0, ObjectId: 8, ScriptId: 67, Operation: 452, MessageId: 4, FirstChoice: 1, LastChoice: 3 } => 1,
        (576, 6) when dialogue is { Channel: 0, ObjectId: 7, ScriptId: 83, Operation: 778, MessageId: 3, FirstChoice: 1, LastChoice: 3 } => 1,
        _ => null
    };

    internal static bool IsCastleTrainingDeparture(SceneKind scene, int field)
    {
        // World travel retains the last field ID, even on a different continent.
        return scene == SceneKind.Field && field is 596 or 598;
    }

    private bool PrepareCastleWardTraining(GameWorld world)
    {
        int field = world.Events.FieldId;
        if (StopBeforeBattleFormation == 441 && run.CastlePrisonArmorTraining && world.TryTeachStrategicPrisonRelic())
        {
            return true;
        }
        if (run.CastlePrisonEnduranceTraining && run.CastleWardTrainingComplete && !run.CastlePrisonArmorTraining &&
            IsCastleTrainingDeparture(session.State.Scene, field) && !world.HasPendingBattle && WantsCastlePrisonGuardian(world, VisitKey()) &&
            session.InputConfiguration?.CommandSeals == NativeCommandSeal.None && world.CanTrainStrategicPrisonArmor())
        {
            run.CastlePrisonArmorTraining = true;
            run.CastleWardTraining = true;
            run.CastleWardTrainingComplete = false;
            run.CastleWardLoadoutPrepared = false;
        }
        if (run.CastlePrisonDefenseTraining && run.CastleWardTrainingComplete && !run.CastlePrisonEnduranceTraining &&
            field is 596 or 598 && !world.HasPendingBattle && WantsCastlePrisonGuardian(world, VisitKey()) &&
            session.InputConfiguration?.CommandSeals == NativeCommandSeal.None && session.State.CharacterVitals is { } enduranceParty &&
            CanTrainCastlePrisonEndurance(enduranceParty) &&
            CastlePrisonEnduranceSkills.Any(skill => !enduranceParty.GuardianForces[skill.Guardian].HasLearnedAbility(skill.Ability)))
        {
            run.CastlePrisonEnduranceTraining = true;
            run.CastleWardTraining = true;
            run.CastleWardTrainingComplete = false;
            run.CastleWardLoadoutPrepared = false;
        }
        // NG-083: The hall is also on the direct route from the Sphinx, before any retreat from the final door.
        if (!run.CastleWardTraining && !run.CastlePrisonDefenseTraining && field is 569 or 596 or 598 && !world.HasPendingBattle &&
            WantsCastlePrisonGuardian(world, VisitKey()) && session.State.CharacterVitals is { } prisonParty &&
            prisonParty.GuardianForces[3].HasLearnedAbility(100) && CanStartPrisonDefense((prisonParty.GuardianForces[5].Flags & 1) != 0,
                world.CanSummonStrategicPrisonGuardian(), prisonParty.GuardianForceAbilities(6).Any(ability => ability is { Ability: 45 or 46, Learned: false })))
        {
            run.CastleWardTraining = true;
            run.CastleArmoryTraining = true;
            run.CastlePrisonDefenseTraining = true;
            run.CastleWardTrainingComplete = false;
            run.CastleWardLoadoutPrepared = false;
        }
        if (!run.CastleWardTraining && !run.CastleWardTrainingComplete && field == 560 && WantsCastleItemGuardian(world) &&
            world.CanTrainStrategicArmoryMagic() && session.State.CharacterVitals?.GuardianForces[3].HasLearnedAbility(100) == false)
        {
            run.CastleWardTraining = true;
            run.CastleArmoryTraining = true;
        }
        if (run.CastleWardTraining && run.CastleWardTrainingComplete && session.State.Scene == SceneKind.Field &&
            field == 596 && world.Events.Scene.PreviousFieldWord84 is 598 or 969)
        {
            run.CastleWardTraining = false;
        }
        if (run.CastleWardTrainingComplete)
        {
            if (run.CastlePrisonEnduranceTraining && field is 596 or 598 && !world.HasPendingBattle &&
                session.State.Scene == SceneKind.Field && world.Events.CanOpenFieldMenu && session.InputConfiguration?.CommandSeals == NativeCommandSeal.None &&
                world.TryPrepareStrategicPrisonGuardian(prepareEndurance: true))
            {
                return true;
            }
            if (run.CastleArmoryTraining)
            {
                if (run.CastleWardTraining && session.State.Scene == SceneKind.WorldMap && world.WorldScene is { CurrentDialogue: null, State.DrawPoint: null } &&
                    world.TryRestoreStrategicArmoryParty())
                {
                    return true;
                }
                if (StopBeforeBattleFormation == 441 && run.CastleWardTraining && session.State.Scene == SceneKind.WorldMap &&
                    world.TryPrepareStrategicPrisonHealth())
                {
                    return true;
                }
                if (!run.CastleWardTraining && !run.CastleWardLoadoutPrepared && field == 596 && world.Events.CanOpenFieldMenu)
                {
                    if (StopBeforeBattleFormation == 441 && world.TryPrepareStrategicPrisonHealth() ||
                        run.CastlePrisonDefenseTraining && world.TryPrepareStrategicPrisonGuardian() ||
                        world.TryPrepareStrategicArmoryMagic(run.CastlePrisonDefenseTraining))
                    {
                        return true;
                    }
                    run.CastleWardLoadoutPrepared = true;
                }
                return false;
            }
            if (run.CastleWardLoadoutPrepared && !run.CastleSphinxAttackPrepared && KeepsCastleWardLoadout && field == 570 &&
                session.State.Scene == SceneKind.Field && world.Events.CanOpenFieldMenu && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram)
            {
                if (world.TryPrepareStrategicSphinxAttack())
                {
                    return true;
                }
                run.CastleSphinxAttackPrepared = true;
            }
            if (run.CastleWardTraining || run.CastleWardLoadoutPrepared || !KeepsCastleWardLoadout || field != 596 ||
                session.State.Scene != SceneKind.Field || !world.Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None)
            {
                return false;
            }
            if (world.TryPrepareStrategicCastleStatusDefense())
            {
                return true;
            }
            run.CastleWardLoadoutPrepared = true;
            return false;
        }
        if (session.State.CharacterVitals is not { } vitals || ReadStoryWord(session.State) != 4050)
        {
            return false;
        }
        if (run.CastlePrisonArmorTraining)
        {
            if (world.TryTeachStrategicPrisonArmor() || world.TryPrepareStrategicPrisonMedicine())
            {
                return true;
            }
            if (castlePrisonArmorRoute is { } route && (!route.HasArmorGround || world.HasStrategicPrisonArmor()) &&
                (!world.CanPrepareStrategicPrisonMedicine() || world.HasStrategicPrisonMedicine()))
            {
                run.CastleWardTrainingComplete = true;
            }
            return false;
        }
        (int Guardian, int Ability)[] skills = run.CastlePrisonEnduranceTraining ? CastlePrisonEnduranceSkills : run.CastlePrisonDefenseTraining ? CastlePrisonDefenseSkills : run.CastleArmoryTraining ? CastleArmorySkills : CastleWardSkills;
        bool trained = skills.All(skill => vitals.GuardianForces[skill.Guardian].HasLearnedAbility(skill.Ability));
        if (trained)
        {
            run.CastleWardTrainingComplete = run.CastleWardTraining;
            return false;
        }
        if (!run.CastleWardTraining)
        {
            if (field != 569 || run.CastleRecovery is not { ReturnedInside: true, FromFinalAntechamber: true } && !PrioritizeCastleMagic(world) ||
                session.InputConfiguration?.CommandSeals is not NativeCommandSeal seals || (seals & CastleFinalPreparationSeals) != CastleFinalPreparationSeals ||
                world.ReadAutoPlayFieldProgramHash(570) != AutoPlayTraversalPolicy.SphinxMagicProgram ||
                !skills.All(skill => (vitals.GuardianForces[skill.Guardian].Flags & 1) != 0 &&
                    vitals.GuardianForceAbilities(skill.Guardian).Any(ability => ability.Ability == skill.Ability)))
            {
                return false;
            }
            run.CastleWardTraining = true;
        }
        var outstanding = skills.Where(skill => !vitals.GuardianForces[skill.Guardian].HasLearnedAbility(skill.Ability)).DistinctBy(skill => skill.Guardian).ToArray();
        if (session.State.Scene == SceneKind.WorldMap && world.WorldScene is { CurrentDialogue: null, State.DrawPoint: null } &&
            outstanding.FirstOrDefault(skill => vitals.GuardianForces[skill.Guardian].HitPoints == 0) is { Ability: > 0 } knockedOut &&
            world.TryRecoverStrategicTrainingGuardian(knockedOut.Guardian))
        {
            return true;
        }
        bool worldMenu = run.CastlePrisonDefenseTraining && session.State.Scene == SceneKind.WorldMap &&
            world.WorldScene is { CurrentDialogue: null, State.DrawPoint: null };
        if (!worldMenu && (session.State.Scene != SceneKind.Field || field is not (596 or 598) || !world.Events.CanOpenFieldMenu))
        {
            return false;
        }
        if (run.CastlePrisonDefenseTraining && (world.TryPrepareStrategicPrisonHealth() || !worldMenu && world.TryPrepareStrategicArmoryMagic(preparePrisonDefense: true)))
        {
            return true;
        }
        byte[] party = vitals.GetBattlePartyRows(3);
        foreach (var skill in outstanding)
        {
            NativeGuardianForceVital guardian = vitals.GuardianForces[skill.Guardian];
            if ((guardian.Flags & 1) == 0 || !vitals.GuardianForceAbilities(skill.Guardian).Any(ability => ability.Ability == skill.Ability))
            {
                continue;
            }
            int currentOwner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << skill.Guardian) != 0);
            if (!party.Contains((byte)currentOwner))
            {
                int recipient = party.OrderBy(row => System.Numerics.BitOperations.PopCount((uint)vitals.Records[row].Junction.GuardianForces)).First();
                if (currentOwner < 0)
                {
                    return Apply(new(PlayerActionKind.JunctionGuardianForce, recipient, Text: FormattableString.Invariant($"{skill.Guardian}"))).Accepted;
                }
                return Apply(new(PlayerActionKind.ReassignGuardianForce, recipient, Text: FormattableString.Invariant($"{skill.Guardian}"), Quantity: currentOwner)).Accepted;
            }
            if (guardian.Learning != skill.Ability)
            {
                return Apply(new(PlayerActionKind.SelectGuardianForceLearning, skill.Guardian, Text: FormattableString.Invariant($"{skill.Ability}"))).Accepted;
            }
        }
        return false;
    }

    private static readonly (int Guardian, int Ability)[] CastleWardSkills = [(3, 16), (6, 13)];
    private static readonly (int Guardian, int Ability)[] CastleArmorySkills = [(3, 100)];
    private static readonly (int Guardian, int Ability)[] CastlePrisonDefenseSkills = [(6, 45), (6, 46), (5, 39)];
    private static readonly (int Guardian, int Ability)[] CastlePrisonEnduranceSkills = [(5, 40), (6, 1), (6, 39), (6, 40), (6, 60), (8, 6), (8, 54), (8, 55)];
    private static readonly IReadOnlySet<int> CastleWardGuardians = CastleWardSkills.Select(skill => skill.Guardian).ToHashSet();
    private static readonly IReadOnlySet<int> CastlePrisonDefenseGuardians = CastlePrisonDefenseSkills.Select(skill => skill.Guardian).ToHashSet();
    private static readonly IReadOnlySet<int> CastlePrisonEnduranceGuardians = CastlePrisonEnduranceSkills.Select(skill => skill.Guardian).ToHashSet();

    internal static bool CanTrainCastlePrisonEndurance(NativeCharacterVitals vitals)
    {
        var templates = vitals.ResolveGuardianForceTemplates();
        return CastlePrisonEnduranceSkills.All(skill => (vitals.GuardianForces[skill.Guardian].Flags & 1) != 0 &&
            (vitals.GuardianForces[skill.Guardian].HasLearnedAbility(skill.Ability) || templates[skill.Guardian].Any(ability => ability.Ability == skill.Ability && ability.SupportedCondition)));
    }

    private static string? CastleTrainingPortalPassage(GameWorld world, Func<string, bool> available, bool armor)
    {
        // NG-083: The desert platform is accessible only after the native return unlocks it.
        string[] routes = armor ? ["598:gateway:6", "598:line:13", "598:line-action:13"] : CanUseDesertTrainingPortal(world.Events.EventMemory)
            ? ["598:gateway:3", "598:line:16", "598:line-action:16"]
            : ["598:gateway:4", "598:line:7", "598:line-action:7"];
        return routes.FirstOrDefault(available) ??
            new[] { "598:line:8", "598:line:11", "598:line:14", "598:line:17" }.FirstOrDefault(available);
    }

    private static bool CanUseDesertTrainingPortal(NativeEventMemory memory) =>
        memory.Read(369, 1).Values is [int portals] && (portals & 16) != 0;

    private void FollowCastleWardTrainingWalk(WorldMapScene world, WorldState previous)
    {
        if (TryFollowCastlePrisonForest(world, previous))
        {
            return;
        }
        SaveLocationEntry();
        PlayerAction action;
        if (run.CastlePrisonSupportWorldCourse)
        {
            action = world.PlanAutoPlayEncounterTraining(!NeedsCastlePrisonSupportWorldCourse, CanUseDesertTrainingPortal(session.State.EventMemory));
        }
        else if (run.CastlePrisonArmorTraining)
        {
            if (castlePrisonArmorReturning != run.CastleWardTrainingComplete)
            {
                castlePrisonArmorReturning = run.CastleWardTrainingComplete;
                castlePrisonArmorRoute = null;
                castlePrisonArmorWaypoint = null;
            }
            castlePrisonArmorRoute ??= world.ReadAutoPlayPrisonArmorRoute(castlePrisonArmorReturning);
            action = world.PlanAutoPlayPrisonArmorTraining(castlePrisonArmorRoute, castlePrisonArmorReturning, ref castlePrisonArmorWaypoint);
        }
        else
        {
            action = world.PlanAutoPlayEncounterTraining(run.CastleWardTrainingComplete, CanUseDesertTrainingPortal(session.State.EventMemory));
        }
        PlayerActionResult movement = Apply(action);
        if (!movement.Accepted || movement.FramesAdvanced == 0)
        {
            throw new NotSupportedException($"The native training walk rejected ordinary movement: {movement.Detail}");
        }
        if (session.State.World is { } advanced && (advanced.X != previous.X || advanced.Z != previous.Z))
        {
            ResetIdleDeadline();
        }
    }

    private string? FindCastleArmoryPassage(GameWorld world, bool needsPreparation, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> available)
    {
        // NG-083: Use INF reachability for the authored key and guardian, and the original door interaction.
        int field = world.Events.FieldId;
        int keys = world.Events.EventMemory.Read(373, 1).RequireExact();
        bool hasArmoryKey = (keys & CastleArmoryKey) != 0;
        run.ArmoryPreparation = AdvanceArmoryPreparation(run.ArmoryPreparation, field, world.Events.Scene.PreviousFieldWord84, hasArmoryKey, needsPreparation);
        bool chandelierFalls = CastleChandelierCanFall(world);
        const byte preparationKeys = CastleArmoryKey | CastleChandelierFallen;
        if (field == 560 && run.ArmoryPreparation == CastleArmoryPreparation.Completed && (keys & preparationKeys) == preparationKeys &&
            session.InputConfiguration?.CommandRestrictions == byte.MaxValue &&
            world.Events.EventMemory.Read(374, 1).Values is [int doorsOpen] && (doorsOpen & CastleArmoryDoor) != 0 &&
            world.Events.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & (CastleCellarGuardianCleared | CastleArmoryGuardianCleared)) == 0 &&
            world.CanPrepareStrategicCellarLoadout() && world.ReadAutoPlayFieldProgramHash(576) == CastleHatchProgram &&
            world.ReadAutoPlayFieldProgramHash(592) == CastleCellarProgram)
        {
            // NG-083: The opened hatch permits another guardian while weapon-only combat needs better junctions.
            run.ArmoryPreparation = CastleArmoryPreparation.SeekingCellarPreparation;
        }
        if (field == 577 && chandelierFalls)
        {
            return targets.FirstOrDefault(target => target.DestinationField == 576 && available(target.CoverageId))?.CoverageId;
        }
        if (run.ArmoryPreparation is CastleArmoryPreparation.ReturningToBridge or CastleArmoryPreparation.SeekingCellarPreparation)
        {
            return CastleRecoveryExit(world, available);
        }
        if (run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared &&
            world.Events.EventMemory.Read(372, 1).Values is [int cleared] && (cleared & 8) == 0)
        {
            return field switch
            {
                576 => new[] { "576:line-action:8", "576:line:8" }.FirstOrDefault(available),
                592 => available("592:push:6") ? "592:push:6" : null,
                _ => CastleGatewayToward(world, 576, available)
            };
        }
        if (!hasArmoryKey)
        {
            if (world.Events.EventMemory.Read(376, 1).Values is not [0])
            {
                return null;
            }
            if (field == 561)
            {
                return available("561:talk:7") ? "561:talk:7" : null;
            }
            return CastleGatewayToward(world, 561, available);
        }
        if (field == 560)
        {
            return available("560:talk:6") ? "560:talk:6" : null;
        }
        if (field == 568 && world.Events.EventMemory.Read(374, 1).Values is [int doors] && (doors & CastleArmoryDoor) == 0)
        {
            return new[] { "568:line-action:9", "568:line:9" }.FirstOrDefault(available);
        }
        return CastleGatewayToward(world, 560, available);
    }

    private string? CastleRecoveryExit(GameWorld world, Func<string, bool> available)
    {
        if (world.Events.FieldId == 583 && world.ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram)
        {
            if (world.Events.EventMemory.Read(261, 1).Values is [int savePoint] && (savePoint & 1) == 0)
            {
                // NG-083: The native save-point choice offers a return to the exterior.
                return new[] { "583:line:11", "583:line-action:11" }.FirstOrDefault(available) ??
                    new[] { "583:line:6", "583:line-action:6" }.FirstOrDefault(available);
            }
            return new[] { "583:line:6", "583:line-action:6" }.FirstOrDefault(available);
        }
        if (world.Events.FieldId == 569)
        {
            return new[] { "569:line:11", "569:line:12", "569:line-action:11", "569:line-action:12" }.FirstOrDefault(available);
        }
        return CastleGatewayToward(world, 569, available);
    }

    private string? CastleCourtyardPassage(GameWorld world, Func<string, bool> available)
    {
        bool lowerHall = world.Events.PlayerActor is { Z: < 400 } || session.State.FieldArrival is { FieldId: 569, Triangle: 116 };
        return SelectCastleCourtyardPassage(world.Events.FieldId, lowerHall, available);
    }

    internal static string? SelectCastleCourtyardPassage(int field, bool lowerHall, Func<string, bool> available)
    {
        // NG-083: The closer upper landing loops back to the stairs. Only the lower landing reaches the corridor.
        return field switch
        {
            569 when lowerHall => Pick("569:gateway:5"),
            569 => Pick("569:gateway:2", "569:gateway:3", "569:gateway:1"),
            570 => Pick("570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4"),
            571 => Pick("571:gateway:1"),
            576 => Pick("576:gateway:1"),
            595 => Pick("595:gateway:2"),
            _ => null
        };

        string? Pick(params string[] targets) => targets.FirstOrDefault(available);
    }

    private string? CastleFinalPassage(GameWorld world, Func<string, bool> available)
    {
        // NG-083: The southern descent reaches the final readiness question even with seals remaining.
        return world.Events.FieldId switch
        {
            557 when world.Events.Scene.PreviousFieldWord84 == 585 && world.ReadAutoPlayFieldProgramHash(557) == CastleGalleryProgram &&
                available("557:gateway:1") => "557:gateway:1",
            566 => new[] { "566:line:6", "566:line-action:8", "566:line:8" }.FirstOrDefault(available),
            569 or 570 or 571 or 576 or 595 when world.ReadAutoPlayFieldProgramHash(569) == CastleGalleryHallProgram && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram =>
                CastleCourtyardPassage(world, available),
            583 => new[] { "583:line:9", "583:line-action:9" }.FirstOrDefault(available),
            _ => CastleGatewayToward(world, 566, available, finalApproach: true)
        };
    }

    private string? CastleGatewayToward(GameWorld world, int destination, Func<string, bool> available, bool finalApproach = false)
    {
        bool waterwayClosed = world.Events.EventMemory.Read(377, 1).Values is not [15] &&
            world.ReadAutoPlayFieldProgramHash(589) == CastleWaterwayProgram;
        // NG-083: The earned prison key, drainage and organ leave an alternate approach past the gallery.
        bool openedPrisonPassage = finalApproach && CastlePrisonReleasedResurrection(world) &&
            world.Events.EventMemory.Read(373, 1).Values is [int keys] && (keys & 8) != 0 &&
            world.Events.EventMemory.Read(374, 1).Values is [int doors] && (doors & 32) != 0 &&
            world.Events.EventMemory.Read(375, 1).Values is [int puzzles] && (puzzles & 2) != 0 &&
            world.Events.EventMemory.Read(377, 1).Values is [15] && world.ReadAutoPlayFieldProgramHash(589) == CastleWaterwayProgram;
        return world.FindAutoPlayGatewayToward(destination, 556, 595, available,
            (arrival, exit) => run.ContactInterruptions.Where(item => item.Source.FieldId == arrival.DestinationField &&
                item.Source.Story == 4050 && item.Source.Target.CoverageId == exit &&
                item.Source.PlayerPosition.Triangle == arrival.DestinationTriangle &&
                item.Source.PlayerPosition.X == arrival.DestinationX && item.Source.PlayerPosition.Y == arrival.DestinationY)
                .Select(item => item.Source.Target.Id).Distinct().Take(2).Count() >= 2,
            !finalApproach && CastleChandelierCanFall(world) ? [(577, 576)] : [], (source, gateway) =>
                (!waterwayClosed || source != 589 || gateway.DestinationField != 590) &&
                (!finalApproach || gateway.DestinationField != (openedPrisonPassage ? 557 : 572)));
    }

    private static bool CastleChandelierCanFall(GameWorld world) =>
        world.Events.EventMemory.Read(370, 1).Values is [int reservePosition] && reservePosition != 8 &&
        world.ReadAutoPlayFieldProgramHash(577) == CastleChandelierProgram;

    internal static CastleRecoveryVisit? AdvanceCastleRecovery(CastleRecoveryVisit? previous, byte releasedSeals, int field, int? previousField, bool needsRecovery, bool needsAntechamberRecovery = false, bool needsFinalReserves = false)
    {
        if (previous is { ReturnedInside: false })
        {
            return field == 569 && previousField == 596 ? previous with { ReturnedInside = true } : previous;
        }
        if (field == 583 && needsFinalReserves && (previous is not { ForFinalReserves: true } || previous.ReleasedSeals != releasedSeals))
        {
            return new(releasedSeals, false, FromFinalAntechamber: true, ForFinalReserves: true);
        }
        if (field == 583 && needsAntechamberRecovery && (previous is not { FromFinalAntechamber: true } || previous.ReleasedSeals != releasedSeals))
        {
            return new(releasedSeals, false, FromFinalAntechamber: true);
        }
        if (field is >= 556 and <= 595 && needsRecovery && releasedSeals != 0 && previous?.ReleasedSeals != releasedSeals)
        {
            return new(releasedSeals, false);
        }
        return previous;
    }

    internal static CastleArmoryPreparation AdvanceArmoryPreparation(CastleArmoryPreparation phase, int field, int? previousField, bool hasKey, bool needsPreparation)
    {
        if (phase == CastleArmoryPreparation.ReturningToBridge && field == 569 && previousField == 596)
        {
            return CastleArmoryPreparation.Completed;
        }
        return phase == CastleArmoryPreparation.None && hasKey && needsPreparation
            ? CastleArmoryPreparation.ReturningToBridge : phase;
    }
}
