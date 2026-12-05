using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorCatalogTests
{
    [Fact]
    public void OpensTheSourceDocumentForEveryInstalledField()
    {
        string? install = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(install is not null && Directory.Exists(install), "Set MEMORIA_FF8_GAME_DIR to installed Classic FFVIII resources.");
        using IResourceSource source = GameDataSourceFactory.Open(install!, modelSourceDirectory: null, resourceLanguage: "en");
        Assert.SkipUnless(source.Descriptor.Edition == GameDataEdition.Classic, "The field editor requires Classic FFVIII resources.");
        using GameAssets assets = new(install!, resources: new ResourceService(source));
        IReadOnlyList<FieldCatalogEntry> catalog = assets.ReadEditableFieldCatalog(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEmpty(catalog);
        List<string> failures = [];
        foreach (FieldCatalogEntry field in catalog)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            try
            {
                EditorDocument document = new(new EditorField(assets, field.Id), null);
                Assert.Equal(field.Id, document.Field.Id);
                Assert.Equal(field.Name, document.Field.Name);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add($"{field.Id} {field.Name}: {exception.Message}");
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {catalog.Count} field documents did not open.\n{string.Join('\n', failures)}");
    }
}
