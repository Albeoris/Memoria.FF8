using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Albeoris.Games.FF8.KernelBin;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeGuardianForceAbilityIdentityMapTests
{
    [Fact]
    public void NormalizesDistinctDrawAndTreatmentReferencesWithoutReinterpretingCanonicalSaves()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        byte[] installedKernel = assets.ReadResource(new ResourceKey("main/kernel.bin"));
        byte[] installedInitial = assets.ReadResource(new ResourceKey("main/init.out"));
        var encoding = NativeTextEncoding.Create("en");
        KernelData foreign = KernelData.ReadFromArray(installedKernel, encoding);
        while (foreign.JunctionAbilities.Count < 26)
        {
            foreign.JunctionAbilities.Add(new() { Name = "Fixture ability", AbilityPoints = 2 });
        }
        byte[] selected = foreign.WriteToArray(encoding);
        int guardians = BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(12));
        for (int guardian = 0; guardian < 16; guardian++)
        {
            for (int slot = 0; slot < 21; slot++)
            {
                int position = guardians + guardian * 132 + 30 + slot * 4;
                if (selected[position] is >= 20 and < 116)
                {
                    selected[position] += 6;
                }
                else if (selected[position] >= 116)
                {
                    selected[position] = 0;
                }
            }
        }
        selected[guardians + 28] = 0;
        selected[guardians + 30] = 22;
        byte[] initial = installedInitial.ToArray();
        initial[17] |= 1;
        initial.AsSpan(20, 16).Clear();
        initial[20 + 28 / 8] |= 1 << (28 % 8);
        initial[20 + 34 / 8] |= 1 << (34 % 8);
        initial[64] = 22;
        initial.AsSpan(68 + 20, 16).Clear();
        initial[68 + 64] = byte.MaxValue;
        initial[1088 + 80] = 28;
        initial[1088 + 81] = 34;
        byte[] items = new byte[256 * 4];
        items[57 * 4] = items[62 * 4] = 17;
        items[57 * 4 + 1] = items[62 * 4 + 1] = 5;
        items[57 * 4 + 2] = 22;
        items[62 * 4 + 2] = 28;
        NativeGuardianForceAbilityIdentity[] rules = [.. Enumerable.Range(1, 115).Select(id => new NativeGuardianForceAbilityIdentity(id >= 20 ? id + 6 : id, id)), new(20, 130, "fixture/inert-first"), new(21, 131, "fixture/inert-second"), new(22, 128, "fixture/inert-ability"), new(23, 132, "fixture/inert-last")];
        NativeGuardianForceAbilityIdentityMap map = new(1, Digest(selected), Digest(initial), rules, Enumerable.Range(2, 14).ToArray(), Digest(items));
        NormalizedGuardianForceAbilityResources normalized = map.Normalize(selected, initial, installedKernel, installedInitial);
        NativeCharacterVitals stock = NativeCharacterInitialization.Read(normalized.Initialization, normalized.Kernel, normalized.AbilityResource);
        Assert.True(stock.GuardianForces[0].HasLearnedAbility(22));
        Assert.True(stock.GuardianForces[0].HasLearnedAbility(28));
        Assert.Equal((byte)6, stock.MenuDefinitions.CommandForAbility(22));
        Assert.Equal((byte)25, stock.MenuDefinitions.CommandForAbility(28));
        Assert.Equal(0x00001C16u, stock.Records[0].Junction.Commands);
        Assert.Equal((byte)128, stock.GuardianForces[0].Learning);
        Assert.False(stock.GuardianForces[0].HasLearnedAbility(128));
        Assert.Equal("fixture/inert-ability", stock.MenuDefinitions.FindExtension(128)!.Id);
        byte[] teachingItems = map.NormalizeTeachingItems(items);
        Assert.Equal((byte)128, teachingItems[57 * 4 + 2]);
        Assert.Equal((byte)22, teachingItems[62 * 4 + 2]);
        Assert.Equal((byte)22, items[57 * 4 + 2]);
        Assert.Equal((byte)28, items[62 * 4 + 2]);

        NativeCharacterVitals recipients = stock.DeepCopy();
        const int target = 1;
        NativeGuardianForceVital recipient = recipients.GuardianForces[target];
        recipients.GuardianForces[target] = recipient with { Flags = (byte)(recipient.Flags | 1) };
        NativeEconomy economy = NativeEconomyInitialization.Read(normalized.Initialization);
        economy.Items[0] = new(57, 1);
        economy.Items[1] = new(62, 1);
        NativeFieldItem scroll = new(teachingItems[57 * 4], teachingItems[57 * 4 + 1], teachingItems[57 * 4 + 2], teachingItems[57 * 4 + 3]);
        NativeFieldItem kit = new(teachingItems[62 * 4], teachingItems[62 * 4 + 1], teachingItems[62 * 4 + 2], teachingItems[62 * 4 + 3]);
        (NativeCharacterVitals scrolled, NativeEconomy afterScroll, bool scrollUsed) = scroll.Use(recipients, economy, 57, 16 + target);
        Assert.True(scrollUsed);
        Assert.True(scrolled.GuardianForces[target].HasLearnedAbility(128));
        Assert.False(scrolled.GuardianForces[target].HasLearnedAbility(22));
        (NativeCharacterVitals drawn, _, bool kitUsed) = kit.Use(scrolled, afterScroll, 62, 16 + target);
        Assert.True(kitUsed);
        Assert.True(drawn.GuardianForces[target].HasLearnedAbility(22));

        NativeCharacterVitals learned = stock.AwardGuardianForceAbilityPoints(0, 2);
        Assert.True(learned.GuardianForces[0].HasLearnedAbility(128));
        GameplaySaveCharacters save = GameplaySaveCharacters.Capture(learned);
        NativeCharacterVitals restored = save.Restore(stock);
        Assert.True(restored.GuardianForces[0].HasLearnedAbility(128));
        NativeCharacterVitals stockRestored = save.Restore(assets.ReadNewGameCharacterVitals());
        Assert.False(stockRestored.GuardianForces[0].HasLearnedAbility(128));

        NativeTutorialCatalog tutorial = NativeTutorialCatalog.Read(assets.ReadNativeMemory(), assets.ReadResource(new ResourceKey("menu/mngrphd.bin")), assets.ReadResource(new ResourceKey("menu/mngrp.bin")), normalized.Initialization, normalized.Kernel, "en", normalized.AbilityResource);
        NativeCharacterVitals copied = tutorial.CreateIsolatedParty(0);
        NativeTutorialCatalog originalTutorial = assets.ReadNativeTutorialCatalog();
        int tutorialGuardian = Array.FindIndex(originalTutorial.CreateIsolatedParty(0).GuardianForces, gf => gf.HasLearnedAbility(22));
        Assert.InRange(tutorialGuardian, 0, 15);
        Assert.True(copied.GuardianForces[tutorialGuardian].HasLearnedAbility(128));
        Assert.False(copied.GuardianForces[tutorialGuardian].HasLearnedAbility(22));
        Assert.Equal("fixture/inert-ability", copied.MenuDefinitions.FindExtension(128)!.Id);
        Assert.DoesNotContain(copied.MenuDefinitions.CanonicalInitializationGuardianForces, id => id == tutorialGuardian);
        Assert.NotEqual(originalTutorial.ResourceHash, tutorial.ResourceHash);
        Assert.False(stock.GuardianForces[0].HasLearnedAbility(128));
    }

    [Fact]
    public void ProfileTransferComparesBehaviorAndPreservesOnlyUnchangedProgress()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        byte[] kernel = assets.ReadResource(new ResourceKey("main/kernel.bin"));
        byte[] initial = assets.ReadResource(new ResourceKey("main/init.out"));
        int guardian = BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(12));
        kernel.AsSpan(guardian + 28, 21 * 4).Clear();
        int[] abilities = [57, 22, 28];
        for (int slot = 0; slot < abilities.Length; slot++)
        {
            kernel[guardian + 29 + slot * 4] = byte.MaxValue;
            kernel[guardian + 30 + slot * 4] = (byte)abilities[slot];
        }
        initial[17] |= 1;
        initial.AsSpan(20, 16).Clear();
        initial[20 + 22 / 8] = 1 << (22 % 8);
        initial[64] = 28;
        int command = BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(4 + 12 * 4));
        kernel[command + 2 * 8 + 4] = 1;
        NativeCharacterVitals stock = NativeCharacterInitialization.Read(initial, kernel);
        byte[] modKernel = kernel.ToArray();
        modKernel[command + 2 * 8 + 4] = 5;
        NativeCharacterVitals modded = NativeCharacterInitialization.Read(initial, modKernel);
        modded = modded with
        {
            MenuDefinitions = modded.MenuDefinitions with { RemovedAbilities = [] }
        };
        NativeCharacterVitals progressed = stock.DeepCopy();
        NativeGuardianForceVital gf = progressed.GuardianForces[0];
        progressed.GuardianForces[0] = gf with
        {
            Experience = 3456,
            LearnedBank = gf.LearnedBank.Add(22).Add(57),
            AbilityProgress = gf.AbilityProgress.SetItem(0, 9).SetItem(1, 1).SetItem(2, 11),
            ForgottenAbilities = 4,
            Learning = 22
        };
        NativeCharacterVital leader = progressed.Records[0];
        progressed.Records[0] = leader with { Junction = leader.Junction with { GuardianForces = 1, Commands = 22, Abilities = 57 } };
        GameplaySaveCharacters save = GameplaySaveCharacters.Capture(progressed);
        Assert.True(save.Restore(stock).GuardianForces[0].HasLearnedAbility(22));
        byte[] otherCommand = kernel.ToArray();
        int battleCommand = BinaryPrimitives.ReadInt32LittleEndian(kernel.AsSpan(4));
        otherCommand[battleCommand + 25 * 8 + 5] ^= 1;
        GameplaySaveGuardianForceIdentity changedCommand = GameplaySaveCharacters.Capture(NativeCharacterInitialization.Read(initial, otherCommand)).GuardianForceIdentity!;
        Assert.NotEqual(save.GuardianForceIdentity!.DefinitionFingerprints![28], changedCommand.DefinitionFingerprints![28]);
        Assert.Equal(save.GuardianForceIdentity.DefinitionFingerprints[57], changedCommand.DefinitionFingerprints[57]);

        NativeCharacterVitals switched = save.Restore(modded);
        NativeGuardianForceVital continued = switched.GuardianForces[0];
        Assert.True(stock.GuardianForces[0].HasLearnedAbility(22));
        Assert.True(modded.GuardianForces[0].HasLearnedAbility(22));
        Assert.Equal(3456u, continued.Experience);
        Assert.True(continued.HasLearnedAbility(57));
        Assert.Equal((byte)9, continued.AbilityProgress[0]);
        Assert.False(continued.HasLearnedAbility(22));
        Assert.Equal((byte)0, continued.AbilityProgress[1]);
        Assert.Equal((byte)0, continued.Learning);
        Assert.Equal((byte)11, continued.AbilityProgress[2]);
        Assert.Equal(4u, continued.ForgottenAbilities & 4);
        Assert.Equal(0u, switched.Records[0].Junction.Commands);
        Assert.Equal(57u, switched.Records[0].Junction.Abilities);
        Assert.Throws<NotSupportedException>(() => (save with { GuardianForceIdentity = null }).Restore(modded));
        GameplaySaveCharacters oldPortable = save with
        {
            GuardianForceIdentity = null,
            GuardianForces = save.GuardianForces.Select(row => row with { AbilityBindings = default }).ToArray()
        };
        Assert.Throws<NotSupportedException>(() => oldPortable.Restore(modded));
        NativeCharacterVitals oldUnderStock = oldPortable.Restore(stock);
        Assert.True(oldUnderStock.GuardianForces[0].HasLearnedAbility(22));
        Assert.True(oldUnderStock.GuardianForces[0].HasLearnedAbility(57));
        NativeCharacterVitals reSaved = GameplaySaveCharacters.Capture(oldUnderStock).Restore(modded);
        Assert.True(reSaved.GuardianForces[0].HasLearnedAbility(57));
        Assert.False(reSaved.GuardianForces[0].HasLearnedAbility(22));

        GameplaySaveCharacters switchedSnapshot = GameplaySaveCharacters.Capture(switched);
        NativeCharacterVitals reopened = switchedSnapshot.Restore(modded);
        Assert.False(reopened.GuardianForces[0].HasLearnedAbility(22));
        Assert.Equal((byte)0, reopened.GuardianForces[0].Learning);

        NativeCharacterVitals modProgressed = modded.DeepCopy();
        modProgressed.GuardianForces[0] = progressed.GuardianForces[0] with { AbilityProgress = progressed.GuardianForces[0].AbilityProgress.SetItem(1, 5) };
        modProgressed.Records[0] = progressed.Records[0];
        GameplaySaveCharacters modSnapshot = GameplaySaveCharacters.Capture(modProgressed);
        Assert.True(modSnapshot.Restore(modded).GuardianForces[0].HasLearnedAbility(22));
        NativeCharacterVitals returned = modSnapshot.Restore(stock);
        Assert.True(returned.GuardianForces[0].HasLearnedAbility(57));
        Assert.False(returned.GuardianForces[0].HasLearnedAbility(22));
        Assert.Equal((byte)0, returned.GuardianForces[0].AbilityProgress[1]);
    }

    [Fact]
    public void ForeignNewGameTranslatesEveryGuardianLearnedBankAndLearningTarget()
    {
        using GameAssets installed = new(TestResources.GameDirectory);
        byte[] sourceKernel = File.ReadAllBytes(TestResources.FixturePath("gf-identity-source-kernel"));
        byte[] sourceInitial = File.ReadAllBytes(TestResources.FixturePath("gf-identity-source-init"));
        NativeGuardianForceAbilityIdentityMap map = ReadMap("gf-identity-map");
        NativeCharacterVitals started = ReadSelectedNewGame(installed, sourceKernel, sourceInitial, map);
        Dictionary<int, int> identities = map.Rules.ToDictionary(rule => rule.SourceId, rule => rule.CanonicalId);
        identities.Add(0, 0);
        identities.Add(byte.MaxValue, byte.MaxValue);
        Assert.Empty(started.MenuDefinitions.CanonicalInitializationGuardianForces);
        for (int id = 0; id < 16; id++)
        {
            ReadOnlySpan<byte> row = sourceInitial.AsSpan(68 * id, 68);
            NativeGuardianForceLearnedBank expected = new(0, 0);
            for (int source = 0; source < 128; source++)
            {
                if ((row[20 + source / 8] & (1 << (source % 8))) != 0)
                {
                    expected = expected.Add(identities[source]);
                }
            }
            Assert.Equal(expected, started.GuardianForces[id].LearnedBank);
            Assert.Equal((byte)identities[row[64]], started.GuardianForces[id].Learning);
        }

        const int eden = 15;
        Assert.Equal(131, identities[23]);
        Assert.Equal("cronos/empty-junction-23", started.MenuDefinitions.FindExtension(131)!.Id);
        Assert.True(started.GuardianForces[eden].HasLearnedAbility(131));
        Assert.Equal(23, identities[29]);
        Assert.Equal((byte)4, started.MenuDefinitions.CommandForAbility(23));
        Assert.False(started.GuardianForces[eden].HasLearnedAbility(23));
        Assert.Equal((byte)167, started.GuardianForces[eden].Learning);
        Assert.Equal("cronos/empty-stat-96", started.MenuDefinitions.FindExtension(185)!.Id);
        Assert.True(started.GuardianForces[11].HasLearnedAbility(185));
        Assert.False(started.GuardianForces[11].HasLearnedAbility(96));
    }

    [Fact]
    public void ForeignGuardianSaveTransfersOldProfileProgressAndKeepsCurrentProfileProgress()
    {
        using GameAssets installed = new(TestResources.GameDirectory);
        byte[] sourceKernel = File.ReadAllBytes(TestResources.FixturePath("gf-identity-source-kernel"));
        byte[] sourceInitial = File.ReadAllBytes(TestResources.FixturePath("gf-identity-source-init"));
        NativeCharacterVitals previous = ReadSelectedNewGame(installed, sourceKernel, sourceInitial, ReadMap("gf-identity-previous-map"));
        NativeCharacterVitals selected = ReadSelectedNewGame(installed, sourceKernel, sourceInitial, ReadMap("gf-identity-map"));
        const int doomtrain = 11;
        const int eden = 15;
        NativeCharacterVitals progressed = previous.AcquireGuardianForce(doomtrain).AcquireGuardianForce(eden);
        NativeGuardianForceAbility learning = progressed.GuardianForceAbilities(eden).First(ability => !ability.Learned && ability.RequiredPoints > 1 && ability.Ability != progressed.GuardianForces[eden].Learning);
        progressed = progressed.SelectGuardianForceLearning(eden, learning.Ability).AwardGuardianForceAbilityPoints(eden, 1);
        GameplaySaveCharacters oldSave = GameplaySaveCharacters.Capture(progressed);
        Assert.True(oldSave.GuardianForces[eden].LearnedBank.Has(23));
        Assert.False(oldSave.GuardianForces[eden].LearnedBank.Has(131));
        Assert.True(oldSave.GuardianForces[doomtrain].LearnedBank.Has(96));

        NativeCharacterVitals transferred = oldSave.Restore(selected);
        NativeGuardianForceVital carriedEden = transferred.GuardianForces[eden];
        NativeGuardianForceVital carriedDoomtrain = transferred.GuardianForces[doomtrain];
        Assert.True(carriedEden.HasLearnedAbility(23));
        Assert.False(carriedEden.HasLearnedAbility(131));
        Assert.Equal((byte)learning.Ability, carriedEden.Learning);
        Assert.Equal(1, Assert.Single(carriedEden.Progression!.Abilities, ability => ability.Ability == learning.Ability).EarnedPoints);
        Assert.True(carriedDoomtrain.HasLearnedAbility(96));
        Assert.True(carriedDoomtrain.HasLearnedAbility(185));

        GameplaySaveCharacters currentSave = GameplaySaveCharacters.Capture(transferred);
        NativeCharacterVitals restored = currentSave.Restore(selected);
        foreach (int id in new[] { doomtrain, eden })
        {
            GameplaySaveGuardianForce saved = currentSave.GuardianForces[id];
            NativeGuardianForceVital gf = restored.GuardianForces[id];
            Assert.Equal(saved.LearnedBank, gf.LearnedBank);
            Assert.Equal(saved.Learning, gf.Learning);
            Assert.Equal(saved.AbilityProgress.ToArray(), gf.AbilityProgress.ToArray());
            Assert.Equal(saved.ForgottenAbilities, gf.ForgottenAbilities);
        }
    }

    private static NativeGuardianForceAbilityIdentityMap ReadMap(string fixture)
    {
        return JsonSerializer.Deserialize<NativeGuardianForceAbilityIdentityMap>(File.ReadAllBytes(TestResources.FixturePath(fixture)), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("The GF identity fixture must be a JSON object.");
    }

    private static NativeCharacterVitals ReadSelectedNewGame(GameAssets installed, byte[] sourceKernel, byte[] sourceInitial, NativeGuardianForceAbilityIdentityMap map)
    {
        ResourceKey init = new("main/init.out");
        ResourceKey kernel = new("main/kernel.bin");
        NormalizedGuardianForceAbilityResources normalized = map.Normalize(sourceKernel, sourceInitial, installed.ReadResource(kernel), installed.ReadResource(init));
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        ResourceService resources = new(source);
        resources.Prepare(null, encodedResources: [new(init, "out", 1, "fixture", normalized.Initialization), new(kernel, "bin", 1, "fixture", normalized.Kernel), new(NativeGuardianForceAbilityResource.Key, "json", 1, "fixture", JsonSerializer.SerializeToUtf8Bytes(normalized.AbilityResource))]).Commit();
        using GameAssets assets = new(TestResources.GameDirectory, resources: resources);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        return session.State.CharacterVitals!;
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
