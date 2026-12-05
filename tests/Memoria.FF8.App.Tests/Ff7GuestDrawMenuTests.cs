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

public sealed class Ff7GuestDrawMenuTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void DrawListsSpellsFirstAndChoosesTheSourceForStockOrCast(bool cast, bool full, bool exhaustSource)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the installed original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 303);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession initial = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, animations: animations);
        Guid encounter = Guid.NewGuid();
        initial.BindGuestVitals(new(encounter, new('A', 64), 0, 0, 0, 0, 486, 486, 6, 14, 24, 17));
        Ff7BattleSnapshot snapshot = initial.Capture() with
        {
            Intro = null,
            Actors = initial.Actors.Select(actor => actor with { Gauge = actor.Actor.Slot == 0 ? ushort.MaxValue : (ushort)0, AwaitingTurn = actor.Actor.Slot == 0 }).ToArray()
        };
        Ff7BattleSession battle = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations);
        Ff7BattleActorState donor = Assert.Single(battle.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == 17);
        Ff7BattleActorState empty = Assert.Single(battle.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity != 17);
        int sourceSlot = donor.Actor.Slot;
        DrawProbe guest = new(encounter, sourceSlot, full);
        battle.BindGuestAttack(guest);
        Assert.Equal(0, battle.ReadyPlayer);

        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        Set("sharedInput", new KeyboardInput());
        Set("envelope", new CombinedSessionSave { ActiveGame = SessionGame.Ff7 });
        Set("battleTargetRows", Array.Empty<Ff7Scene.BattleTargetRow>());
        List<(UiRect Bounds, int Owner, (Ff7BattleCommand Command, string Name)? Category, int? Argument, (int Slot, int Identity)? Target)> pointerRows = [];
        Set("battlePointerRows", pointerRows);
        Set("battleMagicCastCount", 1);
        Set("battleMagicTargets", new List<ushort>());
        Set("battleMagicTargetGroups", new List<bool>());
        var draw = (Ff7BattleCommand.Magic, "Draw");
        Set("highlightedBattleCategory", draw);
        string before = JsonSerializer.Serialize(battle.Capture());
        Press(confirm: true);
        Assert.Empty(battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        BattleUiTests.TestCanvas spells = Render();
        Assert.Contains("Thunder", spells.Texts);
        Assert.Contains(full ? "Cast" : "Draw", spells.Texts);
        Assert.DoesNotContain(battle.Name(empty.Actor.Slot), spells.Texts);
        Assert.All(pointerRows, row => Assert.Null(row.Target));
        Assert.DoesNotContain("Stock", spells.Texts);
        if (full)
        {
            Assert.DoesNotContain("100", spells.Texts);
            Assert.DoesNotContain(pointerRows, row => row.Argument < 0);
        }
        else
        {
            Assert.Contains("0", spells.Texts);
        }
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
        if (!full && !exhaustSource)
        {
            BattleSession origin = new(new()
            {
                Combatants =
                [
                    new() { Id = "party", Name = "Caster", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Draw] },
                    new() { Id = "empty", Name = "Empty enemy" },
                    new() { Id = "donor", Name = "Donor", NativeDrawSlots = [new((byte)DrawProbe.OtherMagic, 0), new(DrawProbe.Magic, 0), new(0, 0), new(0, 0)] }
                ],
                NativeKnownMagic = BattleHudTestActions.KnownMagic,
                ActionDefinitions =
                [
                    BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, DrawProbe.OtherMagic, "Water", BattleActionEffect.Heal, 10, true)),
                    BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, DrawProbe.Magic, "Thunder", BattleActionEffect.Heal, 10, true))
                ]
            }, BattleAtbMode.TurnBased);
            List<BattleInput> submitted = [];
            BattleHudController hud = new(origin, (_, _) => { }, () => { }, () => { }, execute: submitted.Add, readPresentationUi: BattleHudTestPresentation.Visible);
            hud.Choose(0);
            Assert.Equal(hud.ActionChoices.Select(choice => choice.Id), pointerRows.Where(row => row.Argument >= 0).Select(row => row.Argument!.Value));
            Assert.Equal("donor", Assert.Single(hud.Targets).Id);
            hud.Navigate(MenuInput.Confirm);
            Assert.Equal("donor", Assert.Single(submitted).TargetId);
        }
        if (exhaustSource)
        {
            guest.Exhausted = true;
            Press(confirm: true);
            Assert.Equal("No drawable entries remain.", scene.BattleCommandRejectionReason);
            Assert.Null(Get("battleCommandPage"));
            Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
            return;
        }
        if (cast)
        {
            if (!full)
            {
                Press(horizontal: 1);
                Assert.Contains("Cast", Render().Texts);
                Click(pointerRows.Single(row => row.Argument == -1).Bounds);
                Assert.Contains("Draw", Render().Texts);
                Click(pointerRows.Single(row => row.Argument == -2).Bounds);
                Assert.Contains("Cast", Render().Texts);
            }
            Press(confirm: true);
            Assert.Equal(guest.Cast, ((Ff7BattleCommandOption)Get("selectedBattleCommand")!).Argument);
            Press(cancel: true);
            Assert.Null(Get("selectedBattleCommand"));
            Assert.Contains("Cast", Render().Texts);
            Press(confirm: true);
            Press(confirm: true);
        }
        else
        {
            PointAt(pointerRows.Single(row => row.Argument == DrawProbe.OtherMagic).Bounds, ButtonState.Released);
            Assert.Equal(DrawProbe.OtherMagic, Get("highlightedBattleArgument"));
            Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
            Click(pointerRows.Single(row => row.Argument == DrawProbe.Magic).Bounds);
        }
        Ff7BattleQueuedCommand action = Assert.Single(battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        Assert.Equal(cast ? guest.Cast : guest.Stock, action.GuestAbility);
        Assert.Equal((ushort)(cast ? 1 : 1 << sourceSlot), action.TargetMask);
        Assert.Null(Get("battleCommandPage"));

        void Set(string field, object value) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, value);
        object? Get(string field) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene);
        object? Invoke(string method, params object[] arguments) => typeof(Ff7Scene).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, arguments);

        void Press(int horizontal = 0, bool confirm = false, bool cancel = false)
        {
            Set("semanticInput", new InputFrame(0, 0, confirm, cancel, false, false, MenuHorizontal: horizontal));
            Invoke("ReadBattleCommand", battle, 0, false);
        }

        void Click(UiRect bounds) => PointAt(bounds, ButtonState.Pressed);

        void PointAt(UiRect bounds, ButtonState button)
        {
            Set("semanticInput", default(InputFrame));
            Set("pointerState", new MouseState((int)(bounds.X + 5), (int)(bounds.Y + 5), 0, button, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
            Invoke("ReadBattleCommand", battle, 0, button == ButtonState.Pressed);
        }

        BattleUiTests.TestCanvas Render()
        {
            pointerRows.Clear();
            BattleUiTests.TestCanvas canvas = new();
            object menu = Invoke("ReadBattleMenu", battle, 0)!;
            Assert.Equal(true, Invoke("DrawGuestDrawMenu", canvas, new UiTheme(), new BattleHudLayout(new(0, 0, 960, 672)), 1f, new Rectangle(0, 0, 960, 672), battle, 0, menu));
            return canvas;
        }
    }

    private sealed class DrawProbe(Guid encounter, int source, bool full) : IFf7BattleGuestAttack, IFf7BattleGuestAbilities
    {
        public const byte Magic = 4;
        public const int OtherMagic = 5;
        public ushort Stock => CrossoverGuestHostActions.DrawStockAbility(Magic);
        public ushort OtherStock => CrossoverGuestHostActions.DrawStockAbility(OtherMagic);
        public ushort Cast => CrossoverGuestHostActions.DrawCastAbility(source, Magic);
        public int ActorSlot => 0;
        public Guid EncounterId => encounter;
        public bool Exhausted { get; set; }
        public Ff7BattleGuestInvocation? Invocation => null;
        public long HostTick => 0;
        public bool ContactPublished => false;
        public IReadOnlyList<Ff7BattleGuestAbility> Abilities => Exhausted ? [] :
        [
            new(Ff7BattleCommand.Magic, Stock, "Thunder", 0x12, full ? 100 : 0, full ? "There is no room to stock this spell." : null) { Category = "Draw" },
            new(Ff7BattleCommand.Magic, OtherStock, "Water", 0x12, full ? 100 : 0, full ? "There is no room to stock this spell." : null) { Category = "Draw" },
            new(Ff7BattleCommand.Magic, Cast, "Thunder", 0x10, 1) { Category = "Draw" }
        ];
        public bool Supports(Ff7BattleGuestAttackTarget target) => target.Native is not null;
        public bool SupportsAbility(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => command == Ff7BattleCommand.Magic && ((ability == Stock || ability == OtherStock) && target.Slot == source || ability == Cast && target.Slot == 0);
        public void Begin(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement placement, Ff7BattleGuestAttackTarget target) => throw new InvalidOperationException("Menu input must only queue the selected command.");
        public Ff7BattleGuestAttackUpdate Advance(long hostTick) => new(null, true);
        public void AdvanceIdle(long hostTick, uint statuses, long? reactionTick)
        {
        }
    }
}
