using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const int StudyPanelPowerField = 234;
    private const int StudyPanelField = 235;
    private const string ClassroomProgram = "92C34590F0A0A0A0DBDEA6F8CE6F3F37907DAE45406398F0567DD19F19B153E7";
    private const string RemasteredOverlayClassroomProgram = "5EC9DE2711DBCC1917579BC118064109604EF564BA3BB3A8E13EB2567FEE1944";
    private const string StudyPanelPowerProgram = "215F08DA296045DE8EFCA12187BC87D587381A23D79AB1AE604A67BEBD6E841E";
    private const string ClassicStudyPanelProgram = "E19893FABFCD75E7FFD36D63ACC3C73EADA253252B97A531DBD84BC05AC71E29";
    private const string RemasteredStudyPanelProgram = "D4967E6668BB2366B17B6834329A532439D08BCEA4B83AFA399457FFB51844D7";

    private bool HasStarterGuardians => session.State.CharacterVitals is { } vitals && (vitals.GuardianForces[0].Flags & vitals.GuardianForces[1].Flags & 1) != 0;

    // NG-136: The personal desk starts the ordinary tutorial route before leaving the classroom.
    private AutoPlayPlanStep? StrategicStarterDeskPassage(string visit, GameWorld world)
    {
        if (!StrategicCombatEnabled || visit != "232:14" || HasStarterGuardians)
        {
            return null;
        }

        if (world.ReadAutoPlayFieldProgramHash(232) is not (ClassroomProgram or RemasteredOverlayClassroomProgram) ||
            world.ReadAutoPlayFieldProgramHash(StudyPanelPowerField) != StudyPanelPowerProgram ||
            world.ReadAutoPlayFieldProgramHash(StudyPanelField) is not (ClassicStudyPanelProgram or RemasteredStudyPanelProgram))
        {
            throw new NotSupportedException("Strategic autoplay requires the original classroom and study-panel progression programs.");
        }

        return AvailableProgressionPassage(visit, "232:line-action:23") ?? throw new NotSupportedException("Strategic autoplay requires the original classroom desk action before departure.");
    }

    private bool TryChooseStrategicStarterPanelPower(DialogueState dialogue, string key)
    {
        if (!StrategicCombatEnabled || session.State.FieldId != StudyPanelPowerField || session.State.WorldEntryMemory?.StoryWord != 14 ||
            dialogue is not { ObjectId: 11, ScriptId: 48 or 49, FirstChoice: 1, LastChoice: 2 } ||
            dialogue.MessageId != (HasStarterGuardians ? 8 : 2) || getWorld().ReadAutoPlayFieldProgramHash(StudyPanelPowerField) != StudyPanelPowerProgram)
        {
            return false;
        }

        const int choice = 1;
        run.DialogueSelections[key] = choice;
        run.ActiveSelections?.Add(new(key, choice));
        Apply(new(PlayerActionKind.Choose, choice));
        return true;
    }

    private bool TryDriveStrategicStarterPanel(GameWorld world)
    {
        if (StrategicCombatEnabled && session.State.FieldId == StudyPanelPowerField && session.State.WorldEntryMemory?.StoryWord == 14 &&
            world.CurrentDialogue is { CanConfirm: false, ObjectId: 11, ScriptId: 48 or 49, MessageId: 2 or 8, FirstChoice: 1, LastChoice: 2 } &&
            world.ReadAutoPlayFieldProgramHash(StudyPanelPowerField) == StudyPanelPowerProgram)
        {
            AdvanceInputFrame(world);
            return true;
        }

        EventEngine events = world.Events;
        if (!StrategicCombatEnabled || session.State.WorldEntryMemory?.StoryWord != 14 || !HasScriptedInputOwner(world, StudyPanelField, allowControlled: false))
        {
            return false;
        }

        int back = world.ReadAutoPlayFieldProgramHash(StudyPanelField) switch
        {
            ClassicStudyPanelProgram => 16,
            RemasteredStudyPanelProgram => 32,
            _ => throw new NotSupportedException("Strategic autoplay requires a supported original study-panel program.")
        };
        if (events.EventMemory.Read(1024, 1).Values is not [2] || events.EventMemory.Read(1025, 1).Values is not [0] ||
            events.DiscoverScriptedInput(1) is not { } input)
        {
            AdvanceInputFrame(world);
            return true;
        }

        bool departing = HasStarterGuardians;
        int mapped = departing ? back : 64;
        ScriptedInputQuery query = new(1, 8, departing ? 35 : 75, "KEYSCAN", mapped);
        if (!input.Queries.Contains(query))
        {
            throw new NotSupportedException("Strategic autoplay requires the study-panel scanner's original tutorial and exit inputs.");
        }
        ushort physical = (session.State.InputConfiguration ?? throw new NotSupportedException("Study-panel input requires its saved input mapping.")).RawForMappedPulse((ushort)mapped);
        if (!PulseScriptedInput(physical, input with { Masks = [physical], Queries = [query] }, allowControlled: false))
        {
            return true;
        }

        ResetIdleDeadline();
        if (departing)
        {
            // The exit request waits while the scanner remains active. Let that request retire.
            for (int frame = 0; frame < 120 && HasScriptedInputOwner(world, StudyPanelField, allowControlled: false); frame++)
            {
                AdvanceInputFrame(world);
            }
            if (session.State.FieldId == StudyPanelField)
            {
                throw new NotSupportedException("The original study-panel exit request did not return to its power dialogue.");
            }
        }
        return true;
    }
}
