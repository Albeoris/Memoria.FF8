using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed partial class ControllerDeviceTests
{
    [Fact]
    public void Standalone_FFVII_host_delivers_guest_vibration_and_clears_the_actuator_on_menu_focus_and_load()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string? ff7Directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Directory), "Select original FFVII presentation resources.");
        using FileStream fixture = File.OpenRead(TestResources.FixturePath("App.Tests.CrossoverGuestLifecycleMotion.Party"));
        CombinedSessionSave saved = CombinedSessionCodec.Read(fixture);
        string directory = TestResources.ArtifactDirectory;
        string savePath = Path.Combine(directory, "unused.ffsave");
        LaunchOptions options = new()
        {
            GameDirectory = TestResources.GameDirectory,
            SettingsDirectory = directory,
            ControlDirectory = Path.Combine(directory, "controls"),
            IsolatedMods = true,
            ModsDirectory = Path.Combine(directory, "mods"),
            Width = 640,
            Height = 480,
            ResolutionSpecified = true,
            MuteAudio = true,
            SavePath = savePath
        };
        SynchronizationContext? testContext = SynchronizationContext.Current;
        try
        {
            using SdlSession sdl = new();
            using VirtualGamepad pad = new("PS5");
            using Ff7Game host = new(Ff7Installation.Discover(ff7Directory!), "", savePath, new(50, 32000), _ => throw new InvalidOperationException("The saved field fixture does not play movies."), launchOptions: options);
            host.RunOneFrame();
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            Ff7Scene scene = Assert.IsType<Ff7Scene>(typeof(Ff7Game).GetField("scene", members)!.GetValue(host));
            ControllerDevice device = Assert.IsType<ControllerDevice>(typeof(Ff7Game).GetField("controller", members)!.GetValue(host));
            bool focused = true;
            typeof(Ff7Game).GetField("physicalInput", members)!.SetValue(host, new HostPhysicalInput(true, () => focused, () => default, device.Read, () => default));
            void Invoke(string method, params object[] arguments) => typeof(Ff7Game).GetMethod(method, members)!.Invoke(host, arguments);
            void Update() => Invoke("Update", new GameTime());

            Invoke("RestoreStandalone", saved);
            Ff7Session session = scene.Session!;
            IReadOnlyList<PcFieldEncounterTable> tables = PcFieldEncounterTable.Read(session.Field.Container.GetSection(PcFieldSectionKind.Encounters).Span);
            int table = session.Host.Process.BattleTable;
            ushort formation = tables[table == 0 ? 0 : 1].Standard.First(entry => entry.Frequency != 0).Formation;
            session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(formation)), 0);
            Ff7BattleSession battle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, () => Invoke("Draw", new GameTime()));
            Assert.Contains(battle.GuestVitalsBindings, binding => binding.OriginCharacter == 0);

            CrossoverMixedBattle mixed = Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", members)!.GetValue(scene));
            CrossoverGuestEncounter encounter = Assert.IsType<CrossoverGuestEncounter>(typeof(CrossoverMixedBattle).GetField("encounter", members)!.GetValue(mixed));
            NativeVibrationProcessState pulse = NativeVibrationProcessState.FromColdProcess().PublishBattle(VibrationProfileCatalog.BuiltIn, [3], paused: false, resumed: false);
            encounter.AdoptEffectVibration(pulse);

            Update();
            (ushort Large, ushort Small) active = ((ushort)(240 * 257), ushort.MaxValue);
            Assert.Equal(active, pad.LastRumble);

            Invoke("OpenPlayerSaveMenu", PlayerSaveMenuMode.Load);
            Update();
            Assert.Equal(default, pad.LastRumble);
            Assert.Same(pulse, encounter.VibrationProcess);
            Assert.IsType<PlayerSaveMenu>(typeof(Ff7Game).GetField("saveMenu", members)!.GetValue(host)).Close();
            Update();
            Assert.Equal(active, pad.LastRumble);

            focused = false;
            Invoke("OnDeactivated", host, EventArgs.Empty);
            Assert.Equal(default, pad.LastRumble);
            Update();
            Assert.Equal(default, pad.LastRumble);
            focused = true;
            Update();
            Assert.Equal(active, pad.LastRumble);

            Invoke("RestoreStandalone", saved);
            Update();
            Assert.Equal(default, pad.LastRumble);
            Assert.Null(scene.Error);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
        }
    }
}
