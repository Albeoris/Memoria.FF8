using System.Globalization;
using Memoria.Launcher;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// The .NET host calls this global type for DOTNET_STARTUP_HOOKS.
internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_TEST_UPDATE_SIGNALS") is string signals)
        {
            RunUpdateProbe(signals);
        }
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

    private static void RunUpdateProbe(string signals)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_TEST_UPDATE_PARENT") is string destination)
        {
            using FileStream held = new(Path.Combine(destination, PackageManifest.LauncherPath), FileMode.Open, FileAccess.Read, FileShare.Read);
            using Mutex mutex = new(true, UpdateInstaller.MutexName(destination), out bool acquired);
            if (!acquired)
            {
                throw new IOException("The old launcher fixture could not acquire its installation mutex.");
            }
            File.WriteAllText(Path.Combine(signals, "parent-ready"), "");
            WaitForSignal("release-mutex");
            mutex.ReleaseMutex();
            File.WriteAllText(Path.Combine(signals, "mutex-released"), "");
            WaitForSignal("exit-parent");
            Environment.Exit(0);
        }
        string[] command = Environment.GetCommandLineArgs();
        if (command is [_, UpdateBootstrapWorkspace.FinishCommand, string workspace, "--resume-update"])
        {
            string root = MacBundleUpdate.NormalizeRoot(AppContext.BaseDirectory);
            string? error = UpdateBootstrapWorkspace.ReadCompletion(root, workspace);
            if (error is not null)
            {
                throw new IOException(error);
            }
            _ = UpdateResume.Read(root);
            string receipt = Path.Combine(signals, "restarted");
            File.WriteAllText(receipt + ".tmp", PackageManifest.Read(root).BuildId);
            File.Move(receipt + ".tmp", receipt);
            Environment.Exit(0);
        }

        void WaitForSignal(string name)
        {
            if (!SpinWait.SpinUntil(() => File.Exists(Path.Combine(signals, name)), TimeSpan.FromSeconds(60)))
            {
                throw new TimeoutException("Timed out waiting for " + name);
            }
        }
    }
}
