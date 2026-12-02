using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private const string CastleGalleryProgram = "3EB51619ACC45C3FC506F746B6BECD106585BF2E2663983E46E1850C4939861F";
    private const string CastleGalleryStairProgram = "CC24578C4EB2208C05E68B4F7DFFE7BC081609448FFF48193DE4D318409E78A4";
    private const string CastleGalleryUpperProgram = "B56C382119039FF78DDC024F3FAE0B8D3C0CEF7B709CE57E001F1ECCD9330982";
    private const string CastleGalleryTitleProgram = "2F4D66160156F40D5A5B0FAB81A0BCD70D29F5B92C9DD6061F1EA959C0D427C3";

    private bool WantsCastleGallery(GameWorld world)
    {
        const int spells = (byte)(NativeCommandSeal.Magic | NativeCommandSeal.Draw);
        return StrategicCombatEnabled && session.State.Scene == SceneKind.Field && world.Events.FieldId is >= 556 and <= 596 &&
            ReadStoryWord(session.State) == 4050 && world.Events.EventMemory.Read(334, 1).Values is [int released] &&
            (released & spells) == spells && (released & (byte)NativeCommandSeal.LimitBreak) == 0 &&
            world.ReadAutoPlayFieldProgramHash(557) == CastleGalleryProgram &&
            world.ReadAutoPlayFieldProgramHash(558) == CastleGalleryStairProgram &&
            world.ReadAutoPlayFieldProgramHash(559) == CastleGalleryUpperProgram &&
            world.ReadAutoPlayFieldProgramHash(579) == CastleGalleryTitleProgram;
    }

    private string? CastleGalleryPassage(GameWorld world, Func<string, bool> available)
    {
        // NG-083: Use native painting contacts, then let the title script admit its guardian.
        int field = world.Events.FieldId;
        if (world.Events.EventMemory.Read(372, 1).Values is [int guardians] && (guardians & 16) != 0)
        {
            return field == 557 ? new[] { "557:push:6", "557:talk:6" }.FirstOrDefault(available) : CastleGatewayToward(world, 557, available);
        }

        int[] seen = ReadCastleGalleryTitles(world);
        int destination = !seen.Contains(4) ? 557 : !seen.Contains(6) ? 558 : !seen.Contains(8) ? 559 : 557;
        if (field != destination)
        {
            return CastleGatewayToward(world, destination, available);
        }
        return (field, seen.Contains(4) && seen.Contains(6) && seen.Contains(8)) switch
        {
            (557, false) => new[] { "557:line-action:13", "557:line:13" }.FirstOrDefault(available),
            (558, false) => new[] { "558:line-action:7", "558:line:7" }.FirstOrDefault(available),
            (559, false) => new[] { "559:line-action:6", "559:line:6" }.FirstOrDefault(available),
            (557, true) => new[] { "557:line-action:7", "557:line:7", "557:line-action:14", "557:line:14" }.FirstOrDefault(available),
            _ => null
        };
    }

    private static int[] ReadCastleGalleryTitles(GameWorld world) =>
        Enumerable.Range(321, 12).Select(address => world.Events.EventMemory.Read(address, 1).RequireExact()).Where(id => id > 0).ToArray();

    internal static int? CastleGalleryTitleChoice(DialogueState dialogue, int[] titles)
    {
        if (dialogue is not { Channel: 0, ObjectId: 4, ScriptId: 17, FirstChoice: 0, LastChoice: 2 } || titles.Length != 3)
        {
            return null;
        }
        int? title = dialogue.Operation switch { 1261 => 8, 1467 => 4, 1682 => 6, _ => null };
        return title is int id && Array.IndexOf(titles, id) is int row and >= 0 ? row : null;
    }

    private int? CastleGalleryChoice(GameWorld world, DialogueState dialogue)
    {
        if (!WantsCastleGallery(world))
        {
            return null;
        }
        return world.Events.FieldId switch
        {
            579 => CastleGalleryTitleChoice(dialogue, ReadCastleGalleryTitles(world)),
            583 when world.ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram => CastleReadinessDecline(dialogue),
            _ => null
        };
    }

    internal static int? CastleReadinessDecline(DialogueState dialogue) =>
        dialogue is { Channel: 4, ObjectId: 9, ScriptId: 70, Operation: 557 or 587 or 617 or 647, FirstChoice: 2, LastChoice: 3 } ? 3 : null;
}
