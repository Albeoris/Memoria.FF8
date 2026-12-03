using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7FieldMenuActionsTests
{
    [Fact]
    public void StatusUsesResidentAndGuestVitalsFromTheMenuProjection()
    {
        MenuData data = new();
        MenuCharacter resident = new() { Id = "ff7-character/0", Name = "Cloud", InParty = true, Level = 7, CurrentHp = 98, MaximumHp = 384, Experience = 800 };
        resident.Stats["MP"] = 10;
        resident.Stats["Max MP"] = 32;
        data.Characters.Add(resident);
        data.Characters.Add(new() { Id = "ff7-character/1", Name = "Squall", InParty = true, Level = 9, CurrentHp = 325, MaximumHp = 325, Experience = 1650 });
        data.Characters.Add(new() { Id = "ff7-character/2", Name = "Tifa" });
        MenuController menu = new(() => data);
        Ff7Scene.RegisterStatusMenu(menu);
        menu.Open("ff7-status");

        Assert.Equal(new[] { "Cloud   Lv 7", "Squall   Lv 9" }, menu.Entries.Select(entry => entry.Label));
        Assert.Equal(new[] { "HP 98/384", "MP 10/32", "EXP 800" }, menu.CurrentScreen.Details(menu));
        menu.SelectEntry("ff7-status", "ff7-character/1");
        Assert.Equal(new[] { "HP 325/325", "EXP 1650" }, menu.CurrentScreen.Details(menu));

        resident.MaximumHp = null;
        resident.Stats.Remove("Max MP");
        menu.SelectEntry("ff7-status", "ff7-character/0");
        Assert.Equal(new[] { "HP 98", "MP 10", "EXP 800" }, menu.CurrentScreen.Details(menu));
    }

    [Fact]
    public void ScriptedReformMenuSwapsAnUnlockedSlotAndCompletesItsRequest()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave source = original.Capture();
        Ff7Progress progress = source.Progress with { Party = [0, 1, 2], AvailableCharacters = 15, LockedCharacters = 1 };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The Reform fixture has no movie."), audioEnabled: false);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = progress } });
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(7, 0));
        Assert.False(session.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.False(session.CompleteStoryPartyMenu(request.Id, [1, 0, 2]));
        CheckPointerInput(scene, menu, device.Device.Viewport);
        CheckModSearchInput(scene, menu);
        Choose("ff7-story-party", "slot-1");
        Choose("ff7-story-party-reserve", "ff7-character/3");
        Choose("ff7-story-party", "confirm");
        Assert.Null(scene.ActivePlayerMenu);
        Assert.Equal(new[] { 0, 3, 2 }, session.Progress.Party);
        Assert.Equal(new[] { 0, 2, 3 }, Enumerable.Range(9, 3).Select(address => (int)session.Machine.Variables.ReadByte(FieldBank.Persistent1Byte, (byte)address)).Order());
        Assert.True(session.Host.Process.Menu!.Completed);
        Assert.False(session.CompleteStoryPartyMenu(request.Id, [0, 1, 2]));

        void Choose(string screen, string entry)
        {
            menu.SelectEntry(screen, entry);
            scene.Update(new GameTime(), default);
            scene.Update(new GameTime(), new KeyboardState(Keys.X));
            Assert.Null(scene.Error);
        }
    }

    private static void CheckPointerInput(Ff7Scene scene, MenuController menu, Viewport viewport)
    {
        PointerProbe probe = new() { Focusable = true, Width = 100, Height = 100 };
        menu.Register(new() { Id = "pointer-test", Title = "Pointer", Help = "", BuildContent = (_, panel) => panel.Children.Add(probe) });
        menu.Push("pointer-test");
        UiView view = menu.BuildView();
        view.Resize(viewport.Width, viewport.Height);
        (float originX, float originY) = view.ToDesignPoint(0, 0);
        float designUnitsPerPixel = (view.ToDesignPoint(100, 0).X - originX) / 100;
        int x = (int)Math.Round((probe.Bounds.X + 50 - originX) / designUnitsPerPixel);
        int y = (int)Math.Round((probe.Bounds.Y + 50 - originY) / designUnitsPerPixel);

        PointAtProbe(ButtonState.Released);
        Assert.Equal(1, probe.Hovers);
        Assert.Equal(0, probe.Presses);
        PointAtProbe(ButtonState.Pressed, inputActive: false);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(0, probe.Presses);
        PointAtProbe(ButtonState.Released);
        PointAtProbe(ButtonState.Pressed);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(1, probe.Presses);
        PointAtProbe(ButtonState.Released);
        PointAtProbe(ButtonState.Pressed);
        Assert.Equal(2, probe.Presses);
        PointAtProbe(ButtonState.Released);
        menu.Back();

        void PointAtProbe(ButtonState left, bool inputActive = true)
        {
            MouseState mouse = new(x, y, 0, left, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            scene.Update(new GameTime(), default, mouse: mouse, inputActive: inputActive);
            Assert.Null(scene.Error);
        }
    }

    private static void CheckModSearchInput(Ff7Scene scene, MenuController menu)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ff7-mod-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using ModRuntime mods = new(directory, watch: false);
            menu.ConnectMods(mods);
            menu.Push("mods");
            menu.Push("mods-search");

            Press(Keys.X);
            Assert.Equal("mods-search", menu.ScreenId);
            Assert.True(scene.EnterText('X', Keys.X));
            Assert.True(scene.EnterText('V', Keys.V));
            Assert.Contains("XV│", menu.CurrentScreen.Details(menu)[0]);
            Assert.False(scene.EnterText('\b', Keys.Back));
            Press(Keys.Back);
            Assert.Contains("X│", menu.CurrentScreen.Details(menu)[0]);

            Press(Keys.Enter);
            Assert.Equal("mods", menu.ScreenId);
            scene.Update(new GameTime(), new KeyboardState(Keys.Enter));
            Assert.Equal("mods", menu.ScreenId);
            menu.Push("mods-search");
            Press(Keys.Escape);
            Assert.Equal("mods", menu.ScreenId);
            menu.Back();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        void Press(Keys key)
        {
            scene.Update(new GameTime(), default);
            scene.Update(new GameTime(), new KeyboardState(key));
            Assert.Null(scene.Error);
        }
    }

    private sealed class PointerProbe : UiElement
    {
        public int Hovers { get; private set; }
        public int Presses { get; private set; }

        public override void PointerHover(float x, float y)
        {
            Hovers++;
        }

        public override void Pointer(float x, float y)
        {
            Presses++;
        }
    }

    [Fact]
    public void Resident_field_actions_apply_through_the_menu_and_survive_a_cold_save()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");

        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session opening = Ff7Session.NewGame(installation);
        for (int tick = 0; tick < 5000 && (opening.Progress.CompletedBattles.Length == 0 || !opening.CanUsePlayerMenu); tick++)
        {
            if (opening.Host.Process.Movie is { Playing: true } movie)
            {
                opening.Host.PublishMovieFrame(Math.Min(movie.Frame + tick % 2, 1799), movie.Frame >= 1799);
            }
            if (tick % 30 == 0)
            {
                foreach (Ff7Dialogue dialogue in opening.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
                {
                    opening.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
                }
            }
            if (tick >= 4110 && !opening.Host.Process.PlayerLocked)
            {
                opening.MovePlayer(0, -1, true);
            }
            opening.AdvanceTick();
        }
        Assert.True(opening.CanUsePlayerMenu);
        Assert.Equal(300, Assert.Single(opening.Progress.CompletedBattles).Formation);

        Ff7SessionSave source = opening.Capture();
        Ff7CharacterState cloud = source.Progress.Characters.Single(character => character.Id == 0);
        byte[] native = cloud.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(48), 20);
        BinaryPrimitives.WriteUInt32LittleEndian(native.AsSpan(64), 0x35);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(34), (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(native.AsSpan(34)) | 1 << 3));
        native[15] = 128;
        var materiaRecords = Ff7MateriaResources.LoadRecords(installation);
        int underwater = Enumerable.Range(0, materiaRecords.Count).Single(id => materiaRecords[id].Span[13] == 0 && materiaRecords[id].Span[14] == 12);
        Ff7Progress progress = source.Progress with
        {
            Characters = source.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = native, HitPoints = 1, MagicPoints = 20 } : character).ToArray(),
            Inventory = [.. source.Progress.Inventory.Where(item => item.ItemId is not (0 or 129)), new(0, 2), new(129, 1)],
            Materia = Ff7NativeMateriaInventory.Acquire(source.Progress.Materia, underwater, 4800)
        };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The post-battle menu fixture cannot request a movie."), audioEnabled: false);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        scene.Continue(new() { ActiveGame = SessionGame.Ff7, Ff7 = source with { Progress = progress } });

        Press(Keys.V);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "switch-party-menu");
        Choose("main", "mods");
        Choose("ff7-enemy-integration", "Disabled");
        Assert.Equal(Ff7EnemyIntegrationPreference.Disabled, scene.Capture().EnemyIntegration!.Preference);
        Root();
        int startingMp = Resident().MagicPoints;
        Choose("main", "items");
        Choose("ff7-items", "ff7-item/0");
        Choose("ff7-item-target", "ff7-character/0");
        Assert.Equal(101, Resident().HitPoints);
        Assert.Equal(1, scene.Session!.Progress.Inventory.Single(item => item.ItemId == 0).Quantity);

        Root();
        Choose("main", "magic");
        Choose("ff7-magic", "ff7-character/0");
        Choose("ff7-magic-character", "spell-0");
        Choose("ff7-magic-target", "ff7-character/0");
        Assert.True(Resident().HitPoints > 101);
        Assert.Equal(startingMp - 5, Resident().MagicPoints);

        Root();
        Choose("main", "materia");
        Choose("ff7-materia", "ff7-character/0");
        Ff7Session session = scene.Session!;
        Ff7EquippedMateriaSlot cureMateriaSlot = session.EquippedMateria(0).Single(slot => slot.MateriaId == 0x35);
        string equippedSlotId = cureMateriaSlot.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string stockSlotId = session.Progress.Materia.Single(materia => materia.MateriaId == underwater).NativeSlot!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Choose("ff7-materia-slots", equippedSlotId);
        Choose("ff7-materia-stock", stockSlotId);
        Assert.Equal(128, session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) & 128);
        Assert.Contains(session.EquippedMateria(0), slot => slot.Slot == cureMateriaSlot.Slot && slot.MateriaId == underwater && slot.AbilityPoints == 4800);
        Choose("ff7-materia-slots", equippedSlotId);
        Choose("ff7-materia-stock", stockSlotId);
        Assert.Equal(0, session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) & 128);
        Assert.Contains(cureMateriaSlot, session.EquippedMateria(0));
        Assert.Contains(session.Progress.Materia, materia => materia.MateriaId == underwater && materia.AbilityPoints == 4800);

        Root();
        Choose("main", "equip");
        Choose("ff7-equip", "ff7-character/0");
        Choose("ff7-equip-character", "Weapon");
        Choose("ff7-equip-choice", "129");
        Assert.Equal(1, Resident().NativeRecord[28]);
        Assert.Contains(scene.Session!.Progress.Inventory, item => item.ItemId == 128);
        Assert.DoesNotContain(scene.Session.Progress.Inventory, item => item.ItemId == 129);

        Root();
        Choose("main", "limit");
        Choose("ff7-limit", "ff7-character/0");
        Choose("ff7-limit-character", "set");
        Choose("ff7-limit-set", "level-2");
        Choose("ff7-limit-confirm", "no");
        Assert.Equal(128, Resident().NativeRecord[15]);
        Choose("ff7-limit-set", "level-2");
        Choose("ff7-limit-confirm", "yes");
        Assert.Equal(2, Resident().NativeRecord[14]);
        Assert.Equal(0, Resident().NativeRecord[15]);

        CombinedSessionSave saved = scene.Capture();
        Assert.Equal(JsonSerializer.Serialize(source.Vm), JsonSerializer.Serialize(saved.Ff7!.Vm));
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, saved);
        stream.Position = 0;
        scene.Continue(CombinedSessionCodec.Read(stream));
        Assert.Equal(JsonSerializer.Serialize(saved.Ff7.Progress), JsonSerializer.Serialize(scene.Session!.Progress));

        Ff7Session restored = scene.Session;
        FieldHostRequest request = new(1L << 40, restored.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(14, 0));
        Assert.False(restored.Host.Execute(request).Completed);
        CombinedSessionSave? continuation = null;
        scene.SaveRequested += result => continuation = result;
        scene.Update(new GameTime(), default);
        menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Choose("ff7-native-save", "save");
        Assert.Equal(request.Id, continuation?.Ff7?.Process.Menu?.RequestId);
        Choose("ff7-native-save", "cancel");
        Assert.Equal(Ff7SaveMenuOutcome.Cancelled, restored.Host.Process.Menu?.SaveOutcome);
        Assert.Null(scene.ActivePlayerMenu);

        Ff7CharacterState Resident() => scene.Session!.Progress.Characters.Single(character => character.Id == 0);

        void Choose(string screen, string entry)
        {
            menu.SelectEntry(screen, entry);
            Press(Keys.X);
        }

        void Root()
        {
            while (menu.ScreenId != "main")
            {
                Assert.True(menu.IsOpen);
                menu.Back();
            }
        }

        void Press(Keys key)
        {
            GameTime time = new(TimeSpan.Zero, TimeSpan.Zero);
            scene.Update(time, default);
            scene.Update(time, new KeyboardState(key));
            Assert.Null(scene.Error);
        }
    }
}
