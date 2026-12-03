using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    public bool CastlePrisonExperienceReachedIsland { get; set; }
    public bool CastlePrisonExperienceReturned { get; set; }
}

internal sealed partial class AutoPlayController
{
    private const int PrisonExperienceSquallTarget = 98_000;
    private const int PrisonExperienceRinoaTarget = 60_000;
    private static readonly (int X, int Z, int Yaw) HeavenLanding = (102_059, -53_419, 0);
    private static readonly (int X, int Z, int Yaw) CastleLanding = (33_792, 46_080, 0);
    private WorldTerrainRoute? castlePrisonExperienceBoardingRoute;
    private int castlePrisonExperienceBoardingWaypoint;
    private bool castlePrisonExperienceBoardingApproached;
    private bool castlePrisonExperienceWestOfPortal;
    private int castlePrisonExperienceEndpoint;

    private bool WantsCastlePrisonExperience =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonLoadoutPrepared &&
        !run.CastlePrisonExperienceReturned && HasCastlePrisonSupportParty && ReadStoryWord(session.State) == 4050;

    private bool CastlePrisonExperienceGoalReached => session.State.CharacterVitals is { } vitals &&
        vitals.Records[0].Experience >= PrisonExperienceSquallTarget &&
        vitals.Records[PrisonSupportMember].Experience >= PrisonExperienceRinoaTarget;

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
        if (exterior && run.CastlePrisonExperienceReachedIsland && CastlePrisonExperienceGoalReached)
        {
            run.CastlePrisonExperienceReturned = true;
        }
        return false;
    }

    private bool TryFollowCastlePrisonExperience(WorldMapScene world, WorldState previous, bool releaseConfirm)
    {
        if (!WantsCastlePrisonExperience || previous.NativeRagnarokRuntime is not { } ship)
        {
            return false;
        }

        bool walking = previous.NativeFootRuntime is not null;
        bool nearHeaven = Math.Abs(previous.X - HeavenLanding.X) <= 4_000 && Math.Abs(previous.Z - HeavenLanding.Z) <= 4_000;
        bool nearCastle = Math.Abs(previous.X - CastleLanding.X) <= 2_500 && Math.Abs(previous.Z - CastleLanding.Z) <= 2_500;
        bool complete = CastlePrisonExperienceGoalReached;
        PlayerAction? action;
        if (walking && nearHeaven && !complete)
        {
            run.CastlePrisonExperienceReachedIsland = true;
            castlePrisonExperienceBoardingRoute = null;
            castlePrisonExperienceBoardingWaypoint = 0;
            action = world.PlanAutoPlayHeavenTraining(ref castlePrisonExperienceEndpoint);
        }
        else if (walking && nearCastle && complete)
        {
            action = previous.Z < 46_784 ? world.PlanAutoPlayCactuarReturnApproach() : world.PlanAutoPlayEncounterTraining(completed: true, desertPortal: true);
        }
        else if (walking && nearCastle && !complete && !castlePrisonExperienceBoardingApproached)
        {
            castlePrisonExperienceBoardingApproached = DistanceSquared(previous.X, previous.Z, (34_320, 46_080)) <= 64L * 64 ||
                ship.BroadContact == ship.Allocation.RagnarokIndex;
            if (castlePrisonExperienceBoardingApproached)
            {
                action = world.PlanAutoPlayRagnarokFlight(releaseConfirm, plannedLanding: HeavenLanding);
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
            action = world.PlanAutoPlayRagnarokFlight(releaseConfirm, plannedLanding: complete ? CastleLanding : HeavenLanding);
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
