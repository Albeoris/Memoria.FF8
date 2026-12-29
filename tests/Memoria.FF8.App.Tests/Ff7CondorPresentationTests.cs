using System.Numerics;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7CondorPresentationTests
{
    [Theory]
    [InlineData(Keys.X, Buttons.A, 0x20)]
    [InlineData(Keys.C, Buttons.B, 0x40)]
    [InlineData(Keys.S, Buttons.X, 0x80)]
    [InlineData(Keys.A, Buttons.Start, 0x800)]
    [InlineData(Keys.J, Buttons.Back, 0x100)]
    [InlineData(Keys.H, Buttons.LeftShoulder, 4)]
    [InlineData(Keys.G, Buttons.RightShoulder, 8)]
    [InlineData(Keys.Down, Buttons.DPadDown, 0x4000)]
    public void KeyboardAndControllerSubmitTheSameOrder(Keys key, Buttons button, int mask)
    {
        KeyboardInput keyboard = new();
        InputFrame action = keyboard.Read(new KeyboardState(key), true);
        Assert.Equal(mask, Ff7Scene.CondorInput(keyboard, action));
        KeyboardInput pad = new();
        pad.Read(default, new GamePadState(XnaVector2.Zero, XnaVector2.Zero, 0, 0, Buttons.None), true);
        action = pad.Read(default, new GamePadState(XnaVector2.Zero, XnaVector2.Zero, 0, 0, button), true);
        Assert.Equal(mask, Ff7Scene.CondorInput(pad, action));
    }

    [Fact]
    public void PartialStickMovementCannotCancelAnOrderOrStartAnEmptyBattle()
    {
        KeyboardInput input = new() { Profile = ControlsProfile.CreateDefault().WithControllerSettings(0, 0, 0.5f) };
        GamePadState pad = new(new XnaVector2(0.3f, 0), XnaVector2.Zero, 0, 0, Buttons.None);
        InputFrame actions = input.Read(default, pad, true);
        Assert.Equal(0x10, input.HeldFieldButtons);
        Assert.Equal(0x2000, Ff7Scene.CondorInput(input, actions));
    }

    [Fact]
    public void HintsFollowTheActiveBindingAndDoNotAdvertiseInactiveControls()
    {
        KeyboardInput input = new() { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new InputChord([Keys.Q], [])) };
        Ff7CondorFrame deployment = Frame() with { Phase = Ff7CondorPhase.Deployment };
        string hint = Ff7CondorHud.Hint(deployment, input);
        Assert.Contains("Q Recruit", hint);
        Assert.Contains("C Start battle", hint);
        Assert.DoesNotContain("Map", hint);
        Assert.False(Ff7Scene.CondorHandlesPause(deployment));
        Ff7CondorFrame combat = Frame();
        Assert.True(Ff7Scene.CondorHandlesPause(combat));
        Assert.False(Ff7Scene.CondorHandlesPause(combat with { Menu = Ff7CondorMenu.Recruit }));
        Assert.True(Ff7Scene.CondorHandlesPause(combat with { Menu = Ff7CondorMenu.Pause }));
        Assert.Contains("Resume", Ff7CondorHud.Hint(combat with { Menu = Ff7CondorMenu.Pause }, input));
        Ff7CondorFrame overrun = combat with { Phase = Ff7CondorPhase.Overrun };
        Assert.DoesNotContain("Continue", Ff7CondorHud.Hint(overrun, input));
        Assert.Contains("Q Continue", Ff7CondorHud.Hint(overrun with { CanAcknowledge = true }, input));
        Assert.DoesNotContain("Continue", Ff7CondorHud.Hint(combat with { Phase = Ff7CondorPhase.Victory }, input));
        Ff7CondorFrame rotation = combat with { Menu = Ff7CondorMenu.Rotate };
        Assert.DoesNotContain("refund", Ff7CondorHud.Hint(rotation, input));
        Assert.Contains("refund", Ff7CondorHud.Hint(rotation with { Buying = true }, input));
        Ff7CondorFrame recruit = deployment with { Menu = Ff7CondorMenu.Recruit, Choices = [new(1, 400, false, Ff7CondorCommand.None)] };
        Assert.DoesNotContain("Q Hire", Ff7CondorHud.Hint(recruit, input));
    }

    [Fact]
    public void TargetPromptsDistinguishMovementAttackRepairAndStop()
    {
        Ff7CondorFrame target = Frame() with { Menu = Ff7CondorMenu.Target, SelectedSlot = 0, Allies = [Unit(0, 12)] };
        Assert.Equal("Move", Ff7CondorHud.Action(target));
        Assert.Equal("Select unit", Ff7CondorHud.Action(target with { HoverCount = 2, HoverSlot = 20 }));
        Assert.Equal("Stop", Ff7CondorHud.Action(target with { HoverSlot = 0 }));
        Assert.Equal("Repair", Ff7CondorHud.Action(target with { HoverSlot = 2 }));
        Assert.Equal("Attack", Ff7CondorHud.Action(target with { HoverSlot = 20 }));
        Assert.Equal("Invalid target", Ff7CondorHud.Action(target with { CanTarget = false }));
    }

    [Fact]
    public void CameraCentersTheDeploymentCursorAndKeepsTheWholeMapInTheOverview()
    {
        Ff7CondorView view = Ff7CondorView.Battlefield(Frame());
        Assert.Equal(new Vector2(152, 122), view.Project(248, 432));
        Assert.Equal(new Vector2(208, 106), view.Project(304, 416));
        Assert.Equal(new Vector2(109, 18), Ff7CondorView.Overview.Project(0, 0));
        Assert.Equal(new Vector2(211, 222), Ff7CondorView.Overview.Project(512, 1024));
        Assert.Equal(new Vector2(152, 162), view.AimPoint(Unit(0, 7), 80));
        Assert.Equal(new Vector2(152, 186), view.AimPoint(Unit(0, 5), 64));
        Assert.True(view.AimPoint(Unit(0, 7) with { Direction = 512 }, 80).X < 152);
        Assert.True(view.AimPoint(Unit(0, 7) with { Direction = 3584 }, 80).X > 152);
    }

    [Fact]
    public void PoseBoundariesHoldTheLastFiniteModelAndRepeatTheLoop()
    {
        Ff7CondorMotion strike = new([new(5, 2), new(6, 4), new(5, 5)], 5, false);
        Assert.Equal(5, strike.ModelAt(1));
        Assert.Equal(6, strike.ModelAt(2));
        Assert.Equal(5, strike.ModelAt(7));
        Assert.Equal(6, (strike with { Loop = true }).ModelAt(7));
        Assert.Equal(0, new Ff7CondorMotion([], 0, false).ModelAt(1));
    }

    [Fact]
    public void OriginalMapAndModelsRenderEveryUnitAndMotionWithoutAGraphicsDevice()
    {
        Ff7Installation game = Game();
        Ff7CondorPresentation presentation = new(game, Ff7CondorResources.Load(game));
        Ff7CondorMotion walk = presentation.Resources.ReadMotion(1, 1);
        Assert.Equal(-1, presentation.Resources.ReadMotionDuration(1, 1));
        Assert.Equal(1, walk.ModelAt(8));
        Assert.Equal(2, walk.ModelAt(9));
        Assert.Equal(1, walk.ModelAt(90));
        Ff7CondorFrame frame = Frame();
        Capture overview = new();
        presentation.Render(overview, frame with { Menu = Ff7CondorMenu.Overview }, 640, 480);
        Assert.Equal(16, overview.Textured);
        Assert.Equal(0, overview.Solid);
        Assert.True(overview.Ended);
        foreach (byte type in new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 12, 13, 16, 17, 18, 19 })
        {
            Assert.NotEmpty(Ff7CondorHud.Name(type));
            if (type < 16)
            {
                Assert.NotEmpty(Ff7CondorHud.Role(type));
            }
            foreach (int motion in new[] { 0, 1, 2, 3, 4, 5, 6 })
            {
                Capture capture = new();
                Ff7CondorUnitState unit = Unit(type < 16 ? 0 : 20, type) with { Motion = motion };
                presentation.Render(capture, type < 16 ? frame with { Allies = [unit] } : frame with { Enemies = [unit] }, 640, 480);
                Assert.True(capture.Ended);
                Assert.True(capture.Solid > 0);
                Assert.True(capture.Textured > 0);
                Assert.InRange(capture.MinX, 215f, 325f);
                Assert.InRange(capture.MaxX, 280f, 394f);
            }
        }
        foreach (int weapon in new[] { 4, 5, 6, 7, 8, 11, 19 })
        {
            Ff7CondorProjectile missile = new(weapon, 0, 248, 432, 0, 256, 20);
            Capture shot = new();
            presentation.Render(shot, frame with { Projectiles = [missile] }, 640, 480);
            Assert.True(shot.Solid > 0);
            Capture impact = new();
            presentation.Render(impact, frame with { Projectiles = [missile with { Explosion = 10 }] }, 640, 480);
            Assert.Equal(shot.Textured + 2, impact.Textured);
            Assert.Equal(0, impact.Solid);
        }
    }

    [Fact]
    public void AllOriginalAttacksAllowRecruitmentStartAndPanningThroughSharedControls()
    {
        Ff7CondorResources resources = Ff7CondorResources.Load(Game());
        FieldHostRequest request = new(1, 0, 0, 0, new FieldMinigameCommand(new(1, 0, 0, 0, 0), 3));
        for (int attack = 0; attack < Ff7CondorResources.AttackCount; attack++)
        {
            Ff7CondorRuntime game = new(resources, request, attack, 5000, 1);
            KeyboardInput input = new();
            ushort previous = 0;
            AdvanceTo(Ff7CondorPhase.Deployment);
            Assert.Equal(attack, game.Frame.Attack);
            Assert.Equal(resources.ReadWave(attack).Count, game.Frame.WaveSize);
            for (int i = 0; !game.Frame.CanPlace && i < 50; i++)
            {
                Tick(Keys.Down);
            }
            Tick();
            Assert.True(game.Frame.CanPlace);
            Press(Keys.Enter);
            Assert.Equal(Ff7CondorMenu.Recruit, game.Frame.Menu);
            int price = game.Frame.Choices[game.Frame.MenuSelection].Cost;
            Press(Keys.X);
            Assert.Single(game.Frame.Allies);
            Assert.Equal(5000u - price, game.Funds);
            Press(Keys.Escape);
            Assert.Equal(Ff7CondorPhase.StartConfirmation, game.Phase);
            Press(Keys.X);
            Assert.Equal(Ff7CondorPhase.Deployment, game.Phase);
            Press(Keys.C);
            Press(Keys.Up);
            Press(Keys.X);
            AdvanceTo(Ff7CondorPhase.Combat);
            for (int i = 0; game.Frame.HoverSlot < 0 && i < 50; i++)
            {
                Tick(Keys.Down);
            }
            Tick();
            Assert.Equal("Orders", Ff7CondorHud.Action(game.Frame));
            Press(Keys.X);
            Assert.Equal(Ff7CondorMenu.Commands, game.Frame.Menu);
            Press(Keys.Enter);
            Assert.Equal(Ff7CondorMenu.Target, game.Frame.Menu);
            Assert.Equal("Stop", Ff7CondorHud.Action(game.Frame));
            Press(Keys.Escape);
            Assert.Equal(Ff7CondorMenu.Commands, game.Frame.Menu);
            Press(Keys.X);
            Press(Keys.X);
            Assert.Equal(Ff7CondorMenu.None, game.Frame.Menu);
            Press(Keys.A);
            Assert.Equal(Ff7CondorMenu.Pause, game.Frame.Menu);
            int map = game.Frame.MapY;
            Press(Keys.Down);
            Assert.True(game.Frame.MapY > map);
            Press(Keys.A);
            Press(Keys.J);
            Assert.Equal(Ff7CondorMenu.Overview, game.Frame.Menu);
            Press(Keys.J);
            Assert.Equal(Ff7CondorMenu.None, game.Frame.Menu);
            Press(Keys.F);
            Assert.Equal(3, game.Frame.Speed);

            void Press(Keys key)
            {
                Tick(key);
                Tick();
            }

            void Tick(params Keys[] keys)
            {
                InputFrame actions = input.Read(new KeyboardState(keys), true);
                ushort held = Ff7Scene.CondorInput(input, actions);
                game.Advance(held, (ushort)(held & ~previous));
                previous = held;
            }

            void AdvanceTo(Ff7CondorPhase phase)
            {
                for (int i = 0; i < 200 && game.Phase != phase; i++)
                {
                    game.Advance(0, 0);
                }
                Assert.Equal(phase, game.Phase);
            }
        }
    }

    private static Ff7Installation Game()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVII resources.");
        return Ff7Installation.Discover(path);
    }

    private static Ff7CondorFrame Frame() => new(Ff7CondorPhase.Combat, 5000, [], 0, 0, 128, 328, false)
    {
        MapX = 96,
        CursorX = 248,
        CursorY = 432,
        SelectedSlot = -1,
        HoverSlot = -1,
        CanPlace = true,
        CanTarget = true
    };

    private static Ff7CondorUnitState Unit(int slot, byte type) => new(slot, type, 248, 432, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) { Hp = 100, MaxHp = 100 };

    private sealed class Capture : ITriangleRenderer
    {
        internal int Textured;
        internal int Solid;
        internal bool Ended;
        internal float MinX = float.PositiveInfinity;
        internal float MaxX = float.NegativeInfinity;

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture is not null)
            {
                Textured++;
                return;
            }
            Solid++;
            MinX = Math.Min(MinX, Math.Min(a.Position.X, Math.Min(b.Position.X, c.Position.X)));
            MaxX = Math.Max(MaxX, Math.Max(a.Position.X, Math.Max(b.Position.X, c.Position.X)));
        }

        public void End()
        {
            Ended = true;
        }
    }
}
