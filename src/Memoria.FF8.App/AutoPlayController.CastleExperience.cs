using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    public bool CastlePrisonExperienceReachedIsland { get; set; }
    public bool CastlePrisonExperienceReturned { get; set; }
    public bool CastlePrisonMedicinePrepared { get; set; }
    public bool CastlePrisonCactuarPrepared { get; set; }
}

internal sealed partial class AutoPlayController
{
    private const int PrisonExperienceSquallTarget = 98_000;
    private const int PrisonExperienceRinoaTarget = 55_000;
    private const int PrisonCactuarGuardian = 13;
    private const int PrisonAutoPotionAbility = 74;
    private static readonly (int X, int Z, int Yaw) HeavenLanding = (102_059, -53_419, 0);
    private static readonly (int X, int Z, int Yaw) CastleLanding = (33_792, 46_080, 0);
    private static readonly (int X, int Z, int Yaw) MedicineLanding = (75_008, -49_664, 1024);
    private static readonly (int X, int Z, int Yaw) CactuarLanding = (49_792, 58_496, 0);
    private WorldTerrainRoute? castlePrisonExperienceBoardingRoute;
    private int castlePrisonExperienceBoardingWaypoint;
    private bool castlePrisonExperienceBoardingApproached;
    private bool castlePrisonExperienceWestOfPortal;
    private int castlePrisonExperienceEndpoint;
    private int castlePrisonMedicineEndpoint;
    private int castlePrisonCactuarTrainingEndpoint;
    private (int X, int Z)? castlePrisonJumboTarget;
    private WorldTerrainRoute? castlePrisonJumboRoute;
    private int castlePrisonJumboWaypoint;

    private bool WantsCastlePrisonExperience =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonLoadoutPrepared &&
        !run.CastlePrisonCactuarPrepared && HasCastlePrisonSupportParty && ReadStoryWord(session.State) == 4050;

    private bool CastlePrisonExperienceLevelsReached => session.State.CharacterVitals is { } vitals &&
        vitals.Records[0].Experience >= PrisonExperienceSquallTarget &&
        vitals.Records[PrisonSupportMember].Experience >= PrisonExperienceRinoaTarget;

    private bool CastlePrisonHasMedicineIngredients => GameWorld.HasStrategicPrisonMedicineIngredients(session.State.Economy);
    private bool HasCastlePrisonCactuar => (session.State.CharacterVitals?.GuardianForces[PrisonCactuarGuardian].Flags & 1) == 1;
    private bool HasCastlePrisonCactuarMedicine => HasCastlePrisonCactuar &&
        session.State.CharacterVitals?.GuardianForces[PrisonCactuarGuardian].HasLearnedAbility(PrisonAutoPotionAbility) == true;
    private bool CastlePrisonExperienceGoalReached => run.CastlePrisonMedicinePrepared
        ? HasCastlePrisonCactuarMedicine && GameWorld.HasStrategicPrisonMedicineIngredients(session.State.Economy, wearers: 2)
        : CastlePrisonExperienceLevelsReached && CastlePrisonHasMedicineIngredients;
    private bool CastlePrisonMedicineCourse => !CastlePrisonExperienceGoalReached &&
        (run.CastlePrisonMedicinePrepared ? HasCastlePrisonCactuarMedicine : CastlePrisonExperienceLevelsReached) &&
        session.State.CharacterVitals?.GuardianForces[5].HasLearnedAbility(58) == true;

    private static bool IsCastlePrisonMedicineTerrain(WorldState state) =>
        Math.Abs(state.X - MedicineLanding.X) <= 3_000 && Math.Abs(state.Z - MedicineLanding.Z) <= 3_000;

    private string? CastlePrisonExperiencePassage(GameWorld world, Func<string, bool> available)
    {
        if (!WantsCastlePrisonExperience)
        {
            return null;
        }
        // NG-083: The measured exterior course uses the existing World43 return.
        return world.Events.FieldId switch
        {
            596 when !CastlePrisonExperienceGoalReached && available("596:gateway:0") => "596:gateway:0",
            598 when !CastlePrisonExperienceGoalReached => CastleTrainingPortalPassage(world, available, armor: false),
            969 => new[] { "969:gateway:0", "969:gateway:1" }.FirstOrDefault(available),
            569 => CastleRecoveryExit(world, available) ?? (available("569:gateway:5") ? "569:gateway:5" : null),
            >= 556 and < 596 => CastleRecoveryExit(world, available),
            _ => null
        };
    }

    private bool TryPrepareCastlePrisonExperience(GameWorld world)
    {
        if (!WantsCastlePrisonExperience || world.HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None)
        {
            return false;
        }
        bool exterior = session.State.Scene == SceneKind.Field && world.Events.FieldId == 596 &&
            world.ReadAutoPlayFieldProgramHash(596) == CastleSupportBridgeProgram && world.Events.CanOpenFieldMenu;
        bool training = session.State.Scene == SceneKind.WorldMap && world.WorldScene is { CurrentDialogue: null, State: { NativeFootRuntime: not null, DrawPoint: null } } &&
            run.CastlePrisonExperienceReachedIsland;
        if (!exterior && !training)
        {
            return false;
        }
        if (run.CastlePrisonMedicinePrepared)
        {
            return TryPrepareCastlePrisonCactuar(world, exterior);
        }
        if (!CastlePrisonExperienceGoalReached && session.State.CharacterVitals is { } vitals &&
            vitals.GuardianForces[5] is { HitPoints: > 0, Learning: not 58 } &&
            vitals.GuardianForceAbilities(5).Any(ability => ability is { Ability: 58, Learned: false }) &&
            Apply(new(PlayerActionKind.SelectGuardianForceLearning, 5, Text: "58")).Accepted)
        {
            return true;
        }
        if (world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
        {
            return true;
        }
        if ((exterior || training) && CastlePrisonMedicineCourse && world.TryEquipStrategicPrisonMug(true))
        {
            return true;
        }
        if (exterior && run.CastlePrisonExperienceReachedIsland && CastlePrisonExperienceGoalReached)
        {
            if (world.TryPrepareStrategicPrisonRecoveryLoadout() || world.TryPrepareStrategicPrisonMedicine())
            {
                return true;
            }
            if (!world.HasStrategicPrisonMedicine())
            {
                throw new NotSupportedException("The selected exterior medicine and junction menu did not assemble its earned recovery stock.");
            }
            run.CastlePrisonExperienceReturned = true;
            run.CastlePrisonMedicinePrepared = true;
        }
        return false;
    }

    private bool TryFollowCastlePrisonExperience(WorldMapScene world, WorldState previous, bool releaseConfirm)
    {
        if (!WantsCastlePrisonExperience || previous.NativeRagnarokRuntime is null)
        {
            return false;
        }

        bool walking = previous.NativeFootRuntime is not null;
        bool nearHeaven = Math.Abs(previous.X - HeavenLanding.X) <= 4_000 && Math.Abs(previous.Z - HeavenLanding.Z) <= 4_000;
        bool nearCastle = Math.Abs(previous.X - CastleLanding.X) <= 2_500 && Math.Abs(previous.Z - CastleLanding.Z) <= 2_500;
        bool nearCactuar = Math.Abs(previous.X - CactuarLanding.X) <= 9_000 && Math.Abs(previous.Z - CactuarLanding.Z) <= 6_000;
        bool complete = CastlePrisonExperienceGoalReached;
        bool medicine = CastlePrisonMedicineCourse;
        bool secondMedicine = run.CastlePrisonMedicinePrepared;
        (int X, int Z, int Yaw) landing = complete ? CastleLanding : medicine ? MedicineLanding : secondMedicine ? CactuarLanding : HeavenLanding;
        PlayerAction? action;
        if (walking && nearCactuar && !complete && secondMedicine && !medicine)
        {
            action = PlanCastlePrisonCactuar(world, previous);
        }
        else if (walking && nearHeaven && !complete && !medicine && !secondMedicine)
        {
            run.CastlePrisonExperienceReachedIsland = true;
            castlePrisonExperienceBoardingRoute = null;
            castlePrisonExperienceBoardingWaypoint = 0;
            action = world.PlanAutoPlayHeavenTraining(ref castlePrisonExperienceEndpoint);
        }
        else if (walking && medicine && IsCastlePrisonMedicineTerrain(previous))
        {
            action = world.PlanAutoPlayMedicineTraining(ref castlePrisonMedicineEndpoint);
        }
        else if (walking && nearCastle && complete)
        {
            action = previous.Z < 46_784 ? world.PlanAutoPlayCactuarReturnApproach() : world.PlanAutoPlayEncounterTraining(completed: true, desertPortal: true);
        }
        else if (walking && nearCastle && !complete && !castlePrisonExperienceBoardingApproached)
        {
            castlePrisonExperienceBoardingApproached = DistanceSquared(previous.X, previous.Z, (34_320, 46_080)) <= 64L * 64 ||
                world.CanAutoPlayBoardParkedRagnarok();
            if (castlePrisonExperienceBoardingApproached)
            {
                action = world.PlanAutoPlayRagnarokFlight(releaseConfirm, plannedLanding: landing);
            }
            else
            {
                // NG-083: The near side of the real shape92 portal returns to F969 on contact.
                // Walk west on its outer shore before turning toward the parked body.
                if (!castlePrisonExperienceWestOfPortal && (previous.X <= 34_320 || previous.Z < 46_500))
                {
                    castlePrisonExperienceWestOfPortal = true;
                    castlePrisonExperienceBoardingRoute = null;
                    castlePrisonExperienceBoardingWaypoint = 0;
                }
                (int X, int Z) approach = castlePrisonExperienceWestOfPortal ? (34_320, 46_080) : (34_272, 47_232);
                castlePrisonExperienceBoardingRoute ??= world.ReadAutoPlayShoreFootRoute(approach, approach: true);
                action = world.PlanAutoPlayChocoboForestWalk(castlePrisonExperienceBoardingRoute, ref castlePrisonExperienceBoardingWaypoint);
            }
        }
        else
        {
            action = world.PlanAutoPlayRagnarokFlight(releaseConfirm, plannedLanding: landing);
        }
        if (action is null)
        {
            return false;
        }
        SaveLocationEntry();
        PlayerActionResult result = Apply(action);
        if (!result.Accepted || result.FramesAdvanced == 0)
        {
            throw new NotSupportedException($"The original exterior training control was rejected: {result.Detail}");
        }
        if (session.State.World is { } advanced && (advanced.X != previous.X || advanced.Z != previous.Z ||
            advanced.BodyYaw != previous.BodyYaw || advanced.NativeHeight != previous.NativeHeight))
        {
            ResetIdleDeadline();
        }
        return true;
    }

    private static long DistanceSquared(int x, int z, (int X, int Z) target)
    {
        long dx = (long)x - target.X;
        long dz = (long)z - target.Z;
        return dx * dx + dz * dz;
    }

    private PlayerAction PlanCastlePrisonCactuar(WorldMapScene world, WorldState previous)
    {
        // NG-083: The visible original shape94 admits the special battle through the world contact callback.
        if (!HasCastlePrisonCactuar && previous.NativeRagnarokRuntime is { Cactuar: not null } ship &&
            ship.Objects.FirstOrDefault(body => body.ShapeId == 94) is { } body)
        {
            (int X, int Z) target = (body.Position.X, -body.Position.Z);
            if (DistanceSquared(previous.X, previous.Z, target) < 128L * 128)
            {
                return new(PlayerActionKind.Wait);
            }
            if (castlePrisonJumboTarget != target)
            {
                castlePrisonJumboRoute = world.ReadAutoPlayShoreFootRoute(target, approach: true);
                castlePrisonJumboTarget = target;
                castlePrisonJumboWaypoint = 0;
            }
            return world.PlanAutoPlayChocoboForestWalk(castlePrisonJumboRoute!, ref castlePrisonJumboWaypoint);
        }
        return world.PlanAutoPlayCactuarCourse(ref castlePrisonCactuarTrainingEndpoint);
    }

    private bool TryPrepareCastlePrisonCactuar(GameWorld world, bool exterior)
    {
        if (world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
        {
            return true;
        }
        if (!HasCastlePrisonCactuar)
        {
            return exterior && world.TryPrepareStrategicCactuarWaterJunction();
        }
        if (session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << PrisonCactuarGuardian) != 0);
        if (owner != PrisonSupportMember)
        {
            return Apply(owner < 0
                ? new(PlayerActionKind.JunctionGuardianForce, PrisonSupportMember, Text: FormattableString.Invariant($"{PrisonCactuarGuardian}"))
                : new(PlayerActionKind.ReassignGuardianForce, PrisonSupportMember, Text: FormattableString.Invariant($"{PrisonCactuarGuardian}"), Quantity: owner)).Accepted;
        }
        if (!HasCastlePrisonCactuarMedicine && vitals.GuardianForces[PrisonCactuarGuardian].Learning != PrisonAutoPotionAbility &&
            vitals.GuardianForceAbilities(PrisonCactuarGuardian).Any(ability => ability is { Ability: PrisonAutoPotionAbility, Learned: false }))
        {
            return Apply(new(PlayerActionKind.SelectGuardianForceLearning, PrisonCactuarGuardian, Text: FormattableString.Invariant($"{PrisonAutoPotionAbility}"))).Accepted;
        }
        if (vitals.GuardianForces[PrisonCactuarGuardian].HitPoints == 0 && world.TryRecoverStrategicTrainingGuardian(PrisonCactuarGuardian))
        {
            return true;
        }
        if (CastlePrisonMedicineCourse)
        {
            return world.TryEquipStrategicPrisonMug(true);
        }
        if (!HasCastlePrisonCactuarMedicine || !exterior)
        {
            return false;
        }
        if (world.TryEquipStrategicPrisonMug(false) || world.TryEquipStrategicPrisonSupportAutoPotion() || world.TryPrepareStrategicPrisonMedicine(wearers: 2))
        {
            return true;
        }
        if (!world.HasStrategicPrisonSupportAutoPotion() || !world.HasStrategicPrisonMedicine(wearers: 2))
        {
            throw new NotSupportedException("The selected exterior medicine and junction menu did not assemble both earned recovery loadouts.");
        }
        run.CastlePrisonCactuarPrepared = true;
        return false;
    }
}
