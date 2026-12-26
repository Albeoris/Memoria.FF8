using System.Buffers.Binary;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestWorldTitleProgress(Ff9Resources resources)
    {
        Ff9Session session = StartField(resources, 9005, 9605);
        Advance(session, game => game.Progress.World!.TitlePhase(game.State.Frame) == 1, 780);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 9605, "world introduction waits for its scripted title");
        session = Ff9Session.Restore(resources, session.Capture());
        int first = session.State.Frame;
        Advance(session, game => game.State.Frame > first, 3);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 9615, "first title draw advances the scenario");
        session = Ff9Session.Restore(resources, session.Capture());
        Advance(session, game => game.Progress.World!.TitlePhase(game.State.Frame) == 3, 300);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 9615 && session.Progress.World?.Title == 2, "restoring during the fade keeps the same title and does not advance twice");
    }
}
