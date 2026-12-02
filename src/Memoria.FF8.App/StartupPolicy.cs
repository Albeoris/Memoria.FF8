using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed record StartupPolicy(bool SkipPublisherMovie = false, bool SkipSquareLogo = false, bool SkipCreditsPause = false, bool SkipCreditsImages = false)
{
    public static StartupPolicy Default { get; } = new();

    public static StartupPolicy FromCatalog(ModCatalogSnapshot catalog)
    {
        if (!NativeGameplayRules.TryPrepare(catalog, out NativeGameplayRules rules, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        return new(rules.Startup.Contains(NativeStartupRule.SkipPublisherMovie), rules.Startup.Contains(NativeStartupRule.SkipSquareLogo), rules.Startup.Contains(NativeStartupRule.SkipCreditsPause), rules.Startup.Contains(NativeStartupRule.SkipCreditsImages));
    }
}
