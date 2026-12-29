using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeCondorPlayTests
{
    internal static void Run(Ff7Installation installation, CombinedSessionSave envelope, Ff7CondorResources resources)
    {
        using Ff7Session session = Ff7Session.Restore(installation, envelope.Ff7!);
        session.AdvanceTick();
        Ff7CondorRuntime game = session.Condor!;
        Check(resources.ReadDamage(2, 18) == 40 && resources.ReadDamage(18, 2) == 15 && resources.ReadDamage(3, 19) == 52 && resources.RepairAmount == 10, "The original Condor matchup matrix or repair quantity changed.");
        for (int attack = 0; attack < Ff7CondorResources.AttackCount; attack++)
        {
            Ff7CondorRuntime probe = new(resources, game.Request, attack, 400, 1);
            for (int i = 0; i < 50000 && !probe.Finished; i++)
            {
                ushort input = Ff7CondorAutoPlay.ChooseInput(probe);
                probe.Advance(input, (ushort)(input & ~probe.PreviousInput));
            }
            Check(probe.Finished && probe.NativeFieldResult == 1 && probe.Frame.Enemies.Any(Ff7CondorUnit.ReachedShed), $"Condor attack {attack} did not reach the shed with an empty deployment.");
        }

        void Tick(ushort input = 0)
        {
            session.SetCondorInput(input, (ushort)(input & ~game.PreviousInput));
            session.AdvanceTick();
        }
        void Press(ushort input)
        {
            Tick(input);
            Tick();
        }
        void Move(int x, int y)
        {
            for (int i = 0; i < 1024; i++)
            {
                Ff7CondorFrame frame = game.Frame;
                int dx = x - frame.CursorX;
                int dy = y - frame.CursorY;
                if (dx == 0 && dy == 0)
                {
                    return;
                }
                int delta = dx == 0 ? dy : dx;
                int direction = dx != 0 ? dx > 0 ? 0x2000 : 0x8000 : dy > 0 ? 0x4000 : 0x1000;
                Tick((ushort)direction);
                if (Math.Abs(delta) <= 5)
                {
                    Tick();
                }
            }
            throw new InvalidOperationException($"Cursor could not move to ({x},{y}) in {game.Menu}.");
        }
        void Buy(int x, int y, int type)
        {
            Move(x, y);
            Check(game.Frame.CanPlace, $"Invalid Condor location {x},{y}.");
            Press(0x20);
            Check(game.Menu == Ff7CondorMenu.Recruit, "No recruitment menu appeared.");
            for (int i = 0; i < 120 && game.Frame.Choices[game.MenuSelection].Type != type; i++)
            {
                Tick(0x2000);
            }
            Check(game.Frame.Choices[game.MenuSelection].Type == type, $"Unit {type} unavailable.");
            uint funds = game.Funds;
            Press(0x20);
            Check(game.Funds == funds - resources.ReadUnitType(type).Price && game.Frame.Allies.Any(u => u.Type == type && u.X == x && u.Y == y), "Recruitment did not debit the selected native price once.");
        }
        for (int i = 0; i < 180 && game.Phase == Ff7CondorPhase.Introduction; i++)
        {
            Tick();
        }
        Move(256, 664);
        CheckRecruitment(resources, game.Capture());
        Buy(256, 664, 2);
        Buy(96, 664, 2);
        Buy(64, 664, 3);
        Buy(288, 664, 3);
        Press(0x40);
        Press(0x1000);
        Press(0x20);
        for (int i = 0; i < 240 && game.Phase == Ff7CondorPhase.CombatIntroduction; i++)
        {
            Tick();
        }
        Press(0x800);
        Check(game.Menu == Ff7CondorMenu.Pause, "The combat pause did not open.");
        Press(0x800);
        Press(1);
        for (int y = 704; y <= 904; y += 40)
        {
            Buy(272, y, 2);
        }
        Buy(304, 920, 2);
        Move(272, 904);
        Press(0x20);
        Check(game.Menu == Ff7CondorMenu.Commands, "The deployed attacker cannot take orders.");
        Press(0x20);
        Check(game.Menu == Ff7CondorMenu.Target, "The attacker's move command has no target cursor.");
        Move(288, 992);
        Press(0x20);
        Check(game.Frame.Allies[^2].TargetY != 0, "The issued command did not leave a movement target.");
        for (int i = 0; i < 5000 && game.Frame.Allies.All(unit => unit.DuelSlot < 0); i++)
        {
            Tick();
        }
        Check(game.Frame.Allies.Any(unit => unit.DuelSlot >= 20) && session.CanSaveMemoria, "The active Condor duel cannot be captured.");
        using MemoryStream entered = new();
        CombinedSessionCodec.Write(entered, envelope with { Ff7 = session.Capture() });
        entered.Position = 0;
        CombinedSessionSave reopened = CombinedSessionCodec.Read(entered);
        Check(reopened.Ff8Payload.AsSpan().SequenceEqual(envelope.Ff8Payload) && reopened.Mappings.SequenceEqual(envelope.Mappings), "The Condor save changed the suspended guest campaign or its assignments.");
        using Ff7Session cold = Ff7Session.Restore(installation, reopened.Ff7!);
        Ff7CondorRuntime restored = cold.Condor!;
        for (int i = 0; i < 5000 && session.Condor is not null; i++)
        {
            Tick();
            cold.AdvanceTick();
        }
        Check(session.Condor is null && cold.Condor is null && game.Finished && game.NativeFieldResult == 0 && game.Frame.NextEnemy < game.Frame.WaveSize, "Clearing the live attackers did not return victory before the delayed reinforcements.");
        Check(JsonSerializer.Serialize(game.Capture()) == JsonSerializer.Serialize(restored.Capture()), "The cold duel changed the outcome, clock, funds, units or RNG.");
        Check(session.MapId == 356 && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xAC) == 0 && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xAA) == game.AllyCount && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xAF) == 0 && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 0xAB) == game.Frame.NextEnemy, "The victory did not publish its real defense counters to the field.");
        Check(session.Progress.Gil == game.Funds && session.Progress.BattleRng?.CrtSeed == game.RandomSeed && cold.Progress.Gil == game.Funds && cold.Progress.BattleRng?.CrtSeed == game.RandomSeed, "The return lost a purchase or the Condor random stream.");
        for (int i = 0; i < 180 && session.Host.Process.Dialogues.Length == 0 && session.Battle is null && session.Host.Process.Movie is not { Playing: true }; i++)
        {
            session.AdvanceTick();
            cold.AdvanceTick();
        }
        foreach (Ff7Session returned in new[] { session, cold })
        {
            Check(returned.Battle is null && returned.Host.Process.Dialogues.Any(dialogue => dialogue.Text == 44) && returned.Machine.Capture().Entities[11].ProgramCounter == 0x15CE, "The original field did not consume the successful defense through its victory dialogue.");
        }
        Console.WriteLine($"Condor: all seven empty defenses, roster purchases, commands, cold duel and field victory passed. Allies {game.AllyCount}, deployed enemies {game.Frame.NextEnemy}, spent {game.Capture().Spent}.");
    }

    private static void CheckRecruitment(Ff7CondorResources resources, Ff7CondorSnapshot deployment)
    {
        Ff7CondorRuntime Copy(Ff7CondorSnapshot snapshot) => new(resources, snapshot.Request, snapshot.Attack, snapshot.Funds, snapshot.RandomSeed, JsonSerializer.Deserialize<Ff7CondorSnapshot>(JsonSerializer.Serialize(snapshot))!);
        for (int mask = 0; mask <= 3; mask++)
        {
            Ff7CondorRuntime offered = Copy(deployment with { RecruitFlags = mask });
            offered.Advance(0x20, 0x20);
            Check(offered.Frame.Choices.Count == 8 + (mask & 1) + (mask >> 1) && offered.Frame.Choices.Any(row => row.Type == 6) == ((mask & 2) != 0) && offered.Frame.Choices.Any(row => row.Type == 8) == ((mask & 1) != 0), "Condor upgrades did not follow both field flags.");
            int sector = 4096 / offered.Frame.Choices.Count;
            for (int i = 0; i < (sector - 1) / 48; i++)
            {
                offered.Advance(0x2000, 0);
            }
            Ff7CondorChoice displayed = offered.Frame.Choices[offered.MenuSelection];
            offered.Advance(0x20, 0x20);
            Check(offered.Frame.Allies.Single().Type == displayed.Type && offered.Funds == deployment.Funds - displayed.Cost, "Confirm charged a different offer at the edge of a rotating selection.");
        }
        Ff7CondorRuntime menu = Copy(deployment with { RecruitFlags = 3 });
        menu.Advance(0x20, 0x20);
        Ff7CondorSnapshot open = menu.Capture();
        Dictionary<int, Ff7CondorUnitState> units = [];
        foreach (Ff7CondorChoice row in menu.Frame.Choices)
        {
            Ff7CondorRuntime run = Copy(open);
            for (int i = 0; i < 100 && run.Frame.Choices[run.MenuSelection].Type != row.Type; i++)
            {
                run.Advance(0x2000, 0);
            }
            run.Advance(0x20, 0x20);
            Ff7CondorUnitState unit = run.Frame.Allies.Single();
            units.Add(unit.Type, unit);
            Check(unit.Type == row.Type && run.Funds == deployment.Funds - row.Cost && unit.Hp == resources.ReadUnitType(unit.Type).Hp && unit.Hp == unit.MaxHp, "A recruit used the wrong native price or HP.");
            if (unit.Type is >= 5 and <= 8)
            {
                Check(run.Menu == Ff7CondorMenu.Rotate, "An artillery purchase skipped its direction selector.");
                Ff7CondorRuntime refund = Copy(run.Capture());
                refund.Advance(0x40, 0x40);
                Check(refund.Funds == deployment.Funds && refund.AllyCount == 0 && refund.Capture().Spent == 0, "Canceling placement did not refund the pending purchase.");
                run.Advance(0x8000, 0);
                run.Advance(0x20, 0x20);
                Check(run.Frame.Allies.Single().Direction == 32, "Placing artillery lost its selected direction.");
            }
            run.Advance(0x40, 0x40);
            run.Advance(0x1000, 0x1000);
            run.Advance(0x20, 0x20);
            for (int i = 0; i < 240 && run.Phase != Ff7CondorPhase.Combat; i++)
            {
                run.Advance(0, 0);
            }
            Check(run.Phase == Ff7CondorPhase.Combat, "The configured defense did not finish its introduction.");
            Ff7CondorSnapshot combat = run.Capture() with { CursorX = unit.X, CursorY = unit.Y, MapY = unit.Y - 104 };
            run = Copy(combat);
            run.Advance(0x20, 0x20);
            Check(run.Menu == Ff7CondorMenu.Commands, "A friendly unit has no commands.");
            if (unit.Type is >= 5 and <= 8)
            {
                run.Advance(0x4000, 0x4000);
                run.Advance(0x20, 0x20);
                Check(run.AllyCount == 0 && run.Funds == combat.Funds, "Dismantling a committed emplacement refunded its purchase.");
                run = Copy(combat);
            }
            else if (unit.Type == 13)
            {
                run.Advance(0x4000, 0x4000);
                run.Advance(0x20, 0x20);
            }
            else
            {
                run.Advance(0x40, 0x40);
            }
            if (unit.Type is >= 5 and <= 8 or 13)
            {
                for (int i = 0; i < 500 && run.Frame.Projectiles.Count == 0; i++)
                {
                    run.Advance(0, 0);
                }
                Check(run.Frame.Projectiles.Count == (unit.Type == 6 ? 3 : 1), "Artillery or a worker failed to create its native projectile group.");
                Ff7CondorRuntime cold = Copy(run.Capture());
                for (int i = 0; i < 160; i++)
                {
                    run.Advance(0, 0);
                    cold.Advance(0, 0);
                }
                Check(JsonSerializer.Serialize(run.Capture()) == JsonSerializer.Serialize(cold.Capture()), "Projectile continuation diverged after restoring.");
            }
        }
        CheckUnitContacts(resources, deployment, units);
        Ff7CondorRuntime poor = Copy(deployment with { Funds = 399 });
        poor.Advance(0x20, 0x20);
        poor.Advance(0x20, 0x20);
        Check(poor.Menu == Ff7CondorMenu.Recruit && poor.AllyCount == 0 && poor.Funds == 399 && poor.Frame.Choices.All(row => !row.Available), "The recruitment menu allowed insufficient funds.");
    }

    private static void CheckUnitContacts(Ff7CondorResources resources, Ff7CondorSnapshot deployment, Dictionary<int, Ff7CondorUnitState> units)
    {
        Ff7CondorGeometry.TerrainCell[] terrain = resources.TerrainCells.Select(cell => Ff7CondorGeometry.ReadCell(cell.Span)).ToArray();
        IReadOnlyList<Ff7CondorEnemyWave> wave = resources.ReadWave(deployment.Attack);
        Ff7CondorUnitState enemy = Ff7CondorUnit.Spawn(resources, terrain, wave[0], 20, 0) with { WaveIndex = 0 };
        Ff7CondorSnapshot active = deployment with { Phase = Ff7CondorPhase.Combat, NextEnemy = 1, Enemies = [enemy] };
        Ff7CondorRuntime Simulate(Ff7CondorSnapshot start, int ticks)
        {
            Ff7CondorRuntime trial = new(resources, start.Request, start.Attack, start.Funds, start.RandomSeed, start);
            for (int tick = 0; tick < ticks; tick++)
            {
                trial.Advance(0, 0);
            }
            return trial;
        }
        Ff7CondorUnitState shooter = units[4] with { X = 288, Y = 944, Cell = Ff7CondorUnit.FindCell(terrain, 288, 944, -1), Timer = 1, Delay = 0 };
        Ff7CondorRuntime ranged = Simulate(active with { Allies = [shooter] }, 25);
        Check(ranged.Frame.Enemies.Single().Hp == enemy.Hp - resources.ReadDamage(4, enemy.Type), "A shooter did not deliver the ranged damage from its native matchup.");
        Ff7CondorUnitState repairer = units[12] with { Slot = 1, State = 5, TargetSlot = 0, Timer = 1 };
        Ff7CondorUnitState injured = units[2] with { Hp = units[2].MaxHp - 7, Timer = 2 };
        Ff7CondorRuntime repaired = Simulate(active with { Allies = [injured, repairer] }, 14);
        Check(repaired.Frame.Allies.First().Hp == injured.MaxHp, "The Repairer did not publish the pending heal on the recipient's next update or cap it at maximum HP.");
        Ff7CondorProjectile mine = new(11, 0, enemy.X, enemy.Y, 0, 0, 0);
        Ff7CondorRuntime triggered = Simulate(active with { Allies = [units[13] with { MinePlaced = true }], Projectiles = [mine] }, 40);
        Check(!triggered.Frame.Allies.Single().MinePlaced && triggered.Frame.Enemies.Single().Hp < enemy.Hp, "The mine did not release its owner and resolve its blast against a live enemy.");
        int index = wave.Select((row, i) => (row, i)).Single(entry => entry.row.RowType == 16).i;
        Ff7CondorUnitState commander = Ff7CondorUnit.Spawn(resources, terrain, wave[index], 21, 0) with { WaveIndex = index, State = 1, Timer = 1 };
        Ff7CondorRuntime alone = Simulate(active with { NextEnemy = index + 1, Enemies = [commander] }, 1);
        Check(alone.Frame.Enemies.Single().Path == 10 && alone.Frame.Enemies.Single().BehaviorMode == 0, "The last commander did not take the native reserve route.");
        Ff7CondorRuntime defeated = Simulate(active with { NextEnemy = index + 1, Enemies = [enemy, commander with { Hp = 0, Motion = 4, MotionFrames = 2 }] }, 1);
        Check(defeated.Phase == Ff7CondorPhase.Victory && defeated.EnemyCount == 1, "The commander's retirement did not end the attack while another soldier remained.");
        Simulate(defeated.Capture(), 1);
        Ff7CondorRuntime lostWorker = Simulate(active with { Allies = [units[13] with { Hp = 0, Motion = 4, MotionFrames = 2, MinePlaced = true }], Projectiles = [mine with { X = 128, Y = 664 }] }, 1);
        Ff7CondorRuntime replacement = Simulate(lostWorker.Capture() with { Allies = [units[5] with { State = 3, Timer = 1, Delay = 0 }] }, 1);
        Ff7CondorUnitState moving = units[2] with { X = 255, TargetX = 256, TargetY = 664, VelocityX = 256, Evading = true };
        Ff7CondorUnitState arrived = Ff7CondorUnit.Move(resources, terrain, moving);
        Ff7CondorRuntime returning = Simulate(active with { Allies = [units[2]], Menu = Ff7CondorMenu.Target, SelectedSlot = 0 }, 0);
        for (int i = 0; i < 4; i++)
        {
            ushort input = Ff7CondorAutoPlay.ChooseInput(returning);
            returning.Advance(input, (ushort)(input & ~returning.PreviousInput));
        }
        Check(replacement.Frame.Allies.Single().State == 4, "An old worker's mine prevented a replacement emplacement from reloading.");
        Check(arrived.X == 256 && arrived.TargetX == 0, "Terrain steering overshot the destination by one pixel.");
        Check(returning.Menu == Ff7CondorMenu.None, "Autoplay did not release Cancel between target and command selection.");
        Ff7CondorRuntime reused = Simulate(active with { NextEnemy = 24, Enemies = [], SpawnClock = (uint)wave[24].SpawnTime * 60 }, 1);
        Check(reused.Frame.Enemies.Single() is { WaveIndex: 24, Slot: 20 }, "The wave index was confused with the recycled enemy slot.");
        Simulate(reused.Capture(), 1);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
