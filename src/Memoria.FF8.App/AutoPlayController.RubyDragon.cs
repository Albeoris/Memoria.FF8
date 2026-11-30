using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Albeoris.Games.FF8.Jsm;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const int RubyDragonField = 948;

    private bool TryDriveRubyDragonDuel(GameWorld world)
    {
        EventEngine events = world.Events;
        if (events.FieldId != RubyDragonField || events.ReadPersistentPredicateValue(new("PSHM_W", 256, 2)) != 1210 || events.IsUserControlEnabled || !world.HasCurrentFieldAllocation || !world.HasRubyDragonDuelContract())
        {
            return false;
        }

        // NG-057: Use held Cards through the dragon's hit check and fresh Menu edges between windups.
        var mapping = session.State.InputConfiguration ?? throw new NotSupportedException("The Ruby Dragon duel requires its saved input mapping.");
        ushort attack = mapping.RawForMappedPulse(16);
        ushort guard = mapping.RawForMappedPulse(128);
        int playerHealth = events.EventMemory.Read(1031, 1).RequireExact();
        int dragonHealth = events.EventMemory.Read(1032, 1).RequireExact();
        for (int callback = 0; callback < 48 && session.State is { Scene: SceneKind.Field, FieldId: RubyDragonField } && world.CurrentDialogue?.CanConfirm != true; callback++)
        {
            ActorState dragon = events.Actors[11];
            bool windingUp = dragon is { AnimationId: 2, AnimationLast: 47 };
            ushort held = session.State.FieldButtonInput?.PhysicalHeld ?? 0;
            ushort desired = 0;
            if (IsRubyDragonDuelActive(events))
            {
                desired = windingUp ? guard : held == attack ? (ushort)0 : attack;
            }
            if (desired != held)
            {
                Apply(new(PlayerActionKind.FieldButtons, desired));
            }
            AdvanceInputFrame(world);
            if (events.LastFault is { } fault)
            {
                throw new EventScriptException(fault.Message);
            }
        }
        if (session.State.FieldButtonInput is { PhysicalHeld: not 0 } && (session.State is not { Scene: SceneKind.Field, FieldId: RubyDragonField } || !IsRubyDragonDuelActive(events)))
        {
            Apply(new(PlayerActionKind.FieldButtons, 0));
        }
        if (session.State is { Scene: SceneKind.Field, FieldId: RubyDragonField } && events.EventMemory.Read(1029, 1).RequireExact() == 2 && (events.EventMemory.Read(1031, 1).RequireExact() != playerHealth || events.EventMemory.Read(1032, 1).RequireExact() != dragonHealth))
        {
            ResetIdleDeadline();
        }
        if (++run.ScriptedInputSteps > 500)
        {
            throw new TimeoutException("The Ruby Dragon duel exceeded its bounded native input callbacks.");
        }
        return true;
    }

    private static bool IsRubyDragonDuelActive(EventEngine events)
    {
        return events.EventMemory.Read(1029, 1).RequireExact() == 2 && events.EventMemory.Read(1031, 1).RequireExact() > 0 && events.EventMemory.Read(1032, 1).RequireExact() > 0;
    }
}

internal sealed partial class GameWorld
{
    private JsmProgram? rubyDragonDuelProgram;
    private bool rubyDragonDuelSupported;

    internal bool HasRubyDragonDuelContract()
    {
        EnsureAutoPlayConditionSource();
        if (!ReferenceEquals(rubyDragonDuelProgram, autoPlayConditionProgram))
        {
            rubyDragonDuelProgram = autoPlayConditionProgram;
            rubyDragonDuelSupported = SupportsRubyDragonDuel(rubyDragonDuelProgram!);
        }
        return rubyDragonDuelSupported;
    }

    internal static bool SupportsRubyDragonDuel(JsmProgram program)
    {
        // NG-057: Some editions relocate instructions without changing the input and damage callbacks.
        return Contains(15, 82, [(PSHN_L, 128), (KEYSCAN, null), (PSHI_L, 0), (JPF, 4), (PSHN_L, 4), (PSHN_L, 37), (REQEW, 7),
                (PSHN_L, 16), (KEYON, null), (PSHI_L, 0), (JPF, 4), (PSHN_L, 4), (PSHN_L, 38), (REQEW, 7), (JMP, -16)]) &&
            Contains(7, 37, [(PSHN_L, 1), (POPM_B, 1028), (PSHM_B, 1028), (PSHN_L, 1), (CAL, 6), (JPF, 9), (PSHN_L, 128), (KEYSCAN, null)]) &&
            Contains(7, 38, [(PSHN_L, 6), (PSHN_L, 62), (REQ, 11)]) &&
            Contains(7, 36, [(PSHM_B, 1031), (PSHN_L, 40), (CAL, 1), (POPM_B, 1031)]) &&
            Contains(11, 56, Windup()) && Contains(11, 61, Windup()) &&
            Contains(11, 62, [(PSHM_B, 1032), (PSHN_L, 12), (CAL, 1), (POPM_B, 1032)]) &&
            Contains(11, 62, [(PSHN_L, 1215), (POPM_W, 256), (PSHN_L, 950), (PSHN_L, 0), (MAPJUMPO, null)]);

        static (Jsm.Opcode, int?)[] Windup() => [(PSHN_L, 47), (PSHN_L, 1), (CANIMEKEEP, 2), (PSHM_B, 1028), (PSHN_L, 0), (CAL, 6), (JPF, 4), (PSHN_L, 6), (PSHN_L, 36), (REQ, 7)];

        bool Contains(int actor, int script, (Jsm.Opcode Opcode, int? Parameter)[] sequence)
        {
            return (uint)actor < program.Objects.Count && program.Objects[actor].Scripts.SingleOrDefault(item => item.Id == script) is { } owner &&
                owner.ReachableOperations.Any(start => sequence.Select((expected, offset) => (expected, index: start + offset)).All(pair =>
                    owner.ContainsOperation(pair.index) && program.Operations[pair.index].Opcode == pair.expected.Opcode &&
                    (pair.expected.Parameter is not int parameter || parameter == program.Operations[pair.index].Parameter)));
        }
    }
}
