using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class OriginalSaveBankTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_save_and_transfer_use_the_same_chocobo_destination_projection(bool remastered)
    {
        string original = remastered
            ? Path.Combine(directory, "FINAL FANTASY VIII Remastered", "Steam", "123", "game_data", "user", "saves")
            : Path.Combine(directory, "user_1234abcd");
        Directory.CreateDirectory(original);
        GameState fixture = OriginalChocoboWorldExportTests.State(away: true);
        GameState LoadNative(string path) => NativePcSaveConverter.Import(File.ReadAllBytes(path), Defaults() with { PocketStation = fixture.PocketStation }, id => $"field{id}", "en");
        PlayerSaveStore store = new(Path.Combine(directory, "checkpoint.json"), Path.Combine(directory, "memoria"), originalDirectory: original, loadOriginal: LoadNative, discoverOriginalSaves: false);
        GameState source = Defaults() with
        {
            PocketStation = fixture.PocketStation,
            ChocoboWorldJourney = fixture.ChocoboWorldJourney,
            ChocoboRewards = fixture.ChocoboRewards,
            GameplayPreferences = fixture.GameplayPreferences
        };
        source.Economy!.Items[0] = new(100, 1);
        GameSession session = new(source);
        string first = store.GetPath(101);
        string second = store.GetPath(102);
        string companion = Path.Combine(original, "chocorpg.ff8");

        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Export(source));
        Assert.Throws<NotSupportedException>(() => store.Save(101, session));
        Assert.False(File.Exists(first));
        store.Save(101, session, reviewedChocobo: OriginalChocoboWorldExport.Prepare(session.State, first));
        store.Save(1, session);
        byte[] retained = File.ReadAllBytes(store.GetPath(1));
        GameState reviewedSource = store.Load(1);
        store.Transfer(1, 102, reviewedSource: reviewedSource, reviewedChocobo: OriginalChocoboWorldExport.Prepare(reviewedSource, second));

        foreach (int slot in new[] { 101, 102 })
        {
            GameState exported = store.Load(slot);
            Assert.Equal(new NativeItemStock(100, 1), exported.Economy!.Items[0]);
            Assert.Equal(remastered ? 0 : 2, exported.PocketStation!.Flags & 2);
            Assert.Equal(100, exported.PocketStation.Level);
            Assert.Null(exported.ChocoboWorldJourney);
        }
        Assert.Equal(retained, File.ReadAllBytes(store.GetPath(1)));
        Assert.True(session.State.ChocoboWorldJourney!.IsAway);
        Assert.Equal(!remastered, File.Exists(companion));
        Assert.Equal(!remastered, File.Exists(Path.Combine(original, "metadata.xml")));
        if (!remastered)
        {
            Assert.Equal(NativeChocoboWorldExportProjection.WithClassicAnimation(fixture.ChocoboWorldJourney!.NativeWorld.AsSpan()), NativeChocoboWorldReader.Read(File.ReadAllBytes(companion)).RawWorld.ToArray());
        }
    }
}
