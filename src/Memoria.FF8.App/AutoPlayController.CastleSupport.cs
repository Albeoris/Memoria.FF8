using System.Numerics;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    public bool CastlePrisonSupportWorldCourse { get; set; }
    public bool CastlePrisonSupportAlternateForest { get; set; }
    public bool CastlePrisonSupportMountedTravel { get; set; }
    public bool CastlePrisonSupportArmorShore { get; set; }
    public bool CastlePrisonSupportArmorGroundReached { get; set; }
    public bool CastlePrisonSupportArmorReturn { get; set; }
    public bool CastlePrisonBahamutReturned { get; set; }
    public bool CastlePrisonLoadoutPrepared { get; set; }
    public int CastlePrisonSupportArmorReturnLeg { get; set; }
    public int CastlePrisonSupportMountedLeg { get; set; }
}

internal sealed partial class AutoPlayController
{
    private const int PrisonSupportMember = 4;
    private const int RecoverTraining = 1;
    private const string CastleSupportBridgeProgram = "BF9C46F332AB39157B5819688D87928E411760078252A153E2D0793979F2695F";
    private static readonly byte[] PrisonSupportParty = [0, 1, PrisonSupportMember];
    private bool castleSupportSouth = true;

    private const int PrisonSupportExperienceTarget = 45000;
    private const int PrisonTravelGuardian = 5;
    private const int PrisonTravelAbility = 80;
    private const string CastleSupportSanctuaryProgram = "E6C7FA694153900C7069A72DE5ADA9E884CB998FD40C5EEFB141EA9E8454D274";
    private const string CastleSupportForestProgram = "F2F1602E66EF03B4560EE014011D5AD251027BA1F93CF3D31F40890BFDB22550";

    private bool NeedsCastlePrisonSupportWorldCourse => session.State.CharacterVitals is { } vitals &&
        (vitals.Records[PrisonSupportMember].Experience < PrisonSupportExperienceTarget ||
            vitals.GuardianForceAbilities(PrisonTravelGuardian).Any(ability => ability is { Ability: PrisonTravelAbility, Learned: false }));

    private bool PrepareCastlePrisonSupportWorldCourse(GameWorld world)
    {
        if (StopBeforeBattleFormation != 441 || !StrategicCombatEnabled || !run.CastlePrisonArmorTraining || !HasCastlePrisonSupportParty ||
            ReadStoryWord(session.State) != 4050 || WantsCastlePrisonSupportCourse)
        {
            return false;
        }
        if (!run.CastlePrisonSupportWorldCourse && !run.CastlePrisonSupportArmorReturn && !WantsCastlePrisonSupportRecovery && world.Events.FieldId is >= 556 and < 596 and not 572 &&
            NeedsCastlePrisonSupportWorldCourse)
        {
            run.CastlePrisonSupportWorldCourse = true;
        }
        if (!run.CastlePrisonSupportWorldCourse)
        {
            return false;
        }
        if (world.Events.FieldId == 290 && world.ReadAutoPlayFieldProgramHash(290) == CastleSupportSanctuaryProgram)
        {
            run.CastlePrisonSupportAlternateForest = true;
        }
        if (run.CastlePrisonSupportArmorReturn && session.State.Scene == SceneKind.Field && world.Events.FieldId == 596)
        {
            if (world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true) || world.TryPrepareStrategicPrisonMedicine())
            {
                return true;
            }

            run.CastlePrisonSupportWorldCourse = false;
            return false;
        }

        if (!run.CastlePrisonSupportAlternateForest && !NeedsCastlePrisonSupportWorldCourse && session.State.Scene == SceneKind.Field && world.Events.FieldId == 596)
        {
            run.CastlePrisonSupportWorldCourse = false;
            return false;
        }
        if (session.State.Scene != SceneKind.WorldMap || world.WorldScene is not { CurrentDialogue: null, State.DrawPoint: null } || world.HasPendingBattle)
        {
            return false;
        }
        if (run.CastlePrisonSupportArmorShore && world.WorldScene.State.NativeFootRuntime is not null)
        {
            if (world.TryTeachStrategicPrisonArmor())
            {
                return true;
            }
            if (!run.CastlePrisonSupportArmorReturn && world.HasStrategicPrisonArmor())
            {
                run.CastlePrisonSupportArmorReturn = true;
                castlePrisonMountedRoute = null;
                castlePrisonMountedWaypoint = 0;
            }
        }

        if (world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
        {
            return true;
        }
        if (session.State.CharacterVitals is { } vitals && vitals.GuardianForces[PrisonTravelGuardian] is { HitPoints: > 0, Learning: not PrisonTravelAbility } &&
            vitals.GuardianForceAbilities(PrisonTravelGuardian).Any(ability => ability is { Ability: PrisonTravelAbility, Learned: false }))
        {
            return Apply(new(PlayerActionKind.SelectGuardianForceLearning, PrisonTravelGuardian, Text: FormattableString.Invariant($"{PrisonTravelAbility}"))).Accepted;
        }
        return false;
    }

    private string? CastlePrisonSupportWorldPassage(GameWorld world, Func<string, bool> available)
    {
        return world.Events.FieldId switch
        {
            596 when available("596:gateway:0") => "596:gateway:0",
            598 when run.CastlePrisonSupportAlternateForest => new[] { "598:gateway:5", "598:line:10", "598:line-action:10", "598:line:8", "598:line-action:8" }.FirstOrDefault(available),
            598 when NeedsCastlePrisonSupportWorldCourse => CastleTrainingPortalPassage(world, available, armor: false),
            598 => new[] { "598:gateway:0", "598:gateway:1", "598:line:8", "598:line-action:8", "598:line:17", "598:line-action:17" }.FirstOrDefault(available),
            969 => new[] { "969:gateway:0", "969:gateway:1" }.FirstOrDefault(available),
            292 when world.ReadAutoPlayFieldProgramHash(292) == CastleSupportForestProgram => world.Events.EventMemory.Read(621, 1).Values is [>= 32]
                ? available("292:talk:9") ? "292:talk:9" : null
                : available("292:talk:10") ? "292:talk:10" : null,
            _ => CastlePrisonSupportPassage(world, available)
        };
    }

    private WorldTerrainRoute? castlePrisonForestRoute;
    private int castlePrisonForestWaypoint;

    private bool TryFollowCastlePrisonForest(WorldMapScene world, WorldState previous)
    {
        if (!run.CastlePrisonSupportWorldCourse || previous.NativeFootRuntime is not { EntityType: 0 or 1 })
        {
            return false;
        }
        bool grandidi = previous.X is >= 92_000 and <= 114_000 && previous.Z is >= -52_000 and <= -30_000;
        bool serengetti = previous.X is >= 5_000 and <= 25_000 && previous.Z is >= 19_000 and <= 43_000;
        bool alternate = run.CastlePrisonSupportAlternateForest;
        if (!(grandidi || alternate && serengetti))
        {
            return false;
        }
        PlayerAction action;
        if (grandidi && alternate)
        {
            castlePrisonForestRoute = null;
            castlePrisonForestWaypoint = 0;
            action = world.PlanAutoPlayEncounterTraining(completed: true, desertPortal: false);
        }
        else
        {
            castlePrisonForestRoute ??= world.ReadAutoPlayChocoboForestRoute(alternate);
            action = world.PlanAutoPlayChocoboForestWalk(castlePrisonForestRoute, ref castlePrisonForestWaypoint);
        }
        SaveLocationEntry();
        PlayerActionResult result = Apply(action);
        if (!result.Accepted || result.FramesAdvanced == 0)
        {
            throw new NotSupportedException($"The original forest approach rejected ordinary foot movement: {result.Detail}");
        }
        if (session.State.World is { } advanced && (advanced.X != previous.X || advanced.Z != previous.Z))
        {
            ResetIdleDeadline();
        }
        return true;
    }

    private WorldTerrainRoute? castlePrisonMountedRoute;
    private int castlePrisonMountedWaypoint;
    private WorldPrisonArmorRoute? castlePrisonShoreRoute;
    private int? castlePrisonShoreWaypoint;
    private int castlePrisonArmorDismountAttempts;

    // NG-083: These corridor points bound local terrain searches from the ordinary mounted forest exit.
    private static readonly (int X, int Z)[] CastlePrisonMountedCorridor =
    [
        (14_528, 21_184), (12_096, 24_896), (6_976, 25_920), (6_976, 32_064),
        (10_688, 34_496), (10_688, 40_640), (10_688, 46_784), (6_336, 48_576),
        (3_008, 51_392), (-64, 54_464), (-5_696, 54_976), (-9_152, 57_664),
        (-11_968, 60_992), (-14_912, 64_192), (-17_472, 61_376), (-20_544, 62_912),
        (-18_624, 67_136), (-14_016, 68_672), (-7_872, 68_672), (-4_928, 71_872),
        (704, 72_384), (6_848, 72_384), (12_480, 72_896), (18_624, 72_896),
        (23_616, 71_744), (28_608, 70_592), (31_552, 69_184), (35_776, 67_264),
        (39_104, 64_448), (41_920, 61_120), (41_920, 54_976), (41_920, 49_088)
    ];

    // NG-083: The eastern shore and world43 share the selected, ordinary walking component.
    private static readonly (int X, int Z)[] CastlePrisonArmorReturnCorridor =
    [
        (44_992, 67_136), (42_944, 68_672), (41_152, 66_624), (38_336, 65_600),
        (39_744, 63_168), (40_768, 60_864), (38_848, 58_944), (37_056, 56_896),
        (35_776, 54_336), (35_776, 50_496), (35_648, 46_784)
    ];

    private bool TryFollowCastlePrisonMountedTravel(WorldMapScene world, WorldState previous, bool releaseConfirm)
    {
        if (!run.CastlePrisonSupportWorldCourse || !run.CastlePrisonSupportAlternateForest ||
            ReadStoryWord(session.State) != 4050 || previous.NativeChocoboRuntime is null && !run.CastlePrisonSupportMountedTravel)
        {
            return false;
        }
        run.CastlePrisonSupportMountedTravel = true;
        PlayerAction action;
        bool shoreDismount = false;
        if (previous.NativeChocoboRuntime is not null)
        {
            if (previous.ChocoboDismount is not null)
            {
                action = new(PlayerActionKind.Wait);
            }
            else if (castlePrisonArmorDismountAttempts < 4 && previous.GroundType == 7 &&
                previous.X is >= 37_000 and <= 37_500 && previous.Z is >= 65_500 and <= 66_200)
            {
                if (!releaseConfirm)
                {
                    castlePrisonArmorDismountAttempts++;
                }
                shoreDismount = true;
                action = new(releaseConfirm ? PlayerActionKind.Wait : PlayerActionKind.Confirm);
            }

            else
            {
                int leg = run.CastlePrisonSupportMountedLeg;
                while (leg < CastlePrisonMountedCorridor.Length && IsNear(CastlePrisonMountedCorridor[leg]))
                {
                    run.CastlePrisonSupportMountedLeg = ++leg;
                    castlePrisonMountedRoute = null;
                    castlePrisonMountedWaypoint = 0;
                }
                if (leg < CastlePrisonMountedCorridor.Length)
                {
                    castlePrisonMountedRoute ??= world.ReadAutoPlayMountedRoute(CastlePrisonMountedCorridor[leg]);
                    action = world.PlanAutoPlayChocoboForestWalk(castlePrisonMountedRoute, ref castlePrisonMountedWaypoint);
                }
                else
                {
                    shoreDismount = true;
                    action = new(releaseConfirm ? PlayerActionKind.Wait : PlayerActionKind.Confirm);
                }
            }
        }
        else if (previous.NativeFootRuntime is not null && (run.CastlePrisonSupportArmorShore ||
            previous.X is >= 43_800 and <= 48_400 && previous.Z is >= 65_000 and <= 69_000))
        {
            run.CastlePrisonSupportArmorShore = true;
            if (run.CastlePrisonSupportArmorReturn)
            {
                int leg = run.CastlePrisonSupportArmorReturnLeg;
                while (leg < CastlePrisonArmorReturnCorridor.Length && IsNear(CastlePrisonArmorReturnCorridor[leg]))
                {
                    run.CastlePrisonSupportArmorReturnLeg = ++leg;
                    castlePrisonMountedRoute = null;
                    castlePrisonMountedWaypoint = 0;
                }
                if (leg < CastlePrisonArmorReturnCorridor.Length)
                {
                    castlePrisonMountedRoute ??= world.ReadAutoPlayShoreFootRoute(CastlePrisonArmorReturnCorridor[leg]);
                    action = world.PlanAutoPlayChocoboForestWalk(castlePrisonMountedRoute, ref castlePrisonMountedWaypoint);
                }
                else
                {
                    action = world.PlanAutoPlayEncounterTraining(completed: true, desertPortal: true);
                }
            }
            else if (!run.CastlePrisonSupportArmorGroundReached && !IsNear((44_928, 67_072)))
            {
                castlePrisonMountedRoute ??= world.ReadAutoPlayShoreFootRoute((44_928, 67_072), approach: true);
                action = world.PlanAutoPlayChocoboForestWalk(castlePrisonMountedRoute, ref castlePrisonMountedWaypoint);
            }

            else
            {
                run.CastlePrisonSupportArmorGroundReached = true;
                castlePrisonShoreRoute ??= world.ReadAutoPlayPrisonArmorRoute(seaside: true);
                action = world.PlanAutoPlayPrisonArmorTraining(castlePrisonShoreRoute, returning: false, ref castlePrisonShoreWaypoint);
            }
        }

        else
        {
            return false;
        }

        SaveLocationEntry();
        PlayerActionResult result = Apply(action);
        if (!result.Accepted || result.FramesAdvanced == 0)
        {
            throw new NotSupportedException($"The original mounted travel control was rejected: {result.Detail}");
        }
        if (shoreDismount && session.State.World?.ChocoboDismount is not null)
        {
            run.CastlePrisonSupportArmorShore = true;
            castlePrisonMountedRoute = null;
            castlePrisonMountedWaypoint = 0;
        }

        if (session.State.World is { } advanced && (advanced.X != previous.X || advanced.Z != previous.Z ||
            advanced.ChocoboDismount != previous.ChocoboDismount || advanced.NativeRagnarokRuntime?.Transfer != previous.NativeRagnarokRuntime?.Transfer))
        {
            ResetIdleDeadline();
        }
        return true;

        bool IsNear((int X, int Z) point)
        {
            return Math.Abs(previous.X - point.X) <= 64 && Math.Abs(previous.Z - point.Z) <= 64;
        }
    }

    private int? CastlePrisonSupportChocoboChoice(GameWorld world, DialogueState dialogue)
    {
        if (!run.CastlePrisonSupportWorldCourse || world.Events.FieldId != 292 || world.ReadAutoPlayFieldProgramHash(292) != CastleSupportForestProgram)
        {
            return null;
        }
        // NG-083: The sanctuary cannot supply the first bird; the selected Solitude forest offers its ordinary paid catch.
        return dialogue switch
        {
            { Channel: 0, ObjectId: 10, ScriptId: 79, Operation: 2663, MessageId: 17, FirstChoice: 2, LastChoice: 3 } => 2,
            { Channel: 0, ObjectId: 10, ScriptId: 79, Operation: 2687, MessageId: 18, FirstChoice: 3, LastChoice: 4 } => 3,
            { Channel: 0, ObjectId: 10, ScriptId: 79, Operation: 2717, MessageId: 20, FirstChoice: 3, LastChoice: 4 } => 3,
            { Channel: 0, ObjectId: 6, ScriptId: 49, Operation: 845 or 880 or 915 or 950, MessageId: 16, FirstChoice: 1, LastChoice: 4 } => 3,
            { Channel: 0, ObjectId: 10, ScriptId: 81, Operation: 2955, MessageId: 37, FirstChoice: 3, LastChoice: 4 } => 3,
            { Channel: 1, ObjectId: 9, ScriptId: 70, Operation: 1479, MessageId: 56, FirstChoice: 0, LastChoice: 1 } => 0,
            _ => null
        };
    }

    private bool TryDriveCastlePrisonChocoboForest(GameWorld world)
    {
        EventEngine events = world.Events;
        if (!run.CastlePrisonSupportWorldCourse || events.FieldId != 292 || world.ReadAutoPlayFieldProgramHash(292) != CastleSupportForestProgram ||
            !events.IsUserControlEnabled || events.CurrentDialogue is not null || events.EventMemory.Read(621, 1).Values is not [2] ||
            events.EventMemory.Read(1037, 1).Values is not [1])
        {
            return false;
        }
        NativeInputConfiguration input = session.State.InputConfiguration ?? throw new NotSupportedException("The selected forest requires its retained field input mapping.");
        Apply(new(PlayerActionKind.FieldButtons, input.RawForMappedPulse(128)));
        try
        {
            for (int callback = 0; callback < 60 && events.IsUserControlEnabled && events.CurrentDialogue is null; callback++)
            {
                AdvanceInputFrame(world);
            }
        }
        finally
        {
            Apply(new(PlayerActionKind.FieldButtons, 0));
        }
        if (events.IsUserControlEnabled && events.CurrentDialogue is null)
        {
            throw new NotSupportedException("The selected forest whistle did not admit its native menu.");
        }
        ResetIdleDeadline();
        return true;
    }

    private const string DeepSeaExteriorProgram = "FAE0552E728EAE4EB61C802261549673BC47FC28527C3CF114482323333A8D2C";
    private const string DeepSeaCoreProgram = "D30B8B40DE88610D5A9AEB010ED1B9B7ABC4A109A9F4D2D34705E5975F3F6263";

    private const string DeepSeaCompletedProgram = "1F8FE20722B452E2C10B31199DA5E5A022FB7EE526F41509C6CF3435D1BC62D7";
    private const int PrisonBahamutGuardian = 12;
    private const int PrisonAutoProtectAbility = 70;
    private bool HasCastlePrisonBahamut => session.State.CharacterVitals?.GuardianForces[PrisonBahamutGuardian] is { Flags: var flags } && (flags & 1) != 0;
    private bool HasCastlePrisonAutoProtect => session.State.CharacterVitals?.GuardianForces[PrisonBahamutGuardian].HasLearnedAbility(PrisonAutoProtectAbility) == true;

    private int? CastlePrisonBahamutChoice(GameWorld world, DialogueState dialogue)
    {
        if (!WantsCastlePrisonBahamut)
        {
            return null;
        }
        // NG-083: The mouth and blue core accept their original displayed AASK rows.
        return (world.Events.FieldId, dialogue) switch
        {
            (848, { Channel: 0, ObjectId: 0, ScriptId: 4, Operation: 48, MessageId: 9, FirstChoice: 3, LastChoice: 4 }) when world.ReadAutoPlayFieldProgramHash(848) == DeepSeaExteriorProgram => 3,
            (848, { Channel: 0, ObjectId: 0, ScriptId: 4, Operation: 79, MessageId: 14, FirstChoice: 3, LastChoice: 4 }) when world.ReadAutoPlayFieldProgramHash(848) == DeepSeaExteriorProgram => 3,
            (846, { Channel: 2, ObjectId: 11, ScriptId: 110, Operation: 1008, MessageId: 20, FirstChoice: 1, LastChoice: 1 }) when world.ReadAutoPlayFieldProgramHash(846) == DeepSeaCoreProgram => 1,
            (846, { Channel: 2, ObjectId: 11, ScriptId: 110, Operation: 1045, MessageId: 21, FirstChoice: 1, LastChoice: 2 }) when world.ReadAutoPlayFieldProgramHash(846) == DeepSeaCoreProgram => 2,
            (846, { Channel: 2, ObjectId: 11, ScriptId: 110, Operation: 1103, MessageId: 22, FirstChoice: 1, LastChoice: 3 }) when world.ReadAutoPlayFieldProgramHash(846) == DeepSeaCoreProgram => 3,
            _ => null
        };
    }

    private bool WantsCastlePrisonBahamut =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonSupportArmorReturn &&
        ReadStoryWord(session.State) == 4050 && !run.CastlePrisonBahamutReturned;

    private bool WantsCastlePrisonLoadout =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonBahamutReturned &&
        !run.CastlePrisonLoadoutPrepared && HasCastlePrisonSupportParty && ReadStoryWord(session.State) == 4050;

    private bool TryPrepareCastlePrisonLoadout(GameWorld world)
    {
        if (!WantsCastlePrisonLoadout || world.Events.FieldId != 596 || world.ReadAutoPlayFieldProgramHash(596) != CastleSupportBridgeProgram ||
            world.HasPendingBattle || !world.Events.CanOpenFieldMenu || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None)
        {
            return false;
        }
        if (world.TryPrepareStrategicPrisonLoadout() || world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
        {
            return true;
        }
        run.CastlePrisonLoadoutPrepared = true;
        return false;
    }

    private bool TryPrepareCastlePrisonBahamut(GameWorld world)
    {
        if (!WantsCastlePrisonBahamut || !HasCastlePrisonBahamut || world.HasPendingBattle ||
            session.State.CharacterVitals is not { } vitals || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.Scene == SceneKind.WorldMap && world.WorldScene is not { CurrentDialogue: null, State.NativeFootRuntime: not null } ||
            session.State.Scene == SceneKind.Field && !world.Events.CanOpenFieldMenu)
        {
            return false;
        }
        int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << PrisonBahamutGuardian) != 0);
        if (owner != 0 && Apply(owner < 0
            ? new(PlayerActionKind.JunctionGuardianForce, 0, Text: FormattableString.Invariant($"{PrisonBahamutGuardian}"))
            : new(PlayerActionKind.ReassignGuardianForce, 0, Text: FormattableString.Invariant($"{PrisonBahamutGuardian}"), Quantity: owner)).Accepted)
        {
            return true;
        }
        if (!HasCastlePrisonAutoProtect && vitals.GuardianForces[PrisonBahamutGuardian].Learning != PrisonAutoProtectAbility &&
            Apply(new(PlayerActionKind.SelectGuardianForceLearning, PrisonBahamutGuardian, Text: FormattableString.Invariant($"{PrisonAutoProtectAbility}"))).Accepted &&
            session.State.CharacterVitals?.GuardianForces[PrisonBahamutGuardian].Learning == PrisonAutoProtectAbility)
        {
            return true;
        }
        if (HasCastlePrisonAutoProtect && session.State.Scene == SceneKind.Field && world.Events.FieldId == 596)
        {
            uint abilities = vitals.Records[0].Junction.Abilities;
            int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(0)).ToArray();
            if (!slots.Any(slot => (byte)(abilities >> (8 * slot)) == PrisonAutoProtectAbility))
            {
                int slot = slots.FirstOrDefault(slot => (byte)(abilities >> (8 * slot)) is 0 or 74, -1);
                if (slot >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, 0, Text: FormattableString.Invariant($"{PrisonAutoProtectAbility}"), Quantity: slot)).Accepted)
                {
                    return true;
                }
            }
            if (world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
            {
                return true;
            }
            run.CastlePrisonBahamutReturned = true;
        }
        return false;
    }

    private WorldTerrainRoute? castlePrisonShipRoute;
    private int castlePrisonShipWaypoint;
    private bool castlePrisonShipApproached;
    private int castlePrisonCactuarEndpoint;

    private bool TryFollowCastlePrisonBahamutFlight(WorldMapScene world, WorldState previous, bool releaseConfirm)
    {
        if (!WantsCastlePrisonBahamut || previous.NativeRagnarokRuntime is not { } ship)
        {
            return false;
        }
        PlayerAction? action;
        if (HasCastlePrisonBahamut)
        {
            if (previous.NativeFootRuntime is not null && previous.X is >= 49_000 and <= 53_000 && previous.Z is >= 57_500 and <= 60_000)
            {
                action = HasCastlePrisonAutoProtect
                    ? world.PlanAutoPlayRagnarokFlight(releaseConfirm, plannedLanding: (33_792, 46_080, 0))
                    : world.PlanAutoPlayCactuarCourse(ref castlePrisonCactuarEndpoint);
            }
            else if (HasCastlePrisonAutoProtect && previous.NativeFootRuntime is not null && previous.X is >= 33_500 and <= 34_900 && previous.Z is >= 45_800 and <= 47_100)
            {
                action = previous.Z < 46_784 ? world.PlanAutoPlayCactuarReturnApproach() : world.PlanAutoPlayEncounterTraining(completed: true, desertPortal: true);
            }
            else
            {
                action = world.PlanAutoPlayRagnarokFlight(releaseConfirm,
                    plannedLanding: HasCastlePrisonAutoProtect ? (33_792, 46_080, 0) : (49_792, 58_496, 0));
            }
        }
        else
        {
            if (previous.NativeFootRuntime is not null && !castlePrisonShipApproached)
            {
                // NG-083: The desert portal and the original parked object share a walkable shore.
                if (Math.Abs(previous.X - 41_920) <= 64 && Math.Abs(previous.Z - 49_088) <= 64 ||
                    ship.BroadContact == ship.Allocation.RagnarokIndex)
                {
                    castlePrisonShipApproached = true;
                }
                else
                {
                    castlePrisonShipRoute ??= world.ReadAutoPlayShoreFootRoute((41_920, 49_088), approach: true);
                }
            }
            action = previous.NativeFootRuntime is not null && !castlePrisonShipApproached && castlePrisonShipRoute is { } approach
                ? world.PlanAutoPlayChocoboForestWalk(approach, ref castlePrisonShipWaypoint)
                : world.PlanAutoPlayRagnarokFlight(releaseConfirm, deepSea: true);
        }
        if (action is null)
        {
            return false;
        }
        SaveLocationEntry();
        PlayerActionResult result = Apply(action);
        if (!result.Accepted || result.FramesAdvanced == 0)
        {
            throw new NotSupportedException($"The original Deep Sea travel control was rejected: {result.Detail}");
        }
        if (session.State.World is { } advanced && (advanced.X != previous.X || advanced.Z != previous.Z ||
            advanced.BodyYaw != previous.BodyYaw || advanced.NativeHeight != previous.NativeHeight))
        {
            ResetIdleDeadline();
        }
        return true;
    }

    private bool WantsCastlePrisonSupportCourse =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonArmorTraining &&
        ReadStoryWord(session.State) == 4050 && session.State.CharacterVitals?.GuardianForces[7].HasLearnedAbility(19) == true &&
        session.State.LimitProgress is { } limits && (limits.AngeloFlags & (1 << RecoverTraining)) == 0;

    private bool WantsCastlePrisonSupportRecovery =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonArmorTraining &&
        ReadStoryWord(session.State) == 4050 && session.State.LimitProgress is { } limits && (limits.AngeloFlags & (1 << RecoverTraining)) != 0 &&
        session.State.CharacterVitals is { } vitals && (vitals.Records[PrisonSupportMember].Status & 1) != 0 &&
        (vitals.GetBattlePartyRows(3).Contains((byte)PrisonSupportMember) || vitals.JunctionPartyBackup.Skip(3).Contains((byte)PrisonSupportMember));

    private bool HasCastlePrisonSupportParty => session.State.CharacterVitals?.GetBattlePartyRows(3).Order().SequenceEqual(PrisonSupportParty) == true;

    private string? CastlePrisonSupportPassage(GameWorld world, Func<string, bool> available)
    {
        int field = world.Events.FieldId;
        if (WantsCastlePrisonSupportRecovery)
        {
            // NG-083: The eastern station can perform its authored recovery when both teams arrive.
            return field switch
            {
                585 => Pick("585:line:7", "585:line-action:7"),
                569 when world.Events.PlayerActor is { Z: -3 } => Pick("569:gateway:3"),
                570 => Pick("570:gateway:6"),
                582 => Pick("582:gateway:0"),
                557 => Pick("557:gateway:2"),
                _ => CastleGatewayToward(world, 585, available, finalApproach: true)
            };
        }
        if (HasCastlePrisonSupportParty)
        {
            return field switch
            {
                569 when world.Events.PlayerActor is { Z: < 400 } || session.State.FieldArrival is { FieldId: 569, Triangle: 116 } =>
                    CastleRecoveryExit(world, available) ?? Pick("569:gateway:5"),
                569 => Pick("569:gateway:1", "569:gateway:3", "569:gateway:2"),
                570 => Pick("570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4"),
                571 => Pick("571:gateway:0"),
                _ => CastleRecoveryExit(world, available)
            };
        }
        // NG-083: The second team must reach the same native switch station before rearrangement.
        return field switch
        {
            582 => Pick("582:line:8", "582:line-action:8"),
            570 => Pick("570:gateway:6"),
            _ => CastleUpperHallApproach(world, available) ?? CastleGatewayToward(world, 582, available, finalApproach: true)
        };

        string? Pick(params string[] targets) => targets.FirstOrDefault(available);
    }

    private int? CastlePrisonSupportChoice(GameWorld world, DialogueState dialogue)
    {
        if (WantsCastlePrisonSupportRecovery && world.Events.FieldId == 585 &&
            world.ReadAutoPlayFieldProgramHash(585) == CastleArmorySwitchProgram &&
            dialogue is { Channel: 0, FirstChoice: 1, LastChoice: 3, ObjectId: 7, ScriptId: 47, Operation: 265, MessageId: 3 })
        {
            return HasCastlePrisonSupportParty && world.Events.EventMemory.Read(370, 1).Values is [5] ? 2 : 1;
        }
        if (!WantsCastlePrisonSupportCourse || world.Events.FieldId != 582 || world.ReadAutoPlayFieldProgramHash(582) != CastleGallerySwitchProgram ||
            dialogue is not { Channel: 0, FirstChoice: 1, LastChoice: 3, ObjectId: 8, ScriptId: 67, Operation: 452, MessageId: 4 })
        {
            return null;
        }
        byte[] active = session.State.CharacterVitals!.GetBattlePartyRows(3);
        int station = world.Events.EventMemory.Read(370, 1).RequireExact();
        return active.Order().SequenceEqual((byte[])[0, 1, 2]) && station == 6 ? 2 : HasCastlePrisonSupportParty ? 3 : 1;
    }

    private PlayerAction? PlanCastlePrisonSupportParty(NativePartyMenuState menu)
    {
        if (!WantsCastlePrisonSupportCourse ||
            menu is not { Kind: NativeFieldMenuKind.PartySelection, Phase: NativePartyMenuPhase.Active, FieldId: 582, ProgramHash: CastleGallerySwitchProgram,
                ObjectId: 8, ScriptId: 67, Operation: 583, TemporaryCombatParty: { Length: 3 } party, TemporaryReserveParty: { Length: 8 } reserve })
        {
            return null;
        }
        int member = PrisonSupportParty.Select(row => (int)row).FirstOrDefault(row => !party.Contains((byte)row), -1);
        if (member < 0)
        {
            return new(PlayerActionKind.Confirm);
        }
        if (!reserve.Contains((byte)member) || (menu.EligibleMask & (1 << member)) == 0 || (menu.LockedMask & (1 << member)) != 0)
        {
            throw new NotSupportedException("The selected castle party menu does not offer a required member.");
        }
        if (menu.SelectedPartySlot is not null)
        {
            return new(PlayerActionKind.SelectPartyMember, member);
        }
        int slot = Enumerable.Range(0, party.Length).FirstOrDefault(index => party[index] == byte.MaxValue ||
            !PrisonSupportParty.Contains(party[index]) && (menu.LockedMask & (1 << party[index])) == 0, -1);
        return slot >= 0 ? new(PlayerActionKind.SelectPartySlot, slot) : throw new NotSupportedException("The selected castle party menu has no exchangeable slot.");
    }

    private bool TryPrepareCastlePrisonSupportBattle(GameWorld world)
    {
        if (StopBeforeBattleFormation != 441 || !HasCastlePrisonSupportParty || !run.CastlePrisonArmorTraining || run.CastlePrisonLoadoutPrepared || WantsCastlePrisonSupportCourse ||
            WantsCastlePrisonSupportRecovery || world.Events.FieldId is not (585 or 568) || !world.Events.CanOpenFieldMenu || world.HasPendingBattle)
        {
            return false;
        }
        return world.TryPrepareStrategicPrisonSupportBattle() || world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true);
    }

    private bool TryDriveCastlePrisonSupportCourse(GameWorld world)
    {
        EventEngine events = world.Events;
        if (!WantsCastlePrisonSupportCourse || !HasCastlePrisonSupportParty || events.FieldId != 596 ||
            world.ReadAutoPlayFieldProgramHash(596) != CastleSupportBridgeProgram || !events.CanOpenFieldMenu ||
            session.InputConfiguration?.CommandSeals != NativeCommandSeal.None || events.PlayerActor is not { } player ||
            events.Scene.NativePlayerPosition is not { } position)
        {
            return false;
        }
        NativeLimitProgress limits = session.State.LimitProgress!;
        if ((limits.PetPalsFlags.GetValueOrDefault() & (1 << RecoverTraining)) == 0)
        {
            if (!Apply(new(PlayerActionKind.ReadMagazinePage, 190, Quantity: 34)).Accepted)
            {
                throw new NotSupportedException("The unsealed bridge menu did not admit the owned Angelo Recover training page.");
            }
            return true;
        }
        if (limits.TrainingSelection != RecoverTraining)
        {
            session.SelectAngeloLearning(RecoverTraining);
            return true;
        }
        if (world.TryPrepareStrategicPrisonSupportJunctions() || world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
        {
            return true;
        }
        // NG-083: The bridge's middle strip is clear of the two authored field exits.
        if (player.Y >= -350 || player.Y <= -1250)
        {
            castleSupportSouth = player.Y >= -350;
        }
        Vector2 direction = Vector2.Normalize(new Vector2(Math.Clamp((32 - player.X) / 80, -1, 1), castleSupportSouth ? -1 : 1));
        if (!events.ProbeAutoPlayMovement(position, player.WalkmeshTriangle, direction).Accepted)
        {
            throw new NotSupportedException("The native bridge did not admit the support training walk.");
        }
        Vector2 axes = events.AutoPlayMovementAxes(direction);
        Apply(new(PlayerActionKind.Move, Horizontal: axes.X, Vertical: axes.Y));
        ResetIdleDeadline();
        return true;
    }
}
