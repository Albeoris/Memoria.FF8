using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const byte CastleArmoryKey = 4;
    private const byte CastleArmoryDoor = 8;
    private const string CastleArmoryProgram = "39392FBA7BB53248E6918B4741846196750C0E8D87AE8E9382BAB2FC3A43BF3E";
    private const string CastleChandelierProgram = "B9BCEC69B451F161C42EDEAB38B89D34FE1ACCC270967D8D675891F72E410B12";

    private ushort CastlePhysicalStatusPreference(GameWorld world)
    {
        return session.State.FieldId == 560 && WantsCastleResurrection(world, VisitKey()) && world.ReadAutoPlayFieldProgramHash(560) == CastleArmoryProgram
            ? (ushort)(1 << (int)NativeStatusId.Blind) : (ushort)0;
    }

    private string? CastlePreparationPassage(GameWorld world, string visit, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> available)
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
            string? armoryPassage = FindCastleArmoryPassage(world, needsPreparation, targets, available);
            if (armoryPassage is not null)
            {
                return armoryPassage;
            }
        }
        return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsPreparation,
            needsMagic: seals.HasFlag(NativeCommandSeal.Magic) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
    }

    private string? FindCastleArmoryPassage(GameWorld world, bool needsPreparation, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> available)
    {
        // NG-083: Use INF reachability for the authored key and guardian, and the original door interaction.
        int field = world.Events.FieldId;
        bool chandelierFalls = world.Events.EventMemory.Read(370, 1).Values is [int reservePosition] && reservePosition != 8 &&
            world.ReadAutoPlayFieldProgramHash(577) == CastleChandelierProgram;
        if (field == 577 && chandelierFalls)
        {
            return targets.FirstOrDefault(target => target.DestinationField == 576 && available(target.CoverageId))?.CoverageId;
        }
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
            return GatewayToward(561);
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
                    .Select(item => item.Source.Target.Id).Distinct().Take(2).Count() >= 2, chandelierFalls ? [(577, 576)] : []);
        }
    }
}
