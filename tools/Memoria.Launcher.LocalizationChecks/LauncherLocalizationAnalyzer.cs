using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Memoria.Launcher.LocalizationChecks;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LauncherLocalizationAnalyzer : DiagnosticAnalyzer
{
    private const string EnglishCatalog = "LauncherStrings.resx";

    private static readonly DiagnosticDescriptor InvalidCatalog = new("MEMLOC001", "Incomplete launcher localization", "{0}", "Localization", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor MissingKey = new("MEMLOC002", "Missing launcher string", "Launcher string '{0}' is missing from " + EnglishCatalog, "Localization", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor UnverifiableKey = new("MEMLOC003", "Unverifiable launcher string", "Use a constant launcher string key or select between constant keys", "Localization", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(InvalidCatalog, MissingKey, UnverifiableKey);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            INamedTypeSymbol? ui = start.Compilation.GetTypeByMetadataName("Memoria.Launcher.Ui");
            if (ui is null)
            {
                return;
            }

            Dictionary<string, HashSet<string>> catalogs = new(StringComparer.Ordinal);
            List<Diagnostic> errors = new();
            foreach (AdditionalText file in start.Options.AdditionalFiles.Where(file => Path.GetFileName(file.Path).StartsWith("LauncherStrings", StringComparison.Ordinal)))
            {
                catalogs.Add(Path.GetFileName(file.Path), ReadCatalog(file, errors, start.CancellationToken));
            }

            if (catalogs.TryGetValue(EnglishCatalog, out HashSet<string>? english))
            {
                foreach (KeyValuePair<string, HashSet<string>> catalog in catalogs)
                {
                    foreach (string key in english.Except(catalog.Value).OrderBy(key => key, StringComparer.Ordinal))
                    {
                        Report(errors, $"{catalog.Key} is missing the translation for '{key}'.");
                    }
                    foreach (string key in catalog.Value.Except(english).OrderBy(key => key, StringComparer.Ordinal))
                    {
                        Report(errors, $"{catalog.Key} contains '{key}', which is missing from {EnglishCatalog}.");
                    }
                }

                start.RegisterOperationAction(operation =>
                {
                    IInvocationOperation invocation = (IInvocationOperation)operation.Operation;
                    IMethodSymbol method = invocation.TargetMethod;
                    bool launcherLookup = method.Name == "Get" && SymbolEqualityComparer.Default.Equals(method.ContainingType, ui) && !SymbolEqualityComparer.Default.Equals(operation.ContainingSymbol.ContainingType, ui);
                    // This shared source supplies FFmpeg message keys through Ui.GetMediaMessage.
                    bool mediaLookup = method.Name == "Message" && method.ContainingType.ToDisplayString() == "Memoria.FF8.MediaToolsInstallation";
                    if (!launcherLookup && !mediaLookup)
                    {
                        return;
                    }

                    foreach (IArgumentOperation argument in invocation.Arguments)
                    {
                        if (argument.Parameter?.Name == "key")
                        {
                            CheckKey(argument.Value, mediaLookup ? "Core." : "", english, operation);
                        }
                    }
                }, OperationKind.Invocation);
            }
            else
            {
                Report(errors, $"Missing launcher catalog {EnglishCatalog}.");
            }

            start.RegisterCompilationEndAction(end =>
            {
                foreach (Diagnostic error in errors)
                {
                    end.ReportDiagnostic(error);
                }
            });
        });
    }

    private static HashSet<string> ReadCatalog(AdditionalText file, List<Diagnostic> errors, CancellationToken cancellationToken)
    {
        string name = Path.GetFileName(file.Path);
        HashSet<string> keys = new(StringComparer.Ordinal);
        string? text = file.GetText(cancellationToken)?.ToString();
        if (text is null)
        {
            Report(errors, $"Cannot read launcher catalog {name}.");
            return keys;
        }

        try
        {
            foreach (XElement entry in XDocument.Parse(text).Root!.Elements("data"))
            {
                string? key = (string?)entry.Attribute("name");
                if (key is null || key.Length == 0)
                {
                    Report(errors, $"{name} contains an unnamed launcher string.");
                }
                else if (!keys.Add(key))
                {
                    Report(errors, $"{name} contains a duplicate launcher string '{key}'.");
                }
                else if (string.IsNullOrWhiteSpace((string?)entry.Element("value")))
                {
                    Report(errors, $"{name} has an empty translation for '{key}'.");
                }
            }
        }
        catch (XmlException exception)
        {
            Report(errors, $"Cannot read launcher catalog {name}. {exception.Message}");
        }
        return keys;
    }

    private static void CheckKey(IOperation value, string prefix, HashSet<string> english, OperationAnalysisContext context)
    {
        if (value.ConstantValue is { HasValue: true, Value: string key })
        {
            if (!english.Contains(prefix + key))
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingKey, value.Syntax.GetLocation(), prefix + key));
            }
        }
        else if (value is IConditionalOperation { WhenFalse: not null } conditional)
        {
            CheckKey(conditional.WhenTrue, prefix, english, context);
            CheckKey(conditional.WhenFalse, prefix, english, context);
        }
        else
        {
            context.ReportDiagnostic(Diagnostic.Create(UnverifiableKey, value.Syntax.GetLocation()));
        }
    }

    private static void Report(List<Diagnostic> errors, string message)
    {
        errors.Add(Diagnostic.Create(InvalidCatalog, Location.None, message));
    }
}
