using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7DoubleCommandMenuTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmAndPointerKeepDoubleCommandsWithTheirOwnerUntilTheSecondTarget(bool mouse)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the installed original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 300);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7CharacterState[] members = original.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[29] = 12;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        byte[] materia = [19, 20, 21, 49, 50, 74, 75];
        for (int index = 0; index < materia.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(96 + index * 4), materia[index]);
        }
        members[0] = members[0] with { NativeRecord = record };
        Ff7Progress progress = original.Progress with { Party = [0, 1, 255], Characters = members, Inventory = [new(0, 1), new(1, 1)], FullCombatEnabled = true };
        Ff7BattleSession Open(Ff7Progress source, Ff7BattleSnapshot? snapshot = null) => new(formation, source, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, commandResources: commands, installation: installation);
        Ff7BattleSnapshot Ready(Ff7Progress source)
        {
            Ff7BattleSnapshot initial = Open(source).Capture();
            return initial with
            {
                Intro = null,
                Actors = initial.Actors.Select(actor => actor.Actor.Slot < 3
                    ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true, Actor = actor.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } }
                    : actor with { Gauge = 0, AwaitingTurn = false }).ToArray()
            };
        }

        Ff7BattleSnapshot ready = Ready(progress);
        CheckPair(Ff7BattleCommand.Item, 0x17, 0, 1, 0, 1, 1, 2);
        CheckPair(Ff7BattleCommand.Magic, 0x15, 27, 30, 4, 5, 0x10, 0x20);
        CheckPair(Ff7BattleCommand.Summon, 0x16, 0x38, 0x39, 4, 5, 0x30, 0x30);

        Ff7Progress single = progress with { Inventory = [new(0, 1)] };
        Ff7BattleSession last = Open(single, Ready(single));
        Menu input = new(installation, last, mouse);
        string before = JsonSerializer.Serialize(last.Capture());
        input.Open(Ff7BattleCommand.Item, commands.Name(0x17));
        input.Select(0);
        input.Target(0);
        Assert.Empty(input.Groups());
        input.Confirm();
        Assert.Empty(input.Groups());
        Assert.Equal(before, JsonSerializer.Serialize(last.Capture()));
        input.Cancel();
        input.Select(0);
        input.Target(0);
        Assert.True(last.CycleReadyPlayer());
        input.Synchronize();
        Assert.Equal(1, last.ReadyPlayer);
        input.AssertClosed();
        input.Open(Ff7BattleCommand.Item, commands.Name(4));
        input.Select(0);
        input.Target(0);
        Ff7BattleQueuedCommand ordinary = Assert.Single(last.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        Assert.Equal(1, ordinary.ActorSlot);
        Assert.Equal((byte)Ff7BattleCommand.Item, ordinary.CommandId);
        Assert.Null(ordinary.DoubleCommandId);

        void CheckPair(Ff7BattleCommand command, byte id, ushort first, ushort second, int firstTarget, int secondTarget, ushort firstMask, ushort secondMask)
        {
            Ff7BattleSession battle = Open(progress, ready);
            Menu menu = new(installation, battle, mouse);
            string unchanged = JsonSerializer.Serialize(battle.Capture());
            menu.Open(command, commands.Name(id));
            menu.Select(first);
            menu.Target(firstTarget);
            Assert.Equal(unchanged, JsonSerializer.Serialize(battle.Capture()));
            if (command == Ff7BattleCommand.Item)
            {
                Assert.Equal(second, Assert.Single(Assert.Single(menu.Groups()).Options).Argument);
            }
            menu.Select(second);
            menu.Cancel();
            menu.Cancel();
            Assert.Equal(unchanged, JsonSerializer.Serialize(battle.Capture()));
            menu.Select(first);
            menu.Target(firstTarget);
            menu.Select(second);
            menu.Target(secondTarget);
            menu.AssertClosed();
            Ff7BattleQueuedCommand[] pair = battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>().ToArray();
            Assert.Collection(pair, entry => CheckChoice(entry, first, firstMask), entry => CheckChoice(entry, second, secondMask));
            Assert.NotNull(pair[0].DoubleCommandId);
            Assert.Equal(pair[0].DoubleCommandId, pair[1].DoubleCommandId);
            Assert.Equal(1, battle.ReadyPlayer);

            void CheckChoice(Ff7BattleQueuedCommand entry, ushort argument, ushort targets)
            {
                Assert.Equal(0, entry.ActorSlot);
                Assert.Equal((byte)command, entry.CommandId);
                Assert.Equal(argument, entry.Argument);
                Assert.Equal(targets, entry.TargetMask);
            }
        }
    }

    private sealed class Menu
    {
        private readonly Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        private readonly Ff7BattleSession battle;
        private readonly bool mouse;
        private readonly BattleHudLayout layout = new(new(0, 0, 960, 672));
        private readonly List<(UiRect Bounds, int Owner, (Ff7BattleCommand Command, string Name)? Category, int? Argument, (int Slot, int Identity)? Target)> rows = [];
        private int Owner => battle.ReadyPlayer!.Value;

        public Menu(Ff7Installation installation, Ff7BattleSession battle, bool mouse)
        {
            this.battle = battle;
            this.mouse = mouse;
            Set("installation", installation);
            Set("sharedInput", new KeyboardInput());
            Set("envelope", new CombinedSessionSave { ActiveGame = SessionGame.Ff7 });
            Set("battleTargetRows", Array.Empty<Ff7Scene.BattleTargetRow>());
            Set("battlePointerRows", rows);
            Set("battleMagicTargets", new List<ushort>());
            Set("battleMagicTargetGroups", new List<bool>());
            Synchronize();
        }

        public void Synchronize() => Invoke("SynchronizeBattleCommandOwner", battle);
        public void Confirm() => Press(confirm: true);
        public void Cancel() => Press(cancel: true);

        public void AssertClosed()
        {
            Assert.Null(Get("firstBattleSelection"));
            Assert.Null(Get("battleCommandPage"));
            Assert.Null(Get("selectedBattleCommand"));
        }

        public Ff7Scene.BattleMenuGroup[] Groups()
        {
            object view = Invoke("ReadBattleMenu", battle, Owner)!;
            return Assert.IsType<Ff7Scene.BattleMenuGroup[]>(view.GetType().GetProperty("Groups")!.GetValue(view));
        }

        public void Open(Ff7BattleCommand command, string name)
        {
            Ff7Scene.BattleMenuGroup[] groups = Groups();
            Ff7Scene.BattleMenuGroup group = Assert.Single(groups, entry => entry.Category.Command == command);
            Assert.Equal(name, Ff7Scene.BattleGroupName((Ff7Installation)Get("installation")!, group, false));
            int index = Array.IndexOf(groups, group);
            if (mouse)
            {
                rows.Clear();
                Ff7Scene.DrawBattleChoices(new BattleUiTests.TestCanvas(), new UiTheme(), layout, 1, "COMMAND", groups.Select(entry => new Ff7Scene.BattleChoiceRow(entry.Name)).ToArray(), 0, onRow: (row, bounds) => rows.Add((bounds, Owner, groups[row].Category, null, null)));
                Click(rows.Single(row => row.Category == group.Category).Bounds);
            }
            else
            {
                for (int step = 0; step < index; step++)
                {
                    Press(vertical: 1);
                }
                Confirm();
            }
            Assert.Equal(group.Category, Get("battleCommandPage"));
        }

        public void Select(ushort argument)
        {
            Ff7Scene.BattleMenuGroup group = Assert.Single(Groups(), entry => entry.Category.Equals(Get("battleCommandPage")));
            Ff7BattleCommandOption option = Assert.Single(group.Options, entry => entry.Argument == argument);
            if (mouse)
            {
                rows.Clear();
                Ff7Scene.BattleChoiceRow[] choices = group.Options.Select(entry => new Ff7Scene.BattleChoiceRow((string)Invoke("CommandName", entry, Owner)!, Ff7Scene.BattleCommandValue(entry, false))).ToArray();
                Ff7Scene.DrawBattleChoices(new BattleUiTests.TestCanvas(), new UiTheme(), layout, 1, group.Name, choices, 0, group.Category.Command == Ff7BattleCommand.Magic, (row, bounds) => rows.Add((bounds, Owner, group.Category, group.Options[row].Argument, null)));
                Click(rows.Single(row => row.Argument == argument).Bounds);
            }
            else
            {
                Press();
                if (!Equals((int)argument, Get("highlightedBattleArgument")))
                {
                    Press(vertical: 1);
                }
                Confirm();
            }
            Assert.Equal(option, Assert.IsType<Ff7BattleCommandOption>(Get("selectedBattleCommand")));
        }

        public void Target(int slot)
        {
            Ff7BattleCommandOption option = Assert.IsType<Ff7BattleCommandOption>(Get("selectedBattleCommand"));
            rows.Clear();
            Invoke("DrawBattleTargets", new BattleUiTests.TestCanvas(), new UiTheme(), layout, 1f, new Rectangle(0, 0, 960, 672), battle, Owner, option);
            UiRect bounds = Assert.Single(rows, row => row.Target?.Slot == slot).Bounds;
            if (mouse)
            {
                Click(bounds);
            }
            else
            {
                Press(vertical: slot is 1 or 5 ? 1 : 0, confirm: true);
            }
            Assert.Null(Get("selectedBattleCommand"));
        }

        private void Press(int vertical = 0, bool confirm = false, bool cancel = false)
        {
            Set("semanticInput", new InputFrame(0, 0, confirm, cancel, false, false, MenuVertical: vertical));
            Invoke("ReadBattleCommand", battle, Owner, false);
        }

        private void Click(UiRect bounds)
        {
            Set("semanticInput", default(InputFrame));
            Set("pointerState", new MouseState((int)bounds.X + 5, (int)bounds.Y + 5, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
            Invoke("ReadBattleCommand", battle, Owner, true);
        }

        private void Set(string field, object value) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, value);
        private object? Get(string field) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene);
        private object? Invoke(string method, params object[] arguments) => typeof(Ff7Scene).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, arguments);
    }
}
