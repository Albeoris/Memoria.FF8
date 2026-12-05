using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Media;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class VibrationRestorationTests
{
    [Fact]
    public void DolletExecutesItsThreeMovieCuesAndResumesAnActivePulse()
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("App.Tests.VibrationRestorationTests.DolletBeforeLanding");
        GameSession session = new(GameSession.Load(source));
        using MovieClock clock = new(session, directory);
        using GameWorld world = new(session, directory, clock);
        world.EnsureField();
        Assert.Equal(339, session.State.FieldId);
        for (int callback = 0; callback < 8 && !session.IsMoviePlaying; callback++)
        {
            world.Events.Step();
        }
        Assert.True(session.IsMoviePlaying);
        Assert.Equal(3, session.State.MovieIndex);
        MovieInformation movie = clock.Prepare();
        Assert.Equal(1100, movie.FrameCount);

        List<(int Frame, int Operation, int Pattern, int Priority)> cues = [];
        world.Events.CommandExecuted += command =>
        {
            if (command.Name == "SETVIBRATE")
            {
                cues.Add((clock.State.FrameIndex, command.Operation, command.Arguments[0], command.Arguments[1]));
            }
        };
        int remainder = session.VibrationProcess!.QuarterClockRemainder;
        Assert.True(world.AdvanceMovieFrame(new MoviePlaybackState(2, 1099, true, false, false), 2 / movie.FramesPerSecond, 0, 0, vibrationClockUnits: 3));
        Assert.Equal((remainder + 3) % 4, session.VibrationProcess!.QuarterClockRemainder);
        Assert.Equal(697, clock.AdvanceFrames(697));
        Assert.Empty(cues);
        Assert.Equal(1, clock.AdvanceFrames(1));
        Assert.Equal([(700, 940, 32, 1)], cues);
        NativeVibrationProcessState first = session.VibrationProcess!;
        Assert.Equal((byte)192, first.Ports[0].RequestedA);
        Assert.True(first.IsPlaying(first.LastSetReturn));

        string interim = TestResources.ArtifactFile("dollet-active-vibration.ffsave");
        session.Save(interim, compact: true);
        GameSession restored = new(GameSession.Load(interim));
        using MovieClock restoredClock = clock.CreateSynchronizedPeer(restored);
        using GameWorld restoredWorld = new(restored, directory, restoredClock);
        restoredWorld.EnsureField();
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restoredWorld.Events.Capture()));
        for (int callback = 0; callback < 24; callback++)
        {
            Assert.Equal(1, clock.AdvanceFrames(1));
            Assert.Equal(1, restoredClock.AdvanceFrames(1));
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.VibrationProcess), JsonSerializer.SerializeToElement(restored.VibrationProcess)));
        }
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restoredWorld.Events.Capture()));

        Assert.Equal(200, clock.AdvanceFrames(200));
        Assert.Equal((byte)192, session.VibrationProcess!.Ports[0].RequestedA);
        Assert.Equal(132, clock.AdvanceFrames(132));
        Assert.Equal((byte)160, session.VibrationProcess!.Ports[0].RequestedA);
        Assert.Equal([(700, 940, 32, 1), (924, 948, 33, 1), (1056, 976, 34, 1)], cues);
        Assert.Equal(43, clock.AdvanceFrames(43));
        Assert.False(session.IsMoviePlaying);
        Assert.All(session.VibrationProcess!.Slots, slot => Assert.Equal(0, slot.Priority));
    }

    [Fact]
    public void InstalledModCatalogReplacesProfilesAndRejectsAnInvalidRefreshBeforePublication()
    {
        const string id = "Memoria/vibration-fixture";
        const string document = """
            {
              "version": 1,
              "field": { "size": 64, "profiles": { "32": [[64, 2, 0], []] } },
              "battleTrigger": { "size": 64, "profiles": {} },
              "system": { "size": 64, "profiles": {} },
              "world": { "size": 64, "profiles": {} },
              "battleEffects": []
            }
            """;
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(TestResources.ArtifactDirectory, "VibrationMods");
        string package = Path.Combine(mods, "Memoria", "vibration-fixture");
        Directory.CreateDirectory(Path.Combine(package, "gameplay"));
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"vibration-fixture","name":"Vibration fixture","package":"Gameplay","description":{"en":"Replaces one field motor envelope."}}""");
        string file = Path.Combine(package, VibrationProfileMods.PayloadPath);
        File.WriteAllText(file, document);
        ModDirectories locations = new(mods, [], mods, mods);
        using (GameResourceHost host = new(directory, applicationBaseDirectory: TestResources.ArtifactDirectory, watch: false, modLocations: locations))
        using (GameAssets assets = new(directory, resources: host.Resources))
        {
            Assert.Contains(host.Mods.Catalog.Packages, candidate => candidate.Id == id && candidate.Status == ModEffectiveStatus.Active);
            Assert.Equal((byte)64, FirstSample(assets.ReadVibrationProfiles()));
            File.WriteAllText(file, document.Replace("[64, 2, 0]", "[64, 0, 0]", StringComparison.Ordinal));
            host.Mods.RequestRefresh();
            Assert.False(host.Pump(force: true));
            Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "Memoria.InvalidVibrationProfiles" && diagnostic.PackageId == id);
            Assert.Equal((byte)64, FirstSample(assets.ReadVibrationProfiles()));
            Assert.True(host.Mods.SetEnabled(id, false).Success);
        }
        using GameResourceHost reopened = new(directory, applicationBaseDirectory: TestResources.ArtifactDirectory, watch: false, modLocations: locations);
        using GameAssets defaults = new(directory, resources: reopened.Resources);
        Assert.Same(VibrationProfileCatalog.BuiltIn, defaults.ReadVibrationProfiles());
        Assert.Equal((byte)192, FirstSample(defaults.ReadVibrationProfiles()));

        static byte FirstSample(VibrationProfileCatalog catalog) => NativeVibrationProcessState.FromColdProcess().Enqueue(catalog.Field, 32, 1).State.Advance(4).Ports[0].RequestedA;
    }
}
