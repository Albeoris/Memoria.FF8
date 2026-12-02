using System.Text.Json.Serialization;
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

internal sealed partial class AutoPlayRunState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CastleArmoryPreparation ArmoryPreparation { get; set; }
}

internal sealed partial class AutoPlayController
{
    private const byte CastleArmoryKey = 4;
    private const byte CastleArmoryDoor = 8;
    private const string CastleArmoryProgram = "39392FBA7BB53248E6918B4741846196750C0E8D87AE8E9382BAB2FC3A43BF3E";
    private const string CastleChandelierProgram = "B9BCEC69B451F161C42EDEAB38B89D34FE1ACCC270967D8D675891F72E410B12";
    private const string CastleWaterwayProgram = "8C2D75150B17335615938780463B93A7E02FE0694F17D9B5A98C1173DD80D8E5";
    private const string CastleHatchProgram = "08C15AD31A9AF547E9D319D64CB9DA0CCB1A8510B03196B6A495625657304745";
    private const string CastleCellarProgram = "3762F6EAF60F20885AA582BC0B57CE6D45411A754A5F607057D7D6CC1302756D";
    private bool KeepsCellarLoadout => run.ArmoryPreparation is CastleArmoryPreparation.SeekingCellarPreparation or CastleArmoryPreparation.CellarPrepared &&
        session.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & 8) == 0;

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
            return FindCastleArmoryPassage(world, needsPreparation, targets, available);
        }
        return AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, world.ReadAutoPlayFieldProgramHash(572), available, needsPreparation,
            needsMagic: seals.HasFlag(NativeCommandSeal.Magic) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
    }

    private string? FindCastleArmoryPassage(GameWorld world, bool needsPreparation, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> available)
    {
        // NG-083: Use INF reachability for the authored key and guardian, and the original door interaction.
        int field = world.Events.FieldId;
        int keys = world.Events.EventMemory.Read(373, 1).RequireExact();
        bool hasArmoryKey = (keys & CastleArmoryKey) != 0;
        run.ArmoryPreparation = AdvanceArmoryPreparation(run.ArmoryPreparation, field, world.Events.Scene.PreviousFieldWord84, hasArmoryKey, needsPreparation);
        bool chandelierFalls = world.Events.EventMemory.Read(370, 1).Values is [int reservePosition] && reservePosition != 8 &&
            world.ReadAutoPlayFieldProgramHash(577) == CastleChandelierProgram;
        bool waterwayClosed = world.Events.EventMemory.Read(377, 1).Values is not [15] &&
            world.ReadAutoPlayFieldProgramHash(589) == CastleWaterwayProgram;
        if (field == 560 && run.ArmoryPreparation == CastleArmoryPreparation.Completed && (keys & 20) == 20 &&
            session.InputConfiguration?.CommandRestrictions == byte.MaxValue &&
            world.Events.EventMemory.Read(374, 1).Values is [int doorsOpen] && (doorsOpen & CastleArmoryDoor) != 0 &&
            world.Events.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & (8 | 32)) == 0 &&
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
            return field == 569
                ? new[] { "569:line:11", "569:line:12", "569:line-action:11", "569:line-action:12" }.FirstOrDefault(available)
                : GatewayToward(569);
        }
        if (run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared &&
            world.Events.EventMemory.Read(372, 1).Values is [int cleared] && (cleared & 8) == 0)
        {
            return field switch
            {
                576 => new[] { "576:line-action:8", "576:line:8" }.FirstOrDefault(available),
                592 => available("592:push:6") ? "592:push:6" : null,
                _ => GatewayToward(576)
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
                    .Select(item => item.Source.Target.Id).Distinct().Take(2).Count() >= 2,
                chandelierFalls ? [(577, 576)] : [], (source, gateway) => !waterwayClosed || source != 589 || gateway.DestinationField != 590);
        }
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
