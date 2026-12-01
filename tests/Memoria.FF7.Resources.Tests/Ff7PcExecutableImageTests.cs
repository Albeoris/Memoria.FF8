namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7PcExecutableImageTests
{
    [Fact]
    public async Task VerifiedImageIsSharedByConcurrentReadersAndSurvivesReplacingItsSource()
    {
        string? installed = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(installed), "Select original FFVII resources for the executable-image check.");
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-image-");
        try
        {
            string path = Path.Combine("ff7", "resources", "ff7_1.02", "ff7_en");
            string imagePath = Path.Combine(temporary.FullName, path);
            Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
            File.Copy(Path.Combine(installed, path), imagePath);
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            Ff7Installation profile = Ff7Installation.Discover(temporary.FullName);

            static Ff7BattlePlacement Placement(Ff7Installation installation) => Ff7PcExecutableData.LoadBattlePlacement(installation).Party(0, 3, 0, 0, false);

            CancellationToken stop = TestContext.Current.CancellationToken;
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<Ff7BattlePlacement> placement = Task.Run(async () =>
            {
                await release.Task.WaitAsync(stop);
                return Placement(profile);
            }, stop);
            Task<IReadOnlyList<short[]>> jumps = Task.Run(async () =>
            {
                await release.Task.WaitAsync(stop);
                return Ff7PcExecutableData.LoadBattleJumpDeltas(profile);
            }, stop);
            release.SetResult();
            await Task.WhenAll(placement, jumps);
            Ff7BattlePlacement expectedPlacement = await placement;
            IReadOnlyList<short[]> firstJumps = await jumps;
            short expectedJump = firstJumps[0][0];
            firstJumps[0][0] ^= 1;
            Assert.Equal(expectedJump, Ff7PcExecutableData.LoadBattleJumpDeltas(profile)[0][0]);

            // A new profile must validate its own image even when an existing profile has pinned the old bytes.
            byte[] altered = File.ReadAllBytes(imagePath);
            altered[^1] ^= 1;
            File.WriteAllBytes(imagePath, altered);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);
            File.WriteAllBytes(imagePath, [0x4D, 0x5A]);
            Assert.Contains("content hash is unsupported", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);
            File.Delete(imagePath);
            Assert.Contains("no supported native execution-data profile", Assert.Throws<InvalidDataException>(() => Placement(Ff7Installation.Discover(temporary.FullName))).Message);

            Assert.Equal(expectedPlacement, Placement(profile));
            Assert.Equal(expectedJump, Ff7PcExecutableData.LoadBattleJumpDeltas(profile)[0][0]);
            Assert.NotEmpty(Ff7PcExecutableData.LoadBattleLimits(profile));
            Assert.NotEmpty(Ff7PcExecutableData.LoadBeatRushReel(profile));
            Assert.NotEmpty(Ff7PcExecutableData.LoadBattleActorModelResources(profile).PlayerHurtActions);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }
}
