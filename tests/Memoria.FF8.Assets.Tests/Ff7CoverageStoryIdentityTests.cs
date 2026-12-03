using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7CoverageStoryIdentityTests
{
    [Fact]
    public void InstalledCensusKeepsPartyAndCostumeRolesAndExcludesSeparateProps()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Set MEMORIA_FF7_GAME_DIR for the original field actor identities.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.FieldArchive).Path);
        (string Field, int Prop, int Actor, int Story)[] locations = [("blackbgb", 2, 0, 0), ("mkt_ia", 10, 3, 2), ("junbin4", 9, 4, 6)];
        foreach (var (name, propIndex, actorIndex, story) in locations)
        {
            Ff7FieldResources field = Ff7FieldResources.Load(archive, name);
            PcFieldModelDescriptor prop = field.Models.Models[propIndex];
            PcFieldModelDescriptor actor = field.Models.Models[actorIndex];
            Assert.Equal(-1, CrossoverCharacterCatalog.IdentifyStoryCharacter(prop));
            Assert.Equal(-1, CrossoverCharacterCatalog.IdentifyCoverageStoryCharacter(name, propIndex, prop, field.Scripts.Data.Span));
            Assert.Equal(story, CrossoverCharacterCatalog.IdentifyCoverageStoryCharacter(name, actorIndex, actor, field.Scripts.Data.Span));
            byte[] unreviewedScripts = field.Scripts.Data.ToArray();
            unreviewedScripts[0] ^= 1;
            Assert.Equal(story, CrossoverCharacterCatalog.IdentifyCoverageStoryCharacter(name, propIndex, prop, unreviewedScripts));
        }

        Ff7FieldResources airship = Ff7FieldResources.Load(archive, "fship_12");
        (int Model, int Story)[] costumes = [(0, 0), (2, 2), (5, 5), (8, 1), (9, 8)];
        foreach (var (model, story) in costumes)
        {
            Assert.Equal(story, CrossoverCharacterCatalog.IdentifyCoverageStoryCharacter("fship_12", model, airship.Models.Models[model], airship.Scripts.Data.Span));
        }
    }
}
