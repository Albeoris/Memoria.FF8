using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    public bool CastlePrisonExperienceReachedIsland { get; set; }
    public bool CastlePrisonExperienceReturned { get; set; }
    public bool CastlePrisonMedicinePrepared { get; set; }
    public bool CastlePrisonIslandReturn { get; set; }
}

internal sealed partial class AutoPlayController
{
    private const int PrisonExperienceSquallTarget = 98_000;
    private const int PrisonExperienceRinoaTarget = 55_000;
    private static readonly (int X, int Z, int Yaw) HeavenLanding = (102_059, -53_419, 0);
    private static readonly (int X, int Z, int Yaw) CastleLanding = (33_792, 46_080, 0);
    private static readonly (int X, int Z, int Yaw) MedicineLanding = (75_008, -49_664, 1024);
    private static readonly (int X, int Z) CactuarIslandLanding = (49_792, 58_496);
    private WorldTerrainRoute? castlePrisonExperienceBoardingRoute;
    private int castlePrisonExperienceBoardingWaypoint;
    private bool castlePrisonExperienceBoardingApproached;
    private bool castlePrisonExperienceWestOfPortal;
    private int castlePrisonExperienceEndpoint;
    private int castlePrisonMedicineEndpoint;

    private bool WantsCastlePrisonExperience =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonLoadoutPrepared &&
        !run.CastlePrisonMedicinePrepared && HasCastlePrisonSupportParty && ReadStoryWord(session.State) == 4050;

    private bool CastlePrisonExperienceLevelsReached => session.State.CharacterVitals is { } vitals &&
        vitals.Records[0].Experience >= PrisonExperienceSquallTarget &&
        vitals.Records[PrisonSupportMember].Experience >= PrisonExperienceRinoaTarget;

    private bool CastlePrisonHasMedicineIngredients => GameWorld.HasStrategicPrisonMedicineIngredients(session.State.Economy);
    private bool CastlePrisonExperienceGoalReached => CastlePrisonExperienceLevelsReached && CastlePrisonHasMedicineIngredients;
    private bool CastlePrisonMedicineCourse => CastlePrisonExperienceLevelsReached && !CastlePrisonHasMedicineIngredients &&
        session.State.CharacterVitals?.GuardianForces[5].HasLearnedAbility(58) == true;

    private static bool IsCastlePrisonMedicineTerrain(WorldState state) =>
        Math.Abs(state.X - MedicineLanding.X) <= 3_000 && Math.Abs(state.Z - MedicineLanding.Z) <= 3_000;

    private string? CastlePrisonExperiencePassage(GameWorld world, Func<string, bool> available)
    {
        if (run.CastlePrisonIslandReturn && world.Events.FieldId == 969)
        {
            return new[] { "969:gateway:0", "969:gateway:1" }.FirstOrDefault(available);
        }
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
        if ((!WantsCastlePrisonExperience && !run.CastlePrisonIslandReturn) || world.HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None)
        {
            return false;
        }
        bool exterior = session.State.Scene == SceneKind.Field && world.Events.FieldId == 596 &&
            world.ReadAutoPlayFieldProgramHash(596) == CastleSupportBridgeProgram && world.Events.CanOpenFieldMenu;
        if (run.CastlePrisonIslandReturn)
        {
            if (!exterior)
            {
                return false;
            }
            if (world.TryTransferStrategicPrisonBattleMagic(afterTraining: true) || world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true))
            {
                return true;
            }
            run.CastlePrisonIslandReturn = false;
            return false;
        }
        bool training = session.State.Scene == SceneKind.WorldMap && world.WorldScene is { CurrentDialogue: null, State: { NativeFootRuntime: not null, DrawPoint: null } } &&
            run.CastlePrisonExperienceReachedIsland;
        if (!exterior && !training)
        {
            return false;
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
        if (previous.NativeRagnarokRuntime is not { } ragnarok)
        {
            return false;
        }
        bool returningFromIsland = run.CastlePrisonIslandReturn ||
            StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonMedicinePrepared && HasCastlePrisonSupportParty &&
            ReadStoryWord(session.State) == 4050 && ragnarok.Allocation.Story == 4050 && previous.NativeFootRuntime is not null &&
            DistanceSquared(previous.X, previous.Z, CactuarIslandLanding) <= 9_000L * 9_000;
        if (!WantsCastlePrisonExperience && !returningFromIsland)
        {
            return false;
        }
        run.CastlePrisonIslandReturn = returningFromIsland;

        bool walking = previous.NativeFootRuntime is not null;
        bool nearHeaven = Math.Abs(previous.X - HeavenLanding.X) <= 4_000 && Math.Abs(previous.Z - HeavenLanding.Z) <= 4_000;
        bool nearCastle = Math.Abs(previous.X - CastleLanding.X) <= 2_500 && Math.Abs(previous.Z - CastleLanding.Z) <= 2_500;
        bool complete = returningFromIsland || CastlePrisonExperienceGoalReached;
        bool medicine = CastlePrisonMedicineCourse;
        (int X, int Z, int Yaw) landing = complete ? CastleLanding : medicine ? MedicineLanding : HeavenLanding;
        PlayerAction? action;
        if (walking && nearHeaven && !complete && !medicine)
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
}
