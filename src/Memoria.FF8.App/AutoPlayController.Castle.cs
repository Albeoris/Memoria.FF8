using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const byte CastleArmoryKey = 4;
    private const byte CastleArmoryDoor = 8;
    private const string CastleArmoryProgram = "39392FBA7BB53248E6918B4741846196750C0E8D87AE8E9382BAB2FC3A43BF3E";
    private const string CastleMainHallProgram = "11D722F5F007D7122731232E4A60FF723CB270DA17DD3F72CE0036A0CC4FDDA0";

    private void ReinspectGatewayFromCastleEntrance(GameWorld world, string visit, string navigation, IReadOnlyList<AutoPlayTarget> targets)
    {
        const string exit = "569:gateway:5";
        if (visit != "569:4050" || !WantsCastleResurrection(world, visit) || world.Events.Scene.PreviousFieldWord84 != 596 ||
            world.Events.PlayerActor is not { Z: <= 0 } player || world.ReadAutoPlayFieldProgramHash(569) != CastleMainHallProgram ||
            !run.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) ||
            world.Events.EventMemory.Read(373, 1).Values is not [int keys] || (keys & CastleArmoryKey) != 0 ||
            run.AuthoredWalkReinspections?.Count >= MaximumAuthoredWalkReinspections)
        {
            return;
        }
        AutoPlayEventCoverage? item = run.Coverage.Visits.Single(coverage => coverage.Visit.Key == visit).Events.FirstOrDefault(entry => entry.Event.Id == exit);
        if (item is not { Available: true, Unavailable: false } || !AutoPlayPlanner.IsSoftWalkingBlock(item))
        {
            return;
        }
        string context = $"entrance:{navigation}:{player.WalkmeshTriangle}:{item.Event.ConditionSignature}";
        if (run.AuthoredWalkReinspections?.ContainsKey(context) == true)
        {
            return;
        }
        AutoPlayTarget[] approaches = targets.Where(target => target.CoverageId == exit && receipt.ReachableTriangles.Contains(target.ApproachTriangle ?? target.Triangle) &&
            !item.UnavailableVariants.Contains(target.Id) && !item.PolicyDeferredVariants.Contains(target.Id)).ToArray();
        if (approaches.Length == 0)
        {
            return;
        }
        RememberAuthoredWalkRetry(run, new(context, approaches));
        item.BlockedReason = null;
        item.BlockKind = null;
        item.WalkingSearchRevision = null;
        item.WalkingBlockContext = null;
    }

    private ushort CastlePhysicalStatusPreference(GameWorld world)
    {
        return session.State.FieldId == 560 && WantsCastleResurrection(world, VisitKey()) && world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram
            ? (ushort)(1 << (int)NativeStatusId.Blind) : (ushort)0;
    }

    private string? CastlePreparationPassage(GameWorld world, string visit, Func<string, bool> available)
    {
        if (!WantsCastleResurrection(world, visit))
        {
            return null;
        }
        bool needsPreparation = world.HasStrategicCastlePreparationStock();
        NativeCommandSeal seals = session.InputConfiguration?.CommandSeals ?? NativeCommandSeal.None;
        const NativeCommandSeal earlySeals = NativeCommandSeal.Magic | NativeCommandSeal.Item;
        if (world.Events.FieldId is >= 556 and <= 595 && (seals & earlySeals) == earlySeals &&
            world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram && world.ReadAutoPlayFieldProgramHash(561) == AutoPlayTraversalPolicy.CastleBridgeProgram)
        {
            string? armoryPassage = FindCastleArmoryPassage(world, needsPreparation, available);
            if (armoryPassage is not null)
            {
                return armoryPassage;
            }
        }
        return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsPreparation,
            needsMagic: seals.HasFlag(NativeCommandSeal.Magic) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
    }

    private string? FindCastleArmoryPassage(GameWorld world, bool needsPreparation, Func<string, bool> available)
    {
        // NG-083: Use INF reachability for the authored key and guardian, and the original door interaction.
        int field = world.Events.FieldId;
        if (needsPreparation)
        {
            return GatewayToward(569);
        }
        int keys = world.Events.EventMemory.Read(373, 1).RequireExact();
        if ((keys & CastleArmoryKey) == 0)
        {
            if (world.Events.EventMemory.Read(376, 1).Values is not [0])
            {
                return null;
            }
            if (field == 561)
            {
                return available("561:talk:7") ? "561:talk:7" : null;
            }
            string? towardKey = GatewayToward(561);
            if (towardKey is null && field == 569 && world.Events.PlayerActor is { Z: > 0 } && world.ReadAutoPlayFieldProgramHash(569) == CastleMainHallProgram)
            {
                // NG-083: The native bridge re-entry places the leader below the staircase gateways.
                return new[] { "569:line:11", "569:line:12", "569:line-action:11", "569:line-action:12" }.FirstOrDefault(available);
            }
            return towardKey;
        }
        if (field == 560)
        {
            return available("560:talk:6") ? "560:talk:6" : null;
        }
        if (field == 568 && world.Events.EventMemory.Read(374, 1).Values is [int doors] && (doors & CastleArmoryDoor) == 0)
        {
            return new[] { "568:line-action:9", "568:line:9" }.FirstOrDefault(available);
        }
        return GatewayToward(560);

        string? GatewayToward(int destination)
        {
            return world.FindAutoPlayGatewayToward(destination, 556, 595, available, (arrival, exit) =>
                run.ContactInterruptions.Where(item => item.Source.FieldId == arrival.DestinationField &&
                    item.Source.Story == 4050 && item.Source.Target.CoverageId == exit &&
                    item.Source.PlayerPosition.Triangle == arrival.DestinationTriangle &&
                    item.Source.PlayerPosition.X == arrival.DestinationX && item.Source.PlayerPosition.Y == arrival.DestinationY)
                    .Select(item => item.Source.Target.Id).Distinct().Take(2).Count() >= 2);
        }
    }
}
