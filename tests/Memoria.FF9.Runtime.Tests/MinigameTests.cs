using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class MinigameTests
{
    internal static void Run(string? gameRoot)
    {
        EventTests.TestMapUpdates();
        QuadMistTests.Run(gameRoot);
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        TestCardChallenges(resources);
        SessionTests.TestFrogCount(resources);
        TestSwordFight(resources);
        TestHippaul(resources);
        TestJumpRope(resources, 103, 30, 12, 1100, 43, 0);
        TestJumpRope(resources, 2456, 16, 15, 445, 59, 10300);
        TestJumpRopeLoss(resources, 103, 6, 37, 0);
        TestJumpRopeLoss(resources, 2456, 3, 53, 10300);
        TestChocobo(resources);
    }

    private static void TestCardChallenges(Ff9Resources resources)
    {
        foreach (var (field, id, dialogue) in new[] { (110, 1, 210), (111, 5, 282), (2902, 6, 76) })
        {
            Ff9Session game = Enter(resources, field);
            FieldActor player = game.State.Actors[game.Machine.ControlId];
            FieldActor target = game.State.Actors[id];
            if (game.Machine.Find(id)!.Kind == EventObjectKind.Region)
            {
                Vector2 center = target.Region.Aggregate(Vector2.Zero, (sum, point) => sum + point) / target.Region.Length;
                player.Position = new Vector3(center.X, player.Position.Y, center.Y);
                if (field == 111)
                {
                    player.Direction = 0;
                    Require(game.CurrentPrompt() != InteractionPrompt.Cards, "facing away from the inn counter");
                    player.Direction = 128;
                }
            }
            else
            {
                player.Position = target.Position + new Vector3(0, 0, 50);
                player.Direction = 0;
            }
            Require(game.CurrentPrompt() == InteractionPrompt.Cards, $"challenge prompt on field {field}");
            byte[] ready = game.Capture();
            foreach (int action in new[] { Ff9Session.ConfirmButton, Ff9Session.ConfirmButton | Ff9Session.SpecialButton, Ff9Session.SpecialButton })
            {
                game = Ff9Session.Restore(resources, ready, false);
                List<(int, int)> calls = [];
                game.Interaction += (owner, tag) => calls.Add((owner, tag));
                game.Tick(new FieldInput(action));
                bool challenge = action == Ff9Session.SpecialButton;
                Require(calls.Contains((id, challenge ? 8 : 3)), $"card or talk request on field {field}");
                if (challenge)
                {
                    for (int tick = 0; tick < 15 && game.State.Dialogs.Count == 0; tick++)
                    {
                        game.Tick();
                    }
                    Require(game.State.Dialogs.Values.Any(dialog => dialog.TextId == dialogue), $"installed challenge dialogue on field {field}");
                }
            }
        }

        Ff9Session inn = Enter(resources, 111);
        FieldActor visitor = inn.State.Actors[inn.Machine.ControlId];
        visitor.Position = inn.State.Actors[8].Position + new Vector3(0, 0, 50);
        visitor.Direction = 0;
        Require(inn.CurrentPrompt() == InteractionPrompt.Exclamation, "ordinary inn conversation");
        bool talked = false;
        inn.Interaction += (id, tag) => talked |= id == 8 && tag == 3;
        inn.Tick(new FieldInput(Ff9Session.SpecialButton));
        Require(talked, "challenge button starts normal dialogue when the NPC lacks a card script");
    }

    private static void TestSwordFight(Ff9Resources resources)
    {
        Ff9Session game = Enter(resources, 64);
        SelectScript(game, 4, 1, 208);
        byte[] before = game.Capture();
        foreach (var (baseScore, audience) in new[] { (9, 9), (10, 13), (57, 72), (79, 100), (80, 100) })
        {
            game = Ff9Session.Restore(resources, before, false);
            byte[] map = game.Machine.MapVariables;
            BinaryPrimitives.WriteInt16LittleEndian(map.AsSpan(30), (short)(baseScore * 29));
            BinaryPrimitives.WriteInt16LittleEndian(map.AsSpan(32), 0);
            game.Tick();
            Require(game.State.MessageValues[0] == audience, $"audience for {baseScore} points");
            Require((game.State.MessageValues[1] == 10000) == (audience == 100), "the award uses the adjusted score after capping");
            Require(game.Machine.Globals[475] == audience, "the stage record uses the same displayed score");
            game = Ff9Session.Restore(resources, game.Capture(), false);
            game.Tick();
            Require(game.State.MessageValues[0] == audience, "restoring the audience dialogue does not repeat the bonus");
        }
    }

    private static void TestHippaul(Ff9Resources resources)
    {
        Ff9Session game = Enter(resources, 1850);
        Require(game.Machine.Request(15, 17, 0), "start Vivi's running loop");
        game.Tick();
        Step(Ff9Session.CancelButton, 28);
        game = Ff9Session.Restore(resources, game.Capture(), false);
        Step(0, 23);
        Step(Ff9Session.CancelButton, 18);
        Step(0, 13);
        Step(Ff9Session.SpecialButton, 28);
        foreach (int remaining in new[] { 23, 18, 13, 8, 3, 0, 0 })
        {
            Step(0, remaining);
        }

        void Step(int button, int expected)
        {
            float previous = game.State.Actors[15].Position.Z;
            game.Tick(new FieldInput(button));
            Require(game.Machine.MapVariables[36] == expected, $"race velocity {expected}");
            Require(game.State.Actors[15].Position.Z == previous + expected, "the movement command consumes the adjusted velocity");
        }
    }

    private static void TestJumpRope(Ff9Resources resources, int field, int actor, int tag, int input, int counter, ushort scenario)
    {
        Ff9Session game = Enter(resources, field, scenario);
        SelectScript(game, actor, tag, input);
        byte[] map = game.Machine.MapVariables;
        BinaryPrimitives.WriteInt16LittleEndian(map.AsSpan(counter - 6), 88);
        BinaryPrimitives.WriteInt16LittleEndian(map.AsSpan(counter - 4), 87);
        BinaryPrimitives.WriteInt16LittleEndian(map.AsSpan(counter), 99);
        game.Tick();
        Require(game.Machine.Find(actor)?.ProgramCounter == input && map[counter] == 99, "no jump without a button edge");
        byte[] waiting = game.Capture();
        foreach (int button in new[] { Ff9Session.ConfirmButton, Ff9Session.SpecialButton })
        {
            game = Ff9Session.Restore(resources, waiting, false);
            game.Tick(new FieldInput(button));
            Require(game.Machine.MapVariables[counter] == 100 && game.State.MessageValues[2] == 100, $"jump count and message for field {field}");
            game = Ff9Session.Restore(resources, game.Capture(), false);
            game.Tick(new FieldInput(button));
            Require(game.Machine.MapVariables[counter] == 100, "holding through the landing does not add another jump");
        }
    }

    private static void TestJumpRopeLoss(Ff9Resources resources, int field, int left, int position, ushort scenario)
    {
        Ff9Session game = Enter(resources, field, scenario);
        int phase = position + 4;
        game.Machine.MapVariables[phase] = 5;
        for (int tick = 0; tick < 20; tick++)
        {
            game.Tick();
        }

        // The loss sequence parks the rope at 128. Each script starts its
        // motion before writing the frame range for the following tick.
        for (int tick = 0; tick < 4; tick++)
        {
            if (tick == 2)
            {
                game = Ff9Session.Restore(resources, game.Capture(), false);
            }
            game.Tick();
            Require(game.Machine.MapVariables[position] == 128, $"rope stops after a miss on field {field}");
            CheckPose(16, 17);
        }

        game.Machine.MapVariables[phase] = 0;
        game.Tick();
        CheckPose(16, 17);
        game.Tick();
        CheckPose(16, 17);
        game.Tick();
        CheckPose(17, 18);

        void CheckPose(int hands, int rope)
        {
            Require(game.State.Actors[left].Animation.Frame == hands && game.State.Actors[left + 1].Animation.Frame == hands, $"both girls hold the scripted arm pose on field {field}");
            Require(game.State.Actors[left + 3].Animation.Frame == rope, $"rope follows the scripted rotation on field {field}");
        }
    }

    private static void TestChocobo(Ff9Resources resources)
    {
        foreach (var (field, tag) in new[] { (2950, 22), (2951, 23), (2952, 18) })
        {
            Ff9Session game = Enter(resources, field);
            Require(game.Machine.Request(0, tag, 0), $"start treasure timer on field {field}");
            game.Tick();
            Require(game.Progress.TimerRunning && game.Progress.TimerVisible && game.Progress.DisplayedTimerSeconds == 60, "the first displayed minute follows the timer initialization");
            game = Ff9Session.Restore(resources, game.Capture(), false);
            game.Tick();
            Require(game.Progress.TimerTicks == 61 * Ff9Session.FieldTicksPerSecond - 1, "the countdown survives restore and resumes once");
            MovementTests.Commands(game, [0xef, 0, 3, 4]).Tick();
            Require(game.State.HereIcon == 0, "the treasure hunt HUD suppresses even a forced scripted marker");
            game.Progress.TimerRunning = false;
            game.Tick();
            MovementTests.Commands(game, [0xef, 0, 3, 4]).Tick();
            Require(game.State.HereIcon == 60, "the marker is available again when the treasure timer stops");
        }

        Ff9Session forest = Enter(resources, 2950);
        forest.Progress.TimerVisible = true;
        forest.Progress.TimerRunning = true;
        forest.Progress.TimerTicks = 620;
        SelectScript(forest, 4, 1, 3075);
        forest.Tick();
        Require(forest.Progress.TimerRunning && forest.Progress.TimerSeconds == 31, "the ten-second bonus restarts the script countdown");
        forest.Tick(new FieldInput(Ff9Session.SpecialButton));
        Require(forest.Machine.MapVariables[35] == 99, "the dig key reaches the treasure search");

        foreach (bool full in new[] { false, true })
        {
            forest = Enter(resources, 2950);
            const int item = 236;
            if (full)
            {
                forest.Progress.AddItem(item, 99 - forest.Progress.ItemCount(item));
            }
            int before = forest.Progress.ItemCount(item);
            SelectScript(forest, 0, 24, 4776, locals => locals[4] = item);
            forest.Tick();
            int expected = full ? 99 : before + 1;
            Require(forest.Progress.ItemCount(item) == expected, "treasure reward observes the stack limit");
            Require(forest.State.Dialogs.Values.Single().TextId == (full ? 315 : 311), "treasure dialogue distinguishes a full stack");
            forest = Ff9Session.Restore(resources, forest.Capture(), false);
            forest.Tick();
            Require(forest.Progress.ItemCount(item) == expected, "resuming the reward message cannot duplicate the item");
        }
    }

    private static Ff9Session Enter(Ff9Resources resources, int field, ushort scenario = 0)
    {
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        BinaryPrimitives.WriteUInt16LittleEndian(game.Machine.Globals, scenario);
        game.ChangeField(field);
        for (int tick = 0; tick < 6; tick++)
        {
            game.Tick();
        }
        Require(game.State.Map == field && game.Battle == null, $"initialize field {field}");
        return game;
    }

    // Keep the installed program and initialized actors. Pause unrelated scripts while checking one interaction.
    private static void SelectScript(Ff9Session game, int actor, int tag, int pc, Action<byte[]>? prepare = null)
    {
        EventSnapshot snapshot = game.Machine.Capture();
        EventObjectSnapshot target = snapshot.Objects.Single(obj => obj.Id == actor);
        prepare?.Invoke(target.Locals);
        for (int i = 0; i < snapshot.Objects.Length; i++)
        {
            EventObjectSnapshot obj = snapshot.Objects[i];
            snapshot.Objects[i] = obj == target
                ? obj with { Current = new EventFrameSnapshot(tag, 1, pc, null, null, 0, null, false), Suspended = [] }
                : obj with { Current = obj.Current with { Delay = 240 } };
        }
        game.Machine.Restore(snapshot);
    }

    private static void Require(bool actual, string contract)
    {
        if (!actual)
        {
            throw new InvalidOperationException($"Mini-game check failed for {contract}.");
        }
    }
}
