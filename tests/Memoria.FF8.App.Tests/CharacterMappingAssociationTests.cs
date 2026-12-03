using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class CharacterMappingAssociationTests
{
    [Fact]
    public void EverySelectablePairRetainsOnlyUnrelatedAssociations()
    {
        CharacterAppearanceMapping[] original = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion)];
        for (int story = 0; story < 9; story++)
        {
            for (int appearance = 0; appearance < 11; appearance++)
            {
                CharacterAppearanceMapping[] assigned = CharacterMappingAssociations.Assign(original, story, appearance);
                Assert.Contains(assigned, mapping => mapping.StoryCharacter == story && mapping.AppearanceCharacter == appearance);
                if (story != 0 && appearance != 0)
                {
                    Assert.Same(original[0], assigned.Single(mapping => mapping.StoryCharacter == 0));
                }
                else
                {
                    Assert.Single(assigned);
                }
                Assert.Equal(Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion, original[0].RigProfile);
                Assert.Equal(assigned.Length, assigned.Select(mapping => mapping.StoryCharacter).Distinct().Count());
                Assert.Equal(assigned.Length, assigned.Select(mapping => mapping.AppearanceCharacter).Distinct().Count());
            }
        }
    }

    [Fact]
    public void AlternateBarretIdleKeepsItsOwnCalibrationAfterAFieldChange()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources platform = Ff7FieldResources.Load(installation, "md1stin");
        PcFieldModelDescriptor standard = platform.Models.Models[1];
        PcFieldModelDescriptor alternate = Ff7FieldResources.Load(installation, "ujunon1").Models.Models.Single(model => Path.GetFileName(model.Hrc).Equals("acgd.hrc", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(standard.Animations[0], alternate.Animations[0]);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources model = Ff7FieldModelResources.Load(archive, standard with { Animations = [standard.Animations[0]] });
        Ff7FieldModelResources alternateModel = Ff7FieldModelResources.Load(archive, alternate with { Animations = [alternate.Animations[0]] });
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 1, (int)CharacterId.Seifer);
        IFf7ActorAppearance warm = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(mappings, installation, assets));
        IFf7ActorAppearance cold = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(mappings, installation, assets));
        Ff7ActorVisual actor = new(2, 1, 0, 0, 0, 0, 0, 0) { PartyCharacter = 1 };

        Assert.True(warm.TrySampleVertices(actor, standard, model, out _));
        Assert.True(warm.TrySampleVertices(actor, alternate, alternateModel, out var reached));
        Assert.True(cold.TrySampleVertices(actor, alternate, alternateModel, out var direct));
        Assert.Equal(direct.Count, reached.Count);
        for (int vertex = 0; vertex < direct.Count; vertex++)
        {
            Assert.InRange(Vector3.Distance(reached[vertex], direct[vertex]), 0, 0.001f);
        }
    }

    [Fact]
    public void SavedLagunaAssociationRendersLagunasFieldModelForBarret()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        const int barret = 1;
        const int laguna = (int)CharacterId.Laguna;
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = "opaque-fixture",
            Mappings = CharacterMappingAssociations.Assign([], barret, laguna)
        };
        using MemoryStream bytes = new();
        CombinedSessionCodec.Write(bytes, saved);
        bytes.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(bytes);
        Ff7CharacterDisplayIdentity identity = new Ff7CharacterPresentationIdentity(restored.Mappings).Resolve(barret, "Barret");
        Assert.Equal("Laguna", identity.Name);
        Assert.Equal(laguna, identity.PortraitCharacter);

        using GameAssets assets = new(ff8!);
        var entry = assets.GetFieldModelSource("gfelone2", 0);
        Assert.Equal("field/main_chr/d043.mch", entry.ModelLibraryResource);
        FieldModel lagunaModel = assets.LoadFieldModelSource(entry);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[1];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        IFf7ActorAppearance appearance = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(restored.Mappings, installation, assets));
        Ff7ActorVisual actor = new(2, 1, 0, 0, 0, 0, 3, 24 * 16) { PartyCharacter = barret, LastAnimationFrame = 39 };
        Assert.True(appearance.TrySampleVertices(actor, descriptor, original, out var vertices));
        Assert.Equal(lagunaModel.Vertices.Count, vertices.Count);
    }

    [Fact]
    public void OccupiedAppearanceMovesToNewStoryWithoutSwappingPreviousAppearance()
    {
        CharacterAppearanceMapping[] first = CharacterMappingAssociations.Assign([], 0, 3);
        CharacterAppearanceMapping[] second = CharacterMappingAssociations.Assign(first, 1, 4);
        CharacterAppearanceMapping[] third = CharacterMappingAssociations.Assign(second, 2, 5);

        CharacterAppearanceMapping[] assigned = CharacterMappingAssociations.Assign(third, 1, 3);

        Assert.Equal(new[] { 1, 2 }, assigned.Select(mapping => mapping.StoryCharacter));
        Assert.Equal(new[] { 3, 5 }, assigned.Select(mapping => mapping.AppearanceCharacter));
        Assert.Same(third[2], assigned[1]);
        Assert.Equal(new[] { 3, 4, 5 }, third.Select(mapping => mapping.AppearanceCharacter));
    }

    [Fact]
    public void OldSharedAppearancesRemainValidAndNormalizeToLastRecordedOwner()
    {
        CharacterAppearanceMapping[] original =
        [
            new(SessionGame.Ff7, 2, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion),
            new(SessionGame.Ff7, 1, SessionGame.Ff8, 3, Ff7ModelAppearance.GeneralFieldProfileVersion),
            new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion)
        ];

        CharacterMappingAssociations.Validate(original);
        CharacterAppearanceMapping[] normalized = CharacterMappingAssociations.Normalize(original);

        Assert.Equal(new[] { 0, 1 }, normalized.Select(mapping => mapping.StoryCharacter));
        Assert.Same(original[2], normalized[0]);
        Assert.Same(original[1], normalized[1]);
        Assert.Equal(3, original.Length);
        Assert.Equal(normalized, CharacterMappingAssociations.Normalize(normalized));
    }

    [Fact]
    public void AssignmentAlsoNormalizesUnrelatedOldSharedAppearances()
    {
        CharacterAppearanceMapping[] original =
        [
            new(SessionGame.Ff7, 0, SessionGame.Ff8, 3, Ff7ModelAppearance.GeneralFieldProfileVersion),
            new(SessionGame.Ff7, 1, SessionGame.Ff8, 3, Ff7ModelAppearance.GeneralFieldProfileVersion)
        ];

        CharacterAppearanceMapping[] assigned = CharacterMappingAssociations.Assign(original, 2, 4);

        Assert.Equal(new[] { 1, 2 }, assigned.Select(mapping => mapping.StoryCharacter));
        Assert.Equal(new[] { 3, 4 }, assigned.Select(mapping => mapping.AppearanceCharacter));
    }

    [Fact]
    public void UnknownAndReversedProfilesRemainExplicitlyUnsupported()
    {
        Assert.Throws<NotSupportedException>(() => CharacterMappingAssociations.Validate([new(SessionGame.Ff8, 0, SessionGame.Ff7, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)]));
        Assert.Throws<NotSupportedException>(() => CharacterMappingAssociations.Validate([new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, "unknown")]));
        var mapping = new CharacterAppearanceMapping(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion);
        Assert.Throws<NotSupportedException>(() => CharacterMappingAssociations.Validate([mapping, mapping]));
    }
}
