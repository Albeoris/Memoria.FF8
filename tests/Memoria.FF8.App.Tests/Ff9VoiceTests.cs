using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Memoria.FF8.Audio;
using Memoria.FF8.Mods;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9VoiceTests(ITestOutputHelper output) : IDisposable
{
    private readonly DirectoryInfo temporary = Directory.CreateTempSubdirectory("voice-");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeclarativeRulesRespectSpeakerStatusPriorityAndRejectUnknownCode()
    {
        string payload = Directory.CreateDirectory(Path.Combine(temporary.FullName, "content")).FullName;
        string voices = Directory.CreateDirectory(Path.Combine(payload, "StreamingAssets", "Assets", "Resources", "Sounds", "Voices", "US", "Battle")).FullName;
        File.WriteAllText(Path.Combine(voices, "entry.ogg"), "placeholder");
        File.WriteAllText(Path.Combine(payload, "Memoria.ini"), "[VoiceActing]\nEnabled=1\nVolume=70\nStopVoiceWhenDialogDismissed=1\nAutoDismissDialogAfterCompletion=1");
        File.WriteAllText(Path.Combine(payload, "BattleVoiceEffects.txt"), """
            >BattleInOut Zidane
            WhenBattleStart
            VoicePath:Battle/entry
            Priority:10
            [Condition] IsCharacterInParty(CharacterId_Zidane) [/Condition]
            >Act Vivi
            WhenHitEffect
            VoicePath:Battle/attack1,attack2
            [Condition] !TargetIsPlayer && AbilityId == BattleAbilityId_Blizzard && (EffectTargetFlags & CalcFlag_Critical) [/Condition]
            >StatusChange Zidane
            WhenAdded
            Status:LowHP
            VoicePath:Battle/entry
            [Condition] CheckAnyStatus(CurrentStatus, BattleStatus_LowHP) [/Condition]
            >Act Vivi
            VoicePath:Battle/invalid
            [Condition] Unsupported(1) [/Condition]
            >Act Vivi
            VoicePath:Battle/malformed
            [Condition] !CurrentStatus
            """);
        using Ff9Content content = await Install(payload);
        Assert.Equal(new Ff9VoiceSettings(true, true, true, 70), content.Voice);
        Assert.Equal(3, content.BattleVoices.Count);
        BattleVoiceRule hit = content.BattleVoices[1];
        Assert.Equal(2, hit.Variants.Length);
        Assert.Null(hit.Variants[0]("US"));
        Assert.NotNull(content.BattleVoices[0].Variants[0]("US"));
        Assert.Null(content.BattleVoices[0].Variants[0]("JP"));
        BattleVoiceFacts facts = new(0, 0, 1, 1, 0, new(1, 0, 1, (uint)BattleCondition.LowHp, null), null, new(byte.MaxValue, 0, 2, 0, 0));
        Assert.True(content.BattleVoices[0].Allows(facts));
        Assert.False(content.BattleVoices[0].Allows(facts with { PartyMask = 2 }));
        Assert.False(hit.Allows(facts));
        Assert.True(hit.Allows(facts with { Ability = 29, TargetFlags = 4 }));
        Assert.False(hit.Allows(facts with { Ability = 29, TargetFlags = 1 }));
        Assert.True(content.BattleVoices[2].Allows(facts));
        Assert.False(content.BattleVoices[2].Allows(facts with { Speaker = null }));
    }

    [Fact]
    public void CompletionOnlyAdvancesTheSameUntimedPageWithoutAChoice()
    {
        DialogState dialog = new();
        DialogPage page = Assert.Single(DialogPage.Parse("Text"));
        int triggered = 0;
        int signal = 0;
        int choice = 0;
        bool Advance() => dialog.Advance(page, default, ref triggered, ref signal, ref choice);
        dialog.CompleteVoice(1);
        Assert.False(Advance());
        dialog.CompleteVoice(0);
        dialog.Timer = 5;
        Assert.False(Advance());
        dialog.Timer = 0;
        dialog.ChoiceCount = 2;
        Assert.False(Advance());
        dialog.ChoiceCount = 0;
        Assert.True(Advance());
    }

    [Fact]
    public async Task BattleTriggersAndFieldCandidatesUseTheirOriginalOwners()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(game), "Select installed FFIX resources.");
        using Ff9Resources original = new(game);
        var (map, zone) = original.Catalog.Locations.First();
        FieldResources field = new(map, "test", [], null, null, null, new Dictionary<int, string> { [4] = "Alice\n“Text[PAGE]Next" });
        string payload = Directory.CreateDirectory(Path.Combine(temporary.FullName, "content")).FullName;
        string prefix = $"{zone}/va_4";
        string[] paths = [prefix + "_P0", prefix + "_ID8_P0", prefix + "_Alice_P0", prefix + "_P1_2", "Battle/305/va_4", "Battle/general/va_4", "battle/specific"];
        foreach (string path in paths)
        {
            string file = Path.Combine(payload, "StreamingAssets", "Assets", "Resources", "Sounds", "Voices", "US", path + ".ogg");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "Not audio. Selecting a voice must not decode it.");
        }
        File.WriteAllLines(Path.Combine(payload, "BattleVoiceEffects.txt"), paths.Select(path => $">BattleInOut Zidane\nVoicePath:{path}"));
        using Ff9Content content = await Install(payload);
        using Ff9Resources resources = new(game, content: content);
        Ff9VoiceKey[] keys = content.BattleVoices.Select(rule => Assert.IsType<Ff9VoiceKey>(resources.BattleVoice(Assert.Single(rule.Variants)))).ToArray();
        Assert.Equal(paths.Length, keys.Distinct().Count());
        Assert.Same(keys[1], resources.FieldVoice(field, 4, 0, 8));
        Assert.Same(keys[2], resources.FieldVoice(field, 4, 0, null));
        Assert.Same(keys[3], resources.FieldVoice(field, 4, 1, null, 2));
        Assert.Null(resources.FieldVoice(field, 4, 1, null));
        Assert.Null(resources.FindVoice(new Ff9VoiceKey()));
        Ff9VoiceVariant specific = content.BattleVoices[6].Variants[0];
        content.BattleVoices.Clear();
        content.BattleVoices.Add(new(BattleVoiceMoment.BattleStart, [], 0, 0, [_ => null], _ => true));
        content.BattleVoices.Add(new(BattleVoiceMoment.BattleStart, [new(0, null, null)], 2, 0, [specific], facts => facts.Speaker?.Character == 0));
        content.BattleVoices.Add(new(BattleVoiceMoment.HitEffect, [new(0, null, null)], 5, 0, [specific], facts => facts.Ability.HasValue && facts.Target?.Character == byte.MaxValue));
        content.BattleVoices.Add(new(BattleVoiceMoment.Added, [new(0, null, null)], 4, (uint)BattleCondition.LowHp, [specific], _ => true));
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(305), session.Progress, resources.Party, new byte[2048], seed: 1, retainEffectGraphics: false);
        List<BattleSpeech> heard = [];
        battle.Voice += heard.Add;
        battle.Tick();
        Assert.Equal(new BattleSpeech(keys[6], 1, 2), Assert.Single(heard));
        battle.VoiceMessage(4);
        battle.VoiceMessage(4, shared: true);
        Assert.Same(keys[4], heard[1].Key);
        Assert.Same(keys[5], heard[2].Key);
        ((IBattleEventHost)battle).WriteMember(0, 36, 1);
        battle.Tick();
        battle.Tick();
        Assert.Equal(new BattleSpeech(keys[6], 1, 4), Assert.Single(heard, speech => speech.Priority == 4));
        IBattleEventHost host = battle;
        host.WriteMember(0, 36, battle.Units[0].MaxHp);
        for (int tick = 0; tick < 240 && !heard.Any(cue => cue.Priority == 5); tick++)
        {
            host.WriteMember(0, 40, ushort.MaxValue);
            battle.Tick(new FieldInput(battle.ReadySlot == 0 && tick % 2 == 0 ? Ff9Session.ConfirmButton : 0));
        }
        Assert.Equal(new BattleSpeech(keys[6], 1, 5), Assert.Single(heard, speech => speech.Priority == 5));
        content.Voice = content.Voice with { Enabled = false };
        Assert.Null(resources.BattleVoice(null, 4));
    }

    [Fact]
    public async Task SelectedDataOnlyPackageDecodesFieldAndBattleVoices()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF9_VOICE_PACKAGE");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools) && (Directory.Exists(source) || File.Exists(source)), "Select installed resources, media tools and a data-only speech fixture.");
        using ZipArchive? archive = File.Exists(source) ? ZipFile.OpenRead(source) : null;
        using Ff9Content content = await Install(source, async preview =>
        {
            ModPreviewEntry line = preview.Entries.First(item => item.IsMedia && item.Group == "Voices");
            CatalogMediaComparison comparison = await CatalogMediaComparison.OpenAsync(preview, line, new(game), tools, Token, audioEnabled: false);
            try
            {
                Assert.False(comparison.Playback.Before.HasAudio);
                Assert.True(comparison.Playback.After.HasAudio);
                Assert.True(comparison.Playback.DurationSeconds > 0);
            }
            finally
            {
                await comparison.ReleaseAsync();
            }
        });
        using Ff9Resources resources = new(game, content: content);
        if (archive?.GetEntry("BattleVoiceEffects.txt") != null || File.Exists(Path.Combine(source, "BattleVoiceEffects.txt")))
        {
            Assert.NotEmpty(content.BattleVoices);
        }
        Assert.NotNull(resources.Voice);
        output.WriteLine($"Recognized rules {content.BattleVoices.Count}.");
        string root = $"StreamingAssets/Assets/Resources/Sounds/Voices/{resources.Language}/";
        string[] files = archive == null
            ? Directory.GetFiles(Path.Combine(source, root), "va_*", SearchOption.AllDirectories)
            : archive.Entries.Where(entry => entry.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase) && entry.Name.StartsWith("va_", StringComparison.OrdinalIgnoreCase)).Select(entry => entry.FullName).ToArray();
        (int zone, int text) = Sample(files, battle: false);
        (int scene, int message) = Sample(files, battle: true);
        int map = resources.Catalog.Locations.First(pair => pair.Value == zone).Key;
        FieldResources field = new(map, "test", [], null, null, null, new Dictionary<int, string> { [text] = "Spoken" });
        FieldState state = new();
        DialogState dialog = new() { TextId = text };
        state.Dialogs[0] = dialog;
        Ff9VoiceKey key = Assert.IsType<Ff9VoiceKey>(resources.BattleVoice(scene, message));
        PcmMixer mixer = new();
        using PcmAudioOutput device = new(mixer);
        using Ff9FieldAudio audio = new(device, resources, tools, error => Assert.Fail(error.Message));
        audio.UpdateVoices(field, state);
        await Audible();
        if (resources.Voice.AutoDismissDialogAfterCompletion)
        {
            int trigger = 0;
            int signal = 0;
            int choice = 0;
            short[] samples = new short[4096];
            bool closed = false;
            for (int i = 0; i < 2048 && !closed; i++)
            {
                mixer.Render(samples);
                audio.Update(TimeSpan.Zero, false);
                closed = dialog.Advance(field.Page(text, 0), default, ref trigger, ref signal, ref choice);
            }
            Assert.True(closed);
        }
        state.Dialogs.Clear();
        audio.UpdateVoices(field, state);
        audio.PlayBattleVoice(new BattleSpeech(key, 1, 1));
        audio.PlayBattleVoice(new BattleSpeech(key, 3, 0));
        Assert.Equal(1, audio.VoicePriority(1));
        Assert.Null(audio.VoicePriority(2));
        await Audible();

        static (int, int) Sample(string[] files, bool battle)
        {
            foreach (string path in files)
            {
                DirectoryInfo parent = Directory.GetParent(path)!;
                if (parent.Parent!.Name.Equals("battle", StringComparison.OrdinalIgnoreCase) == battle && int.TryParse(parent.Name, out int id) && int.TryParse(Path.GetFileName(path).Split('.')[0].AsSpan(3), out int line))
                {
                    return (id, line);
                }
            }
            throw new InvalidDataException("The selected fixture must contain numbered field and battle lines.");
        }

        async Task Audible()
        {
            short[] samples = new short[4096];
            Stopwatch timer = Stopwatch.StartNew();
            do
            {
                await Task.Delay(5, Token);
                audio.Update(TimeSpan.Zero, false);
                mixer.Render(samples);
                if (samples.Any(sample => sample != 0))
                {
                    return;
                }
            }
            while (timer.Elapsed < TimeSpan.FromSeconds(10));
            Assert.Fail("Voice samples never reached the mixer.");
        }
    }

    private async Task<Ff9Content> Install(string source, Func<ModPreviewDocument, Task>? checkPreview = null)
    {
        string mods = Path.Combine(temporary.FullName, "Mods");
        string archive = source;
        if (Directory.Exists(source))
        {
            archive = Path.Combine(temporary.FullName, "speech.zip");
            ZipFile.CreateFromDirectory(source, archive, CompressionLevel.NoCompression, false);
        }
        const string xml = "<ModCatalog><Mod><Name>Speech</Name><InstallationPath>Speech</InstallationPath><Version>1.0</Version><DownloadFormat/><DownloadUrl>https://example.invalid/speech.zip</DownloadUrl></Mod></ModCatalog>";
        RemoteModEntry entry = Assert.Single(Ff9ModCatalog.Parse(Encoding.UTF8.GetBytes(xml), out _));
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(mods), mods, "FFIX/US/test", junctionSupported: false);
        ModPackageInstallPlan plan = await installer.InspectAsync(archive, entry, Token);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
        ModRuntime runtime = new(modsDirectory: mods, watch: false, edition: "FFIX", language: "US");
        try
        {
            Assert.True(runtime.PreparePending(true));
            Assert.True(runtime.CommitPending());
            if (checkPreview != null)
            {
                using ModLibraryService library = new(Path.Combine(temporary.FullName, "cache"), installer, runtime, "FFIX/US/test", false);
                await library.StopAsync();
                using ModPreviewDocument preview = await library.OpenPreviewAsync(null, Assert.Single(runtime.Catalog.Packages), Token);
                await checkPreview(preview);
            }
            return Ff9ModMount.Prepare(runtime.Catalog, runtime);
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        temporary.Delete(true);
    }
}
