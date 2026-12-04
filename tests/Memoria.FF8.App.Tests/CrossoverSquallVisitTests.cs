using System.Diagnostics;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverSquallVisitTests
{
    [Fact]
    public void ReplacingTheGuestPackageBetweenVisitsPublishesOneAppearanceAndStatus()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "An installed-game graphics host is required.");
        string ff8 = TestResources.GameDirectory;
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Select an installed FFVII game.");
        string checkpoint = TestResources.FixturePath("App.Tests.CrossoverSquallVisitTests.Combined");
        CombinedSessionSave original = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(checkpoint));
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-guest-visits-");
        try
        {
            string mods = temp.CreateSubdirectory("mods").FullName;
            LaunchOptions options = new()
            {
                GameDirectory = ff8,
                Ff7GameDirectory = ff7,
                ResourceLanguage = "en",
                ModsDirectory = mods,
                ModLocations = new(mods, [mods], mods, mods),
                SavePath = Path.Combine(temp.FullName, "session.json"),
                SettingsDirectory = temp.CreateSubdirectory("settings").FullName,
                ControlStep = true,
                ControlExclusive = true,
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 800,
                Height = 600,
                ResolutionSpecified = true,
                CaptureAfterSeconds = 0
            };
            using GameAssets native = new(ff8);
            GameplaySaveComponentDocument origin = CrossoverSaveAdapter.ReadFf8ForResume(original);
            NativeCharacterVitals vitals = origin.RestoreCharacterVitals(native.ReadNewGameCharacterVitals());
            byte weapon = checked((byte)(origin.BattleLoadouts?.ResolveWeaponId(0) ?? vitals.Records[0].Weapon));
            int nativeHp = CrossoverGuestRecord.MaximumHitPoints(vitals, 0, 0, weapon);
            const int bonusA = 321;
            const int bonusB = 900;
            OfficialModComponent component = OfficialModCatalog.GirlNextDoor with { Id = "guest-visit", RuntimePackageId = "Memoria/guest-visit", SettingsKey = "guest-visit", Name = "Guest Visit", Description = "Guest appearance and equipment rules." };
            var a = Package("1.0.0", false, bonusA);
            var b = Package("2.0.0", true, bonusB);
            var rejected = Package("3.0.0", false, bonusA, invalid: true);
            using (GameResourceHost initial = GameResourceHost.OpenForPlayerLoad(options))
            {
                AssertInstalled(Install(initial, a), a.Entry);
            }
            Visit first = ReadVisit(original, "a");
            Assert.Equal(nativeHp + bonusA, first.MaxHp);
            Assert.True(first.Frame.FirstPixels > 0);
            CombinedSessionSave secondEntry = ReturnThroughFf8(first, (host, pump) => AssertInstalled(Install(host, b, pump), b.Entry));
            Visit second = ReadVisit(secondEntry, "b");
            Visit cold = ReadVisit(secondEntry, "cold-b");
            Assert.Equal(nativeHp + bonusB, second.MaxHp);
            Assert.True(second.Frame.AlternatePixels > first.Frame.AlternatePixels);
            Assert.True(first.Frame.FirstPixels > second.Frame.FirstPixels);
            Assert.Equal((second.Frame, second.MaxHp), (cold.Frame, cold.MaxHp));
            CombinedSessionSave afterRejection = ReturnThroughFf8(second, (host, pump) =>
            {
                ModPackageInstallResult result = Install(host, rejected, pump);
                AssertInstalled(result, b.Entry);
                Assert.False(string.IsNullOrWhiteSpace(result.LastChangeError));
            });
            Visit retained = ReadVisit(afterRejection, "retained-b");
            Assert.Equal(second.MaxHp, retained.MaxHp);
            Assert.Equal(second.Frame, retained.Frame);
            CombinedSessionSave fallbackEntry = ReturnThroughFf8(retained, (host, _) =>
            {
                Assert.True(host.Mods.SetEnabled(component.RuntimePackageId, false).Success);
            }, enabled: false);
            Visit fallback = ReadVisit(fallbackEntry, "native");
            Assert.Equal(nativeHp, fallback.MaxHp);
            Assert.True(fallback.Frame.FirstPixels < first.Frame.FirstPixels);
            Assert.True(fallback.Frame.AlternatePixels < second.Frame.AlternatePixels);
            TestContext.Current.TestOutputHelper?.WriteLine($"Field {original.Ff7!.FieldName}, tick {original.Ff7.Process.Tick}. Max HP A/B/rejected/native {first.MaxHp}/{second.MaxHp}/{retained.MaxHp}/{fallback.MaxHp}. Marker pixels A/B {first.Frame.FirstPixels}/{second.Frame.AlternatePixels}.");

            (string Path, RemoteModEntry Entry) Package(string version, bool alternate, int amount, bool invalid = false)
            {
                Dictionary<string, byte[]> files = CrossoverSquallAppearanceFixture.Files(ff8, alternate);
                files.Add("gameplay/rules.json", CrossoverSquallStatusFixture.EquipmentRule(weapon, amount));
                if (invalid)
                {
                    files.Add("models/field/bghall_1/0.geometry.glb", "invalid model"u8.ToArray());
                }
                return ManagedNativeModFixture.Create(temp.FullName, version, component, files);
            }

            ModPackageInstallResult Install(GameResourceHost host, (string Path, RemoteModEntry Entry) package, Action? pump = null)
                => ManagedNativeModFixture.ApplyLive(host, package.Path, package.Entry, TestContext.Current.CancellationToken, pump);

            Visit ReadVisit(CombinedSessionSave entry, string name)
            {
                string png = Path.Combine(temp.FullName, name + ".png");
                var prepared = Program.PrepareCombined(options, entry);
                using RecreateGame game = new(options with { InitialState = prepared.Ff8, CaptureFramePath = png }, new GameSession(prepared.Ff8), playerSession: true, initialCrossover: prepared.Envelope);
                game.RunOneFrame();
                Ff7Scene scene = Assert.IsType<Ff7Scene>(game.ActiveFf7Scene);
                Assert.Null(scene.Error);
                var frame = CrossoverSquallAppearanceFixture.ReadFrame(png);
                int maxHp = CrossoverSquallStatusFixture.ReadMaxHp(scene);
                Assert.True(scene.CanSave);
                CombinedSessionSave saved = scene.Capture();
                Assert.Equal(original.Ff7!.FieldName, saved.Ff7!.FieldName);
                Assert.Equal(original.Ff7.Progress.Party, saved.Ff7.Progress.Party);
                Assert.Equal(original.Mappings, saved.Mappings);
                Assert.Contains(saved.GetMixedCombatBindings(), binding => binding.StoryCharacter == 0 && binding.OriginCharacter == 0);
                return new(game.PrepareTransferToFf8(saved), maxHp, frame);
            }

            CombinedSessionSave ReturnThroughFf8(Visit visit, Action<GameResourceHost, Action> update, bool enabled = true)
            {
                var prepared = Program.PrepareCombined(options, RoundTrip(visit.State));
                Assert.Equal(SceneKind.WorldMap, prepared.Ff8.Scene);
                using RecreateGame game = new(options with { InitialState = prepared.Ff8 }, new GameSession(prepared.Ff8), playerSession: true, initialCrossover: prepared.Envelope);
                game.RunOneFrame();
                update(game.ActiveResourceHost, game.RunOneFrame);
                Stopwatch wait = Stopwatch.StartNew();
                while (game.Ff8WorldSwitchUnavailable() is not null || game.ActiveResourceHost.Mods.Catalog.Packages.Any(package => package.Id == component.RuntimePackageId && package.Status == ModEffectiveStatus.Active) != enabled)
                {
                    Assert.True(wait.Elapsed < TimeSpan.FromSeconds(30), "The world map must reach a playable boundary with the requested package selection.");
                    game.RunOneFrame();
                }
                return RoundTrip(game.PrepareTransferToFf7(prepared.Envelope.Mappings));
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void AssertInstalled(ModPackageInstallResult result, RemoteModEntry entry)
    {
        Assert.True(result.Installed, result.Error);
        Assert.Equal(entry.Version, result.Version);
    }

    private static CombinedSessionSave RoundTrip(CombinedSessionSave state)
    {
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, state);
        stream.Position = 0;
        return CombinedSessionCodec.Read(stream);
    }

    private sealed record Visit(CombinedSessionSave State, int MaxHp, CrossoverSquallAppearanceFixture.Fingerprint Frame);
}
