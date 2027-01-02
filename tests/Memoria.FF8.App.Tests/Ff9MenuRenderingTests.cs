using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9MenuRenderingTests
{
    [Theory]
    [InlineData("US")]
    [InlineData("FR")]
    public void EndingLayersFadeAcrossTheCreditsAndRestoreTheLastFrame(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path, language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.State.Ending = new EndingState { Phase = EndingPhase.Captions };
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Assert.Equal(0, Brightness());
        Step(30);
        long first = Brightness();
        Step(30);
        Assert.True(first > 0 && first < Brightness());
        Step(571);
        Assert.Equal(EndingPhase.Credits, session.State.Ending.Phase);
        Assert.True(Brightness() > 0);
        Step(240);
        Assert.Equal(0, Brightness());
        session.SkipMovie();
        Step(31);
        long half = Brightness();
        Step(30);
        Assert.True(session.GameCompleted);
        long full = Brightness();
        Assert.True(half > 0 && half < full);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.Equal(full, Brightness());

        void Step(int ticks)
        {
            for (int tick = 0; tick < ticks; tick++)
            {
                session.Tick();
            }
        }

        long Brightness()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target).Sum(color => (long)color.R + color.G + color.B);
        }
    }

    [Fact]
    public void BattleCountersRetargetTheDisplayedValueAndDoNotAdvanceTwicePerTick()
    {
        Ff9Scene.BattleCounter counter = new();
        Assert.Equal(100, counter.Update(1, 100, 100));
        Assert.Equal(100, counter.Update(2, 50, 100));
        Assert.Equal(93, counter.Update(3, 50, 100));
        Assert.Equal(93, counter.Update(3, 50, 100));
        Assert.Equal(86, counter.Update(4, 97, 100));
        Assert.Equal(89, counter.Update(5, 97, 100));
        Assert.Equal(97, counter.Update(8, 97, 100));
        Assert.Equal(97, counter.Update(9, 96, 100));
        Assert.Equal(96, counter.Update(10, 96, 100));
        Assert.Equal(0, counter.Update(0, 0, 100));
    }

    [Fact]
    public void ChoicesKeepTheirSourceIndexAndRespectColorAndInlineGeometry()
    {
        DialogState state = new() { ChoiceCount = 3, ChoiceMask = 5, Selection = 2 };
        MessagePart[] message =
        [
            new(MessagePartKind.Color, "", 0x68C0D8),
            new(MessagePartKind.Text, "XY"),
            new(MessagePartKind.Icon, "", 20),
            new(MessagePartKind.Choice, ""),
            new(MessagePartKind.Text, "A\nB\nC")
        ];
        Ff9MessageLayout layout = Ff9MessageLayout.Create(message, state, 90, 1, 10, value => value.Length * 5, _ => 18);
        Assert.Equal(30, layout.Height);
        Assert.Equal(28, layout.Width);
        Assert.Equal([-1, 0, 2], layout.Lines.Select(row => row.Line.SourceLineIndex));
        Assert.Equal(new Color(104, 192, 216), layout.Lines[0].Line.Runs[0].Run.Color);
        Assert.Equal(10, layout.Lines[0].Line.Runs[1].X);
        Assert.Equal("C", Assert.Single(layout.Lines[2].Line.Runs).Run.Text);
    }

    [Fact]
    public void FieldDialogDrawsItsInlineAtlasAndChoicePointer()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX dialog resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        IDictionary<int, string> messages = Assert.IsAssignableFrom<IDictionary<int, string>>(session.Field.Messages);
        messages.Add(65530, "[STRT=100,3][68C0D8]Panel[ICON=131][DBTN=CIRCLE][CHOO]First\nLast");
        messages.Add(65531, "[STRT=100,3][68C0D8]Panel[ICON=132][DBTN=CIRCLE][CHOO]First\nLast");
        DialogState dialog = new() { TextId = 65530, ChoiceCount = 2 };
        session.State.Dialogs[0] = dialog;
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Draw();
        dialog.Selection = 1;
        Color[] second = Draw();
        Assert.False(first.AsSpan().SequenceEqual(second));
        dialog.TextId++;
        Assert.False(second.AsSpan().SequenceEqual(Draw()));
        dialog.Selection = 0;
        dialog.TextId--;
        Assert.True(first.AsSpan().SequenceEqual(Draw()));

        messages.Add(65532, "[STRT=100,1][SPED=2]A[ICON=131]M");
        session.State.Dialogs[0] = dialog = new DialogState { TextId = 65532, Step = 0, SignalFrame = 0 };
        Color[] letter = Draw();
        dialog.SignalFrame = 7;
        Assert.True(letter.AsSpan().SequenceEqual(Draw()));
        dialog.SignalFrame = 8;
        Color[] icon = Draw();
        dialog.SignalFrame = 15;
        Color[] complete = Draw();
        dialog.SignalFrame = null;
        Assert.True(complete.AsSpan().SequenceEqual(Draw()));
        // The frame stays still and each glyph touches only its own horizontal range.
        int[] addedIcon = ChangedColumns(letter, icon);
        int[] addedLetter = ChangedColumns(icon, complete);
        Assert.NotEmpty(addedIcon);
        Assert.NotEmpty(addedLetter);
        Assert.True(addedIcon.Max() < addedLetter.Max() && addedIcon.Min() < addedLetter.Min());

        int[] ChangedColumns(Color[] before, Color[] after)
        {
            return Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).Select(i => i % target.Width).ToArray();
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Theory]
    [InlineData(0x400)]
    [InlineData(0x800)]
    [InlineData(Ff9Session.SpecialButton)]
    public void HealingTargetsRemainHighlightedAcrossSaveAndConsumeMpOnce(int button)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX field magic resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [2, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        PartyMember caster = session.Progress.Party.Members[2];
        caster.Mp = caster.MaxMp = 32;
        caster.Abilities = [1];
        caster.Hp = 1;
        session.Progress.Party.Members[0].Hp = 1;
        session.State.Menu = new PartyMenu { Action = PartyAction.Magic, Page = PartyPage.Ability };
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Magic, session.State.Menu.Page);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Press(Ff9Session.ConfirmButton);
        Color[] single = Draw();
        Press(button);
        Color[] group = Draw();
        Assert.False(single.AsSpan().SequenceEqual(group));
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(group.AsSpan().SequenceEqual(Draw()));
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(26, session.Progress.Party.Members[2].Mp);
        Assert.All(PartyMenu.Members(session.Progress), target => Assert.True(target.Hp > 1));
        Assert.False(group.AsSpan().SequenceEqual(Draw()));

        void Press(int input)
        {
            session.Tick(new FieldInput(input));
            session.Tick();
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void SupportStoneSelectionSurvivesRestoreAndHighlightsTheEquippedSkill()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX ability resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        PartyMember member = session.Progress.Party.Members[0];
        session.Progress.Party.Slots = [0, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        Array.Fill(member.AbilityPoints, 255);
        session.Progress.Party.Join(resources.Party, 0, true, 255, 255, 255);
        session.State.Menu = new PartyMenu { Action = PartyAction.Support, Page = PartyPage.Support };
        int[] options = session.State.Menu.Choices(resources.Party, session.Progress);
        session.State.Menu.Cursor = Array.IndexOf(options, (int)SupportAbility.LevelUp);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Draw();
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Assert.True(member.HasSupport(SupportAbility.LevelUp));
        Color[] equipped = Draw();
        Assert.False(first.AsSpan().SequenceEqual(equipped));
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(equipped.AsSpan().SequenceEqual(Draw()));

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void PartySelectionAutoplayReachesEverySlotBeforeAndAfterPickingAPortrait()
    {
        PartyState party = new()
        {
            Members = Enumerable.Range(0, 9).Select(slot => new PartyMember { Slot = slot, Available = true, Hp = 1 }).ToArray()
        };
        PartySelection selection = PartySelection.Open(party, 4, 0);
        for (int from = 0; from < selection.Slots.Length; from++)
        {
            for (int to = 0; to < selection.Slots.Length; to++)
            {
                selection.Cursor = from;
                Navigate(to);
                Press(Ff9Session.ConfirmButton);
                Assert.Equal(to, selection.Picked);
                Navigate(from);
                Press(Ff9Session.CancelButton);
                Assert.Null(selection.Picked);
                Assert.Equal(to, selection.Cursor);
            }
        }

        void Navigate(int target)
        {
            for (int step = 0; step < selection.Slots.Length && selection.Cursor != target; step++)
            {
                Press(selection.ButtonTo(target));
            }
            Assert.Equal(target, selection.Cursor);
            Assert.Equal(Ff9Session.ConfirmButton, selection.ButtonTo(target));
        }

        void Press(int button)
        {
            Assert.True(selection.Handle(new Memoria.FF9.Runtime.MenuInput(button), party));
        }
    }

    [Theory]
    [InlineData("US")]
    [InlineData("FR")]
    [InlineData("JP")]
    public void PartySelectionUsesTheActiveAndReservePortraitsAndShowsBothCursors(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX party resources.");
        using Ff9Resources resources = new(path, language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.Progress.Party.SetReserve(0xff);
        session.State.Selection = PartySelection.Open(session.Progress.Party, 4, 1);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Draw();
        session.Tick(new FieldInput(0x20));
        session.Tick(new FieldInput(0x40));
        Assert.Equal(8, session.State.Selection.Cursor);
        Color[] reserve = Draw();
        Assert.False(first.AsSpan().SequenceEqual(reserve));
        PartyMember member = session.Progress.Party.Members[session.State.Selection.Slots[8]];
        member.Status = 3;
        member.Hp = 0;
        Color[] afflicted = Draw();
        PartyWidget panel = resources.PartyHud("Party Setting Container")["Character Select Outside Panel"];
        PartyWidget cell = panel["Other Character Panel"]["Table"].Children[4];
        Assert.True(Changed(reserve, afflicted, cell["Avatar"].Sprite.Bounds));
        Assert.True(Changed(reserve, afflicted, panel["Character Info Panel"]["Content"]["Avatar"].Sprite.Bounds));
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        session.Tick(new FieldInput(0x80));
        Assert.Equal(8, session.State.Selection.Picked);
        Assert.Equal(3, session.State.Selection.Cursor);
        Color[] second = Draw();
        Assert.True(Changed(first, second, resources.PartyHud("Party Setting Container")["Character Select Panel"]["Content"].Children[3].Bounds));
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(second.AsSpan().SequenceEqual(Draw()));
        session.Tick(new FieldInput(Ff9Session.SelectButton));
        Assert.False(second.AsSpan().SequenceEqual(Draw()));

        bool Changed(Color[] before, Color[] after, HudBox box)
        {
            float scale = Math.Min(target.Width / 1543f, target.Height / 1080f);
            int x = (int)MathF.Round(target.Width / 2 + (box.Center.X - box.Size.X / 2) * scale);
            int y = (int)MathF.Round(target.Height / 2 - (box.Center.Y + box.Size.Y / 2) * scale);
            int width = (int)MathF.Round(box.Size.X * scale);
            for (int line = 0; line < box.Size.Y * scale; line++)
            {
                int start = (y + line) * target.Width + x;
                if (!before.AsSpan(start, width).SequenceEqual(after.AsSpan(start, width)))
                {
                    return true;
                }
            }
            return false;
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedNameEntryRestoresTheDraftAndUpdatesPartyAndMessageNames(bool controller)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX portraits and names.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.State.Naming = 0;
        session.State.NameDraft = "Mi";
        session = Ff9Session.Restore(resources, session.Capture());
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Assert.True(scene.UpdateNaming(session, default, keyboard, controller));
        device.Device.SetRenderTarget(target);
        scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
        Assert.Contains(GpuTestDevice.Read(target), pixel => pixel.R > 128);
        if (controller)
        {
            scene.UpdateNaming(session, new(0, 0, true, false, false, false), keyboard, true);
            Assert.Equal(3, session.State.NameDraft!.Length);
            scene.UpdateNaming(session, new(0, 0, false, false, false, false, MenuHorizontal: -1), keyboard, true);
            for (int i = 0; i < 5; i++)
            {
                scene.UpdateNaming(session, new(0, 0, false, false, false, false, MenuVertical: 1), keyboard, true);
            }
            scene.UpdateNaming(session, new(0, 0, true, false, false, false), keyboard, true);
        }
        else
        {
            scene.EnterNameCharacter(session, 'r');
            scene.EnterNameCharacter(session, 'a');
            Assert.Equal("Mira", session.State.NameDraft);
            scene.UpdateNaming(session, new(0, 0, true, false, false, false), keyboard, false);
        }
        Assert.Null(session.State.Naming);
        string name = session.Progress.CharacterName(resources, session.Progress.Party.Members[0]);
        Assert.StartsWith("Mi", name);
        Assert.Equal(name, session.Progress.MessageText(resources, session.Field, "[ZDNE]", session.State.MessageValues));
    }

    [Theory]
    [InlineData(305, 6)]
    [InlineData(336, 3)]
    [InlineData(305, 4)]
    public void BattleExitKeepsTheArenaUntilTheWipeAndSkipsUnpaidRewards(int encounter, int expected)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources for battle exits.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        PartyMember leader = session.Progress.Party.Members[0];
        leader.Hp = 1;
        if (expected == 4)
        {
            leader.Level = 99;
            leader.Hp = leader.MaxHp;
        }
        Ff9Battle battle = new(resources.LoadBattle(encounter), session.Progress, resources.Party, new byte[2048], 1);
        for (int tick = 0; tick < 4000 && !battle.Finished; tick++)
        {
            FieldInput input = expected == 4 ? new FieldInput(0xC00) : battle.Message == null ? default : battle.AutoPlayInput();
            battle.Tick(input);
        }
        Assert.True(battle.Finished);
        Assert.Equal(expected, battle.Result);
        Assert.False(battle.Rewards.Paid);
        session.Progress.BattleResult = battle.Result;
        byte[] before = session.Capture();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        scene.ShowResult(battle, session.Progress);
        Assert.True(scene.ShowingResult);
        Assert.Equal(15, scene.TickRate(session));
        Color[] arena = Draw();
        Assert.True(arena.Count(pixel => pixel.R > 32 || pixel.G > 32 || pixel.B > 32) > 10000);
        for (int tick = 1; tick <= 31; tick++)
        {
            scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), true);
        }
        Assert.True(scene.ShowingResult);
        Assert.True(Draw().All(pixel => pixel.R <= 8 && pixel.G <= 8 && pixel.B <= 8));
        scene.AdvanceResult(default, true);
        Assert.False(scene.ShowingResult);
        Assert.Equal(30, scene.TickRate(session));
        if (expected == 6)
        {
            Assert.True(session.GameOver);
            Assert.Equal(1572, resources.GameOverImage.Bounds.Size.X);
            Assert.Equal(1543, resources.GameOverImage.Texture.Width);
            Assert.False(scene.AdvanceGameOver(TimeSpan.FromMilliseconds(500), true));
            long half = Brightness();
            Assert.False(scene.AdvanceGameOver(TimeSpan.FromMilliseconds(500), false));
            long full = Brightness();
            Assert.True(half > 10000 && half < full);
            Assert.False(scene.AdvanceGameOver(TimeSpan.FromMilliseconds(500), true));
            Assert.Equal(half, Brightness());
            Assert.True(scene.AdvanceGameOver(TimeSpan.FromMilliseconds(500), false));
            Assert.Equal(0, Brightness());
        }
        Assert.True(before.AsSpan().SequenceEqual(session.Capture()));

        long Brightness() => Draw().Sum(color => (long)color.R + color.G + color.B);

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void VictoryPoseAndRewardPagesDoNotReplayTheBattleOrPayout()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources for the victory presentation.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, 1, 2, -1];
        session.Progress.Party.Members[2].Hp = 0;
        PartyMember leader = session.Progress.Party.Members[0];
        leader.Experience = resources.Party.Experience[leader.Level] - 1;
        PartyAbility[] skills = resources.Party.Learnable[leader.MenuType];
        int learning = Array.FindIndex(skills, skill => skill.MaxAp > 0 && leader.Equipment.Any(item => item != byte.MaxValue && resources.Party.Items[item].Abilities.Contains(skill.Id)));
        Assert.True(learning >= 0);
        leader.AbilityPoints[learning] = skills[learning].MaxAp - 1;
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], 26);
        for (int i = 0; i < 3000 && !battle.Finished; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Assert.True(battle.Rewards.Paid && battle.VictoryPose);
        byte[] paid = session.Capture();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        List<FieldSound> sounds = [];
        scene.ShowResult(battle, session.Progress, sounds.Add);
        Assert.Equal(15, scene.TickRate(session));
        Color[] victory = Draw();
        // The installed victory camera signals after 30 ticks, followed by a 32-tick wipe.
        for (int tick = 1; tick <= 61; tick++)
        {
            scene.AdvanceResult(default, false);
            if (tick == 30)
            {
                Color[] salute = Draw();
                Assert.False(victory.AsSpan().SequenceEqual(salute));
                Assert.True(salute.Count(pixel => pixel.R > 32 || pixel.G > 32 || pixel.B > 32) > 10000);
            }
        }
        Color[] dark = Draw();
        Assert.True(dark.All(pixel => pixel.R <= 8 && pixel.G <= 8 && pixel.B <= 8));
        scene.AdvanceResult(default, false);
        Assert.Equal(30, scene.TickRate(session));
        Assert.True(Draw().All(pixel => pixel.R <= 8 && pixel.G <= 8 && pixel.B <= 8));
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.Experience, scene.CurrentRewardPage);
        Wait(17);
        Color[] rewards = Draw();
        Assert.False(dark.AsSpan().SequenceEqual(rewards));
        Assert.True(scene.ShowingResult);
        Assert.False(victory.AsSpan().SequenceEqual(rewards));
        Assert.True(rewards.AsSpan().SequenceEqual(Draw()));
        Assert.Equal(Ff9Scene.RewardPage.Experience, scene.CurrentRewardPage);
        scene.AdvanceResult(new FieldInput(Ff9Session.CancelButton), false);
        Assert.Equal(Ff9Scene.RewardPage.Experience, scene.CurrentRewardPage);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.AddingExperience, scene.CurrentRewardPage);
        Assert.Equal(new FieldSound(0xd000, 105, 0, 128, 127), Assert.Single(sounds));
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.AddingExperience, scene.CurrentRewardPage);
        Assert.Contains(new FieldSound(0xd000, 683, 0x800000, 128, 127), sounds);
        Assert.Contains(new FieldSound(0xd000, 1043, 0x800000, 128, 127), sounds);
        Assert.False(rewards.AsSpan().SequenceEqual(Draw()));
        scene.AdvanceResult(default, false);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.LeavingExperience, scene.CurrentRewardPage);
        Assert.Contains(new FieldSound(0x5100, 105, 0, 0, 0), sounds);
        Assert.DoesNotContain(sounds, sound => sound.Id == 103);
        Wait(9);
        Assert.Equal(Ff9Scene.RewardPage.RevealingItems, scene.CurrentRewardPage);
        Assert.True(Draw().All(pixel => pixel.R <= 8 && pixel.G <= 8 && pixel.B <= 8));
        Wait(3);
        Draw();
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.RevealingItems, scene.CurrentRewardPage);
        Wait(6);
        Assert.Equal(Ff9Scene.RewardPage.Items, scene.CurrentRewardPage);
        Color[] items = Draw();
        Assert.False(items.AsSpan().SequenceEqual(rewards));
        Assert.True(items.AsSpan().SequenceEqual(Draw()));
        scene.AdvanceResult(default, false);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.AddingGil, scene.CurrentRewardPage);
        Assert.Equal(new FieldSound(0xd000, 109, 0, 128, 127), sounds[^1]);
        scene.AdvanceResult(default, false);
        Assert.False(items.AsSpan().SequenceEqual(Draw()));
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.Complete, scene.CurrentRewardPage);
        Assert.Equal(new FieldSound(0x5100, 109, 0, 0, 0), sounds[^1]);
        Assert.True(scene.ShowingResult);
        Assert.False(items.AsSpan().SequenceEqual(Draw()));
        scene.AdvanceResult(default, false);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Assert.Equal(Ff9Scene.RewardPage.Closing, scene.CurrentRewardPage);
        Wait(9);
        Assert.False(scene.ShowingResult);
        Assert.True(paid.AsSpan().SequenceEqual(session.Capture()));
        sounds.Clear();
        scene.ShowResult(battle, session.Progress, sounds.Add);
        Wait(80);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        for (int i = 0; i < 400 && scene.CurrentRewardPage == Ff9Scene.RewardPage.AddingExperience; i++)
        {
            scene.AdvanceResult(default, false);
            if (i == 3)
            {
                Assert.False(rewards.AsSpan().SequenceEqual(Draw()));
            }
        }
        Assert.Equal(Ff9Scene.RewardPage.ExperienceComplete, scene.CurrentRewardPage);
        Assert.Equal(new FieldSound(0x5100, 105, 0, 0, 0), sounds[^2]);
        Assert.Equal(new FieldSound(0xd000, 103, 0x800000, 128, 127), sounds[^1]);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Wait(19);
        scene.AdvanceResult(new FieldInput(Ff9Session.ConfirmButton), false);
        Wait(battle.Rewards.CreditedGil);
        Assert.Equal(Ff9Scene.RewardPage.AddingGil, scene.CurrentRewardPage);
        Wait(1);
        Assert.Equal(Ff9Scene.RewardPage.Complete, scene.CurrentRewardPage);
        Assert.Equal(new FieldSound(0x5100, 109, 0, 0, 0), sounds[^1]);
        Assert.Equal(2, sounds.Count(sound => sound.Id == 105));
        Assert.Equal(2, sounds.Count(sound => sound.Id == 109));
        sounds.Clear();
        scene.ShowResult(battle, session.Progress, sounds.Add);
        for (int i = 0; i < 122; i++)
        {
            scene.AdvanceResult(default, true);
        }
        Assert.False(scene.ShowingResult);
        Assert.Empty(sounds);
        Assert.True(paid.AsSpan().SequenceEqual(session.Capture()));

        void Wait(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                scene.AdvanceResult(default, false);
            }
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void BattleFiguresResumeBetweenContactAndDisplay()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? entry = Environment.GetEnvironmentVariable("MEMORIA_FF9_BATTLE_ENTRY");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && File.Exists(entry), "Select installed FFIX resources and a standalone field save before the first encounter.");
        using Ff9Resources resources = new(path);
        BattleFigureHud hud = resources.BattleFigures;
        Assert.Equal(36, hud.Label.FontSize);
        Assert.Equal(1, hud.Opacity(0.5f));
        Assert.InRange(hud.Opacity(0.6f), 0.44f, 0.45f);
        Assert.Equal(0, hud.Opacity(0.8f));
        Assert.InRange(hud.Rise(hud.Critical, 0.25f), 111, 112);
        Assert.True(hud.Rise(hud.Damage, 0.18f) > hud.Rise(hud.Damage, 0.5f));
        Assert.True(hud.Rise(hud.Restore, 0.18f) < hud.Rise(hud.Restore, 0.5f));

        Ff9Session session = Ff9Session.Restore(resources, File.ReadAllBytes(entry));
        Ff9AutoPlayController driver = new(session);
        for (int i = 0; i < 1200 && session.Battle == null; i++)
        {
            session.Tick(driver.NextInput());
        }
        Ff9Battle battle = Assert.IsType<Ff9Battle>(session.Battle);
        Assert.Equal(336, battle.Resources.Id);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Assert.Equal(15, scene.TickRate(session));
        for (int i = 0; i < 600 && scene.AdvanceBattleOpening(session); i++)
        {
        }
        for (int i = 0; i < 600 && battle.Figures.Count == 0; i++)
        {
            session.Tick(battle.AutoPlayInput());
        }
        BattleFigure pending = Assert.Single(battle.Figures);
        Assert.Equal(BattleFigureKind.Hp, pending.Kind);
        Assert.True(pending.Frame >= battle.Frame);
        byte[] contact = session.Capture();
        Color[] first = Present();
        session = Ff9Session.Restore(resources, contact);
        battle = Assert.IsType<Ff9Battle>(session.Battle);
        scene.Invalidate();
        Assert.Equal(pending, Assert.Single(battle.Figures));
        Assert.True(first.AsSpan().SequenceEqual(Present()));

        Color[] Present()
        {
            while (battle.Frame <= pending.Frame + 5)
            {
                session.Tick(battle.AutoPlayInput());
            }
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void BattleResultTextResumesWithTheSameVisibleCharacters()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? entry = Environment.GetEnvironmentVariable("MEMORIA_FF9_BATTLE_ENTRY");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && File.Exists(entry), "Select installed FFIX resources and a standalone field save before the first encounter.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.Restore(resources, File.ReadAllBytes(entry));
        Ff9AutoPlayController driver = new(session);
        for (int i = 0; i < 1200 && session.Battle == null; i++)
        {
            session.Tick(driver.NextInput());
        }
        Ff9Battle battle = Assert.IsType<Ff9Battle>(session.Battle);
        Assert.Equal(336, battle.Resources.Id);
        ((Memoria.FF9.Events.IBattleEventHost)battle).WriteMember(0, 36, 1);
        for (int i = 0; i < 4000 && session.Battle != null && battle.Message == null; i++)
        {
            session.Tick(battle.AutoPlayInput());
        }

        Assert.Equal(battle.Resources.Messages[19], battle.Message);
        Assert.Equal(1, battle.VisibleCharacters);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Draw();
        session = Ff9Session.Restore(resources, session.Capture());
        battle = Assert.IsType<Ff9Battle>(session.Battle);
        scene.Invalidate();
        Assert.Equal(1, battle.VisibleCharacters);
        Assert.True(first.AsSpan().SequenceEqual(Draw()));
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Assert.NotNull(battle.Message);
        Assert.Equal(int.MaxValue, battle.VisibleCharacters);
        Color[] revealed = Draw();
        Assert.True(Enumerable.Range(0, 960 * 110).Count(i => first[i] != revealed[i]) > 50);
        session.Tick();
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Assert.Null(battle.Message);

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void BattleListAndTargetsUseTheSameCommandSelection()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? entry = Environment.GetEnvironmentVariable("MEMORIA_FF9_BATTLE_ENTRY");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session;
        if (File.Exists(entry))
        {
            session = Ff9Session.Restore(resources, File.ReadAllBytes(entry));
        }
        else
        {
            session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
            PartyState party = session.Progress.Party;
            party.Slots = [0, -1, -1, -1];
            Assert.True(party.TryAdd(9) && party.TryAdd(10) && party.TryAdd(11));
            session.Machine.BindParty(party.Slots);
            session.Progress.Random.State = 0;
            session.StartFieldBattle(336, 0);
        }
        Ff9AutoPlayController driver = new(session);
        for (int i = 0; i < 1200 && session.Battle == null; i++)
        {
            session.Tick(driver.NextInput());
        }
        Ff9Battle battle = Assert.IsType<Ff9Battle>(session.Battle);
        Assert.Equal(336, battle.Resources.Id);
        BattleHud hud = resources.BattleHud;
        Assert.Equal(4, hud.Rows.Length);
        Assert.Equal(60.01886f, hud.Rows[0].Center.Y - hud.Rows[1].Center.Y, 4);
        Assert.Equal(4, hud.Captions.Count(label => !string.IsNullOrEmpty(label.Caption)));
        Assert.Equal("battle_bar_atb", hud.Rows[0].Atb.Fill.Sprite);
        Assert.Equal("battle_bar_trance", hud.Rows[0].Trance.Fill.Sprite);
        HudBox title = Ff9Scene.MessageBounds(hud, hud.MessageFrame.Bounds, true, false);
        HudBox longMessage = Ff9Scene.MessageBounds(hud, hud.MessageFrame.Bounds, false, true);
        Assert.Equal(617, title.Size.X);
        Assert.Equal(1157, longMessage.Size.X);
        Assert.Equal(445, title.Center.Y);
        Assert.Equal(405, longMessage.Center.Y);
        Assert.Equal(200, longMessage.Size.Y);
        Assert.Equal(0.5f, hud.Auto.Opacity(0));
        Assert.Equal(1, hud.Auto.Opacity(0.5));
        Assert.Equal(0.5f, hud.Auto.Opacity(1));
        Assert.Equal(1, hud.Auto.Frame(0.5, 4));

        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        long before = session.Progress.Ticks;
        for (int i = 0; i < 600 && scene.AdvanceBattleOpening(session); i++)
        {
            Assert.True(i < 599);
            if (i is 0 or 15)
            {
                session = Ff9Session.Restore(resources, session.Capture());
                battle = Assert.IsType<Ff9Battle>(session.Battle);
                driver = new Ff9AutoPlayController(session);
                Assert.True(battle.Entering);
            }
            if (i >= 2)
            {
                Assert.Equal(2, battle.Units.Count(unit => unit.Hidden));
            }
        }
        Assert.Equal(3, battle.Frame);
        Assert.Equal(before + battle.Frame, session.Progress.Ticks);
        Assert.Empty(battle.Actions);
        Ff9Session opened = Ff9Session.Restore(resources, session.Capture());
        Assert.IsType<Ff9Battle>(opened.Battle);
        Assert.False(scene.AdvanceBattleOpening(opened));
        Assert.False(scene.AdvanceBattleOpening(session));
        for (int i = 0; i < 600 && (battle.ReadySlot == null || battle.Message != null); i++)
        {
            session.Tick(battle.Message == null ? new FieldInput(0) { BattleMenu = true } : driver.NextInput());
        }

        Assert.NotNull(battle.ReadySlot);
        Color[] attack = Draw();
        Color[] automatic = Draw(automatic: true);
        Assert.True(Changed(attack, automatic, 0, 575, 140, 660) > 100);
        Assert.Equal(0, Changed(attack, automatic, 400, 460, 960, 660));
        Press(0x40);
        Color[] menu = Draw();
        Assert.True(battle.SelectingCommand);
        Assert.Equal(2, battle.SelectedCommand);
        Assert.True(battle.Choices.Count > 2);
        Assert.Equal(0, battle.SelectedMask);
        Assert.True(Changed(attack, menu, 0, 360, 470, 650) > 4000);
        CheckBindingHint(menu, 453);
        Press(0x10);
        Assert.Equal(1, battle.SelectedCommand);
        Press(Ff9Session.ConfirmButton);
        Color[] aim = Draw();
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(16, battle.SelectedMask);
        Assert.Null(battle.MenuSwitchTarget);
        Assert.True(Changed(menu, aim, 0, 360, 470, 650) > 4000);
        CheckBindingHint(aim, 453);
        Assert.True(aim.AsSpan().SequenceEqual(Draw()));

        Assert.Equal(6, resources.BattleCommands.Buttons.Length);
        Assert.Equal(4, resources.BattleCommands.Enemies.Length);
        Assert.Equal(4, resources.BattleCommands.Allies.Length);
        Assert.Equal(50f, resources.BattleAbilities.RowHeight);
        Assert.Equal(50f, resources.BattleItems.RowHeight);
        Assert.NotNull(resources.BattleItems.Icon);
        Assert.Null(resources.BattleAbilities.Icon);
        Press(Ff9Session.CancelButton);
        Assert.Equal(1, battle.SelectedCommand);
        Press(0x80);
        Assert.Equal(7, battle.SelectedCommand);
        Assert.Equal(1, battle.SelectedCommandRow);
        Color[] change = Draw();
        Assert.True(Changed(attack, change, 65, 480, 245, 530) > 100);
        Press(0x20);
        Assert.Equal(1, battle.SelectedCommand);
        Press(0x20);
        Assert.Equal(4, battle.SelectedCommand);
        Assert.Equal(1, battle.SelectedCommandRow);
        Assert.True(Changed(change, Draw(), 65, 480, 245, 530) > 100);
        Press(Ff9Session.CancelButton);
        Press(0x10);
        Assert.Equal(14, battle.SelectedCommand);
        Assert.Equal(BattleActionKind.Item, battle.SelectedAction);
        Assert.True(battle.SelectingCommand);
        Press(Ff9Session.ConfirmButton);
        Assert.False(battle.SelectingCommand);
        Assert.False(battle.ChoosingTarget);
        Color[] items = Draw();
        Assert.True(Changed(change, items, 0, 460, 470, 650) > 4000);
        CheckBindingHint(items, 429);
        Press(Ff9Session.ConfirmButton);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(1 << battle.ReadySlot!.Value, battle.SelectedMask);
        Assert.Equal(1, battle.TargetDisplay);
        Color[] ally = Draw();
        Assert.True(Changed(items, ally, 0, 460, 470, 650) > 4000);
        Assert.True(Changed(items, ally, 630, 460, 940, 650) > 100);
        Assert.True(ally.AsSpan().SequenceEqual(Draw()));
        session = Ff9Session.Restore(resources, session.Capture());
        battle = Assert.IsType<Ff9Battle>(session.Battle);
        Assert.True(battle.ChoosingTarget);
        Assert.Equal(1 << battle.ReadySlot!.Value, battle.SelectedMask);
        scene.Invalidate();
        Assert.True(ally.AsSpan().SequenceEqual(Draw()));
        Press(Ff9Session.SelectButton);
        Assert.True(battle.HelpVisible);
        Assert.True(Changed(ally, Draw(), 0, 0, 960, 200) > 100);
        Press(Ff9Session.SelectButton);
        Press(Ff9Session.CancelButton);
        Assert.False(battle.ChoosingTarget);
        Assert.Equal(BattleActionKind.Item, battle.SelectedAction);
        Assert.False(battle.SelectingCommand);
        Press(Ff9Session.CancelButton);
        Assert.True(battle.SelectingCommand);
        Assert.Equal(14, battle.SelectedCommand);

        void CheckBindingHint(Color[] before, int centerY)
        {
            ControlsProfile profile = keyboard.Profile;
            keyboard.Profile = profile.WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Microsoft.Xna.Framework.Input.Keys.F22], []));
            Color[] remapped = Draw();
            Assert.True(Changed(before, remapped, 65, centerY - 12, 410, centerY + 12) > 20);
            Assert.Equal(0, Changed(before, remapped, 65, centerY + 14, 410, 615));
            keyboard.Profile = profile;
        }

        Color[] Draw(bool automatic = false)
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, automatic, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }

        void Press(int buttons)
        {
            session.Tick(new FieldInput(buttons) { BattleMenu = true });
            session.Tick(new FieldInput(0) { BattleMenu = true });
        }

        int Changed(Color[] a, Color[] b, int left, int top, int right, int bottom)
        {
            int changed = 0;
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    if (a[y * target.Width + x] != b[y * target.Width + x])
                    {
                        changed++;
                    }
                }
            }
            return changed;
        }
    }
}
