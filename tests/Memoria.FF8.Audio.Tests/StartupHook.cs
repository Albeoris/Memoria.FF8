using System.Diagnostics;
using System.Globalization;

// The .NET host calls this global type for DOTNET_STARTUP_HOOKS before the test runner starts.
internal static class StartupHook
{
    internal const string ParentReceipt = "parent.pid";
    internal const string ChildReceipt = "child.pid";
    internal const string SpawnedChildReceipt = "spawned-child.pid";
    private const string DirectoryVariable = "MEMORIA_TEST_DECODER_DIRECTORY";
    private const string ChildVariable = "MEMORIA_TEST_DECODER_IS_CHILD";

    internal static ProcessStartInfo CreateStartInfo(string directory, bool child)
    {
        string host = Environment.ProcessPath ?? throw new InvalidOperationException("The decoder fixture host path is unavailable.");
        ProcessStartInfo start = new(host) { UseShellExecute = false, CreateNoWindow = true };
        string assembly = typeof(StartupHook).Assembly.Location;
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(assembly);
        }
        // If startup hooks are disabled, the test runner exits without spawning another fixture.
        start.ArgumentList.Add("--info");
        start.Environment["DOTNET_STARTUP_HOOKS"] = assembly;
        start.Environment[DirectoryVariable] = directory;
        start.Environment[ChildVariable] = child ? "1" : "0";
        return start;
    }

    public static void Initialize()
    {
        string? directory = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (directory is null)
        {
            return;
        }

        TimeSpan lifetime = TimeSpan.FromMinutes(1);
        if (Environment.GetEnvironmentVariable(ChildVariable) == "1")
        {
            PublishPid(directory, ChildReceipt, Environment.ProcessId);
            Thread.Sleep(lifetime);
        }
        else
        {
            PublishPid(directory, ParentReceipt, Environment.ProcessId);
            using Process child = Process.Start(CreateStartInfo(directory, child: true)) ?? throw new IOException("Could not start the decoder fixture child.");
            try
            {
                PublishPid(directory, SpawnedChildReceipt, child.Id);
                Console.OpenStandardOutput().WriteByte(1);
                Thread.Sleep(lifetime);
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                    child.WaitForExit();
                }
            }
        }

        Environment.Exit(1);
    }

    private static void PublishPid(string directory, string receipt, int pid)
    {
        string path = Path.Combine(directory, receipt);
        string pending = path + ".pending";
        File.WriteAllText(pending, pid.ToString(CultureInfo.InvariantCulture));
        File.Move(pending, path);
    }
}
