using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const string CastleCourtyardProgram = "0114232BBCC58F787AA77028BC98C81701C3FF634958966A2D1506A4F3D2F70A";
    private const string CastleLiftProgram = "215357185F40FC26E2F2CF130AD6D7E40BFC06D782E0567AAF53CAA2C58E3E04";
    private const string CastleFloodgateProgram = "A58E7938791444485F8A519B02FD302E7E4980D1EBF81F236AB6B1BAF917BEEA";
    private const string CastleFloodgateKeyProgram = "327CA22C2BDD4F7279E1A086ECB22EAC9AADE8CF814B3C87FEE2B56BAD6B069E";
    private const string CastleOrganProgram = "23CEC064DEEC69C34B328F1C0F8FE4BD76C472ADF860B1840EEB06848FF8E06E";
    private const string CastleRelicProgram = "AAF0298F62C0348416676EB3B4C976B0EBD418ED48EB092F6C13FAB6EFF36A4D";

    private bool WantsCastlePrisonRelic(GameWorld world) =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonArmorTraining && run.CastleWardLoadoutPrepared &&
        world.Events.FieldId is >= 556 and <= 595 and not 572 && ReadStoryWord(session.State) == 4050 &&
        world.Events.EventMemory.Read(334, 1).Values is [int released] && (released & (byte)NativeCommandSeal.Resurrection) == 0 &&
        world.Events.EventMemory.Read(375, 1).Values is [int flags] && (flags & 32) == 0 &&
        world.ReadAutoPlayFieldProgramHash(575) == CastleLiftProgram && world.ReadAutoPlayFieldProgramHash(591) == CastleRelicProgram;

    private bool WantsCastlePrisonRelicExit(GameWorld world) =>
        StopBeforeBattleFormation == 441 && StrategicCombatEnabled && run.CastlePrisonArmorTraining &&
        world.Events.FieldId is >= 556 and <= 595 and not 572 && ReadStoryWord(session.State) == 4050 &&
        world.Events.EventMemory.Read(334, 1).Values is [int released] && (released & (byte)NativeCommandSeal.Resurrection) == 0 &&
        world.Events.EventMemory.Read(375, 1).Values is [int flags] && (flags & 32) != 0 &&
        world.ReadAutoPlayFieldProgramHash(591) == CastleRelicProgram && world.HasStrategicPrisonRelicToTeach();

    private string? CastlePrisonRelicExit(GameWorld world, Func<string, bool> available) => world.Events.FieldId switch
    {
        591 => new[] { "591:gateway:0", "591:gateway:1" }.FirstOrDefault(available),
        590 => available("590:gateway:0") ? "590:gateway:0" : null,
        589 => available("589:gateway:0") ? "589:gateway:0" : null,
        569 => CastleRecoveryExit(world, available) ?? (available("569:gateway:5") ? "569:gateway:5" : null),
        _ => CastleRecoveryExit(world, available)
    };

    private string? CastlePrisonRelicPassage(GameWorld world, Func<string, bool> available)
    {
        EventEngine events = world.Events;
        int field = events.FieldId;
        int station = events.EventMemory.Read(370, 1).RequireExact();
        int flags = events.EventMemory.Read(375, 1).RequireExact();
        bool hasFloodgateKey = (events.EventMemory.Read(373, 1).RequireExact() & 1) != 0;
        bool heavy = session.State.CharacterVitals?.GetBattlePartyRows(3).Order().SequenceEqual((byte[])[0, 1, 2]) == true;
        bool light = session.State.CharacterVitals?.GetBattlePartyRows(3).Order().SequenceEqual((byte[])[3, 4, 5]) == true;
        // NG-083: The native left platform needs the lighter party parked at station3.
        if (!hasFloodgateKey && heavy && station == 1)
        {
            return field == 582 ? Contact(8) : UpperHall() ?? RouteTo(582);
        }
        if (!hasFloodgateKey && light && station is 2 or 3 or 6)
        {
            return field switch
            {
                569 when world.Events.PlayerActor is { X: < 0, Y: < 1600, Z: >= 700 } => Pick("569:gateway:4"),
                569 => Pick("569:gateway:3", "569:gateway:1", "569:gateway:2"),
                570 => Pick("570:gateway:5", "570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4"),
                574 or 578 => Pick($"{field}:gateway:0"),
                575 => Contact(7),
                _ => RouteTo(569)
            };
        }
        if (!hasFloodgateKey && heavy && station == 3)
        {
            return field switch
            {
                556 => Pick("556:gateway:1"),
                575 when world.Events.PlayerActor is { Z: 0 } => Pick("575:gateway:2"),
                575 => Contact(10),
                _ => EastPassage() ?? RouteTo(556)
            };
        }
        if (light && station == 4)
        {
            return field switch
            {
                575 => hasFloodgateKey ? Contact(8) : Pick("575:gateway:1"),
                588 when world.ReadAutoPlayFieldProgramHash(588) == CastleFloodgateKeyProgram => hasFloodgateKey ? Pick("588:gateway:0") : Pick("588:talk:6"),
                _ => RouteTo(575)
            };
        }
        if (hasFloodgateKey && heavy && (flags & 2) == 0)
        {
            return field switch
            {
                568 when world.ReadAutoPlayFieldProgramHash(568) == CastleFloodgateProgram => Contact(8),
                575 when world.Events.PlayerActor is { Z: 0 } => Pick("575:gateway:2"),
                575 => Pick("575:gateway:0"),
                556 => Pick("556:gateway:0"),
                585 => Pick("585:gateway:0"),
                _ => EastPassage() ?? RouteTo(568)
            };
        }
        if ((flags & 2) != 0 && events.EventMemory.Read(377, 1).Values is not [15])
        {
            return field switch
            {
                569 when world.Events.PlayerActor is { Z: < 400 } || session.State.FieldArrival is { FieldId: 569, Triangle: 116 } => Pick("569:gateway:5"),
                569 => Pick("569:gateway:2", "569:gateway:3", "569:gateway:1"),
                570 => Pick("570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4"),
                571 => Pick("571:gateway:1"),
                576 => Pick("576:gateway:1"),
                595 => Pick("595:gateway:2"),
                593 => Pick("593:gateway:2", "593:gateway:3"),
                594 when world.ReadAutoPlayFieldProgramHash(594) == CastleOrganProgram => Contact(6),
                _ => RouteTo(594)
            };
        }
        return (flags & 2) == 0 ? null : field == 591 ? Pick("591:talk:8") : RouteTo(591);

        string? Pick(params string[] targets) => targets.FirstOrDefault(available);
        string? Contact(int actor) => Pick($"{field}:line-action:{actor}", $"{field}:line:{actor}");
        string? RouteTo(int destination) => CastleGatewayToward(world, destination, available, finalApproach: true);
        string? EastPassage() => field switch
        {
            578 => Pick("578:gateway:2"),
            574 => Pick("574:gateway:1"),
            569 when world.Events.PlayerActor is { X: < 0 } => Pick("569:gateway:2", "569:gateway:3"),
            _ => UpperHall()
        };
        string? UpperHall() => field == 570 ? Pick("570:gateway:6") : CastleUpperHallApproach(world, available);
    }

    private int? CastlePrisonRelicChoice(GameWorld world, DialogueState dialogue)
    {
        if (!WantsCastlePrisonRelic(world) || dialogue is not { Channel: 0, FirstChoice: 1, LastChoice: 3 })
        {
            return null;
        }
        int station = world.Events.EventMemory.Read(370, 1).RequireExact();
        bool hasFloodgateKey = (world.Events.EventMemory.Read(373, 1).RequireExact() & 1) != 0;
        byte[] active = session.State.CharacterVitals?.GetBattlePartyRows(3) ?? [];
        bool light = active.Order().SequenceEqual((byte[])[3, 4, 5]);
        bool heavy = active.Order().SequenceEqual((byte[])[0, 1, 2]);
        return (world.Events.FieldId, dialogue) switch
        {
            (582, { ObjectId: 8, ScriptId: 67, Operation: 452, MessageId: 4 }) when world.ReadAutoPlayFieldProgramHash(582) == CastleGallerySwitchProgram => heavy && station == 1 ? 1 : 3,
            (574, { ObjectId: 7, ScriptId: 47, Operation: 261, MessageId: 3 }) when world.ReadAutoPlayFieldProgramHash(574) == CastleCourtyardProgram => 3,
            (576, { ObjectId: 7, ScriptId: 83, Operation: 778, MessageId: 3 }) when world.ReadAutoPlayFieldProgramHash(576) == CastleHatchProgram => 3,
            (575, { ObjectId: 7, ScriptId: 110, Operation: 844, MessageId: 3 }) => light && !hasFloodgateKey && station is 2 or 3 or 6 ? 1 : 3,
            (575, { ObjectId: 10, ScriptId: 133, Operation: 1406, MessageId: 3 }) => heavy && !hasFloodgateKey && station == 3 ? 1 : 3,
            (575, { ObjectId: 8, ScriptId: 118, Operation: 1042, MessageId: 3 }) => light && hasFloodgateKey && station == 4 ? 1 : 3,
            _ => null
        };
    }

    private bool TryDriveCastlePrisonOrgan(GameWorld world)
    {
        EventEngine events = world.Events;
        if (!WantsCastlePrisonRelic(world) || events.FieldId != 594 || world.ReadAutoPlayFieldProgramHash(594) != CastleOrganProgram ||
            !events.IsScriptedInterface || events.EventMemory.Read(1025, 1).Values is not [1] ||
            !events.Dialogues.Any(dialogue => dialogue is { Channel: 4, MessageId: 3, CanConfirm: false }))
        {
            return false;
        }
        NativeInputConfiguration input = session.State.InputConfiguration ?? throw new NotSupportedException("The castle organ requires its saved field input mapping.");
        // NG-083: The four note fibers own the chord, and the original interface then polls Start.
        if (events.EventMemory.Read(377, 1).Values is not [15])
        {
            Pulse(input.RawForMappedPulse(0xF0), 60, () => events.EventMemory.Read(377, 1).Values is not [15]);
            if (events.EventMemory.Read(377, 1).Values is not [15])
            {
                throw new NotSupportedException("The selected castle organ did not accept its four native note inputs.");
            }
        }
        if (events.EventMemory.Read(377, 1).Values is [15])
        {
            for (int callback = 0; callback < 12 && events.IsScriptedInterface; callback++)
            {
                AdvanceInputFrame(world);
            }
            if (events.IsScriptedInterface && !events.TryPressScriptedStart())
            {
                throw new NotSupportedException("The selected castle organ has no native Start input owner.");
            }
            for (int callback = 0; callback < 180 && events.IsScriptedInterface; callback++)
            {
                AdvanceInputFrame(world);
            }
            if (events.IsScriptedInterface)
            {
                throw new NotSupportedException("The selected castle organ retained control after its native Start input.");
            }
        }
        ResetIdleDeadline();
        return true;

        void Pulse(ushort buttons, int limit, Func<bool> pending)
        {
            Apply(new(PlayerActionKind.FieldButtons, buttons));
            try
            {
                for (int callback = 0; callback < limit && pending(); callback++)
                {
                    AdvanceInputFrame(world);
                }
            }
            finally
            {
                Apply(new(PlayerActionKind.FieldButtons, 0));
            }
        }
    }
}
