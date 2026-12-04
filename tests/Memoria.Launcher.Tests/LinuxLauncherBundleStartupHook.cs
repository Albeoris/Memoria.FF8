using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// The .NET host calls this global type for DOTNET_STARTUP_HOOKS.
internal static class StartupHook
{
    public static void Initialize()
    {
        string? receipt = Environment.GetEnvironmentVariable("MEMORIA_TEST_LAUNCHER_STARTUP_RECEIPT");
        if (receipt is null)
        {
            return;
        }

        Diagnostic diagnostic = CSharpSyntaxTree.ParseText("class { }").GetDiagnostics().First();
        if (diagnostic.GetMessage(CultureInfo.GetCultureInfo("fr")) == diagnostic.GetMessage(CultureInfo.InvariantCulture))
        {
            throw new InvalidDataException("The update helper could not load bundled Roslyn translations.");
        }
        File.WriteAllText(receipt, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    }
}
