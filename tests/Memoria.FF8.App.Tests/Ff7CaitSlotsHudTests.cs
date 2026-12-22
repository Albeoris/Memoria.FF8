using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7CaitSlotsHudTests
{
    [Fact]
    public void TransformSharesHitPointsWithTheGuestWhenReturningFromBattle()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Progress progress = WithSlots(original.Progress) with { Party = [0, 6, 255], FullCombatEnabled = true };
        using Ff7Session host = Ff7Session.Restore(installation, original.Capture() with { Progress = progress });
        host.Host.StartEncounter(new(host.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(host.Battle);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(installed) };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = host.Capture(), MixedCombat = new(0, 0) }, document);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), battle.Capture(), [new(0, 0, 0)], []);
        Ff7BattleGuestVitalsBinding guest = CrossoverBattleVitalsSettlement.ReadBinding(envelope, roster, installed, assets);
        battle.BindGuestVitals(guest);
        Ff7SessionSave entry = host.Capture();
        Ff7BattleSnapshot ready = entry.Battle! with { Intro = null };
        Ff7BattleActorState cait = ready.Actors[1];
        ready.Actors[1] = cait with { Actor = cait.Actor with { HitPoints = 100 }, AwaitingTurn = true, Gauge = ushort.MaxValue };
        using Ff7Session resumed = Ff7Session.Restore(installation, entry with { Battle = ready });
        Ff7BattleSession run = resumed.Battle!;
        Assert.True(run.Submit(1, Ff7BattleCommand.Limit, 0xAC, 0x30));
        for (int tick = 1; tick <= 360 && (run.Actors[1].CaitTransform is null || run.Action is not null); tick++)
        {
            run.Advance(waitForCommand: true, confirmLimit: tick is 24 or 40 or 80);
        }
        Assert.True(run.Actors[0].RemovedFromParty);
        Assert.Equal((uint)(guest.InitialHp + 100), run.Actors[1].Actor.HitPoints);
        Ff7SessionSave exit = resumed.Capture();
        using Ff7Session returning = Ff7Session.Restore(installation, exit with { Battle = exit.Battle! with { Outcome = Ff7BattleOutcome.Escaped } });
        for (int tick = 0; tick < 360 && !returning.Battle!.ResultReady; tick++)
        {
            returning.Battle!.Advance();
        }
        CombinedSessionSave terminal = envelope with { Ff7 = returning.Capture() };
        CrossoverBattleVitalsSettlementResult result = CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game);
        NativeCharacterVital updated = CrossoverSaveAdapter.ReadFf8(result.Save).Characters.Records[guest.OriginRow];
        Assert.Equal((guest.InitialHp + 100) / 2, updated.HitPoints.Minimum);
        Assert.Equal(progress.Party, result.Save.Ff7!.Progress.Party);
        Assert.Equal(progress.Characters[0].NativeRecord, result.Save.Ff7.Progress.Characters[0].NativeRecord);
        Assert.Same(result.Save, CrossoverBattleVitalsSettlement.PrepareResult(result.Save, installation, game, result.Receipt).Save);
    }

    private static Ff7Progress WithSlots(Ff7Progress progress)
    {
        Ff7CharacterState[] members = progress.Characters.ToArray();
        byte[] record = members[6].NativeRecord.ToArray();
        record[14] = 2;
        record[15] = byte.MaxValue;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(34), 9);
        members[6] = members[6] with { NativeRecord = record };
        return progress with { Characters = members };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlotsUsesNativeSymbolsAndStopsOneReelPerInput(bool mouse)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the installed original FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<Ff7BattleAttack> limits = Ff7PcExecutableData.LoadBattleLimits(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 300);
        Ff7Progress progress = WithSlots(original.Progress) with { Party = [6, 255, 255] };
        Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, limits: limits, installation: installation);
        Ff7BattleSnapshot ready = Open().Capture() with { Intro = null };
        ready.Actors[0] = ready.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
        Ff7BattleSession battle = Open(ready);
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        Ff7BattleCommandOption slots = Assert.Single(battle.PlayerMenuCommands(0), option => option.Command == Ff7BattleCommand.Limit);
        Invoke("SelectBattleAction", battle, 0, slots);
        Assert.True(battle.CaitSlotsSelecting);
        Assert.Null(Get("selectedBattleCommand"));
        PcTextureImage[] native = Ff7PcExecutableData.LoadCaitSlotImages(installation);
        Assert.Equal(18, native.Length);
        Assert.Equal(8, native.Distinct().Count());
        Assert.NotSame(native[0], native[6]);
        Assert.Same(native[5], native[17]);
        Assert.All(native, sprite =>
        {
            Assert.Equal(64, sprite.Width);
            Assert.Equal(96, sprite.Height);
            Assert.Contains(sprite.Argb.ToArray(), color => (color >> 24) != 0);
        });
        UiImageSource[] images = Enumerable.Range(0, native.Length).Select(index => new UiImageSource(UiImageKind.HostArtwork, index)).ToArray();
        BattleHudLayout layout = new(new(0, 0, 960, 672));
        BattleUiTests.TestCanvas first = new();
        UiRect panel = Ff7Scene.DrawCaitSlots(first, new UiTheme(), layout, 1f, battle, images, "Slots", "Stop");
        Assert.Equal(new[] { 5, 8, 16 }, first.Images.Select(image => image.Source.Id));
        Assert.Equal(0, first.ClipDepth);
        Assert.Contains("Stop", first.Texts);
        Set("caitSlotBounds", panel);
        Set("semanticInput", new InputFrame(0, 0, false, true, false, false));
        Invoke("ReadCaitSlots", battle, false);
        Assert.False(battle.CaitSlotsSelecting);
        Assert.Equal(0, battle.ReadyPlayer);
        Invoke("SelectBattleAction", battle, 0, slots);
        Set("semanticInput", default(InputFrame));
        Invoke("ReadCaitSlots", battle, true);
        Assert.Equal(false, Get("pendingLimitConfirm"));
        for (int tick = 0; tick < 9; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        BattleUiTests.TestCanvas moving = new();
        Ff7Scene.DrawCaitSlots(moving, new UiTheme(), layout, 1f, battle, images, "Slots", "Stop");
        Assert.Equal(0, moving.ClipDepth);
        Assert.Equal(6, moving.Images.Count);
        Set("semanticInput", new InputFrame(0, 0, !mouse, false, false, false));
        Set("pointerState", new MouseState((int)panel.X + 8, (int)panel.Y + 8, 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        Invoke("ReadCaitSlots", battle, mouse);
        battle.Advance(waitForCommand: true, confirmLimit: Assert.IsType<bool>(Get("pendingLimitConfirm")));
        Assert.Equal(1, battle.CaitSlots.Stops);
        Set("semanticInput", new InputFrame(0, 0, false, true, false, false));
        Invoke("ReadCaitSlots", battle, false);
        Assert.True(battle.CaitSlotsSelecting);
        Assert.Equal(false, Get("pendingLimitConfirm"));

        void Set(string field, object value) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, value);
        object? Get(string field) => typeof(Ff7Scene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene);
        object? Invoke(string method, params object[] arguments) => typeof(Ff7Scene).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, arguments);
    }
}
