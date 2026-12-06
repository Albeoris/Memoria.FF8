#:property PublishAot=false
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

// Load the installed launcher from the previous release, without locking its
// executable when the installer replaces it.
string root = Path.GetFullPath(args[0]);
string archive = Path.GetFullPath(args[1]);
string rid = args[2];
string build = args[4];
string stagingDirectory = args[6];
string format = args[7];
bool mac = rid.StartsWith("osx-", StringComparison.Ordinal);
string resources = mac ? Path.Combine(root, "Contents", "Resources") : root;
string data = Path.Combine(resources, "Data");
Assembly LoadFile(string path)
{
    using MemoryStream image = new(File.ReadAllBytes(path));
    return AssemblyLoadContext.Default.LoadFromStream(image);
}
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    foreach (string directory in new[] { data, resources })
    {
        string path = Path.Combine(directory, name.Name + ".dll");
        if (File.Exists(path))
        {
            return LoadFile(path);
        }
    }
    return null;
};
Assembly platform = LoadFile(Path.Combine(data, "Memoria.FF8.Platform.dll"));
Assembly launcher;
if (mac)
{
    launcher = LoadFile(Path.Combine(resources, "Memoria.Launcher.dll"));
}
else
{
    string executable = Path.Combine(root, OperatingSystem.IsWindows() ? "Memoria.Launcher.exe" : "Memoria.Launcher");
    Assembly sdk = Assembly.LoadFrom(args[3]);
    object?[] locate = [executable, 0L];
    if (sdk.GetType("Microsoft.NET.HostModel.Bundle.Bundler", true)!.GetMethod("IsBundle")!.Invoke(null, locate) is not true)
    {
        throw new InvalidDataException("Expected the released single-file launcher.");
    }
    using Stream file = File.OpenRead(executable);
    file.Position = (long)locate[1]!;
    using BinaryReader reader = new(file);
    if (reader.ReadUInt32() != 6 || reader.ReadUInt32() != 0)
    {
        throw new InvalidDataException("Unexpected bundle format for the released launcher.");
    }
    int count = reader.ReadInt32();
    reader.ReadString();
    file.Seek(5 * sizeof(long), SeekOrigin.Current); // deps/runtimeconfig locations and flags
    launcher = ReadBundledLauncher(reader, count);
}

Type channelType = launcher.GetType("Memoria.Launcher.UpdateChannel", true)!;
object stable = Enum.Parse(channelType, "Release");
if (format == "Modern")
{
    Type releaseType = launcher.GetType("Memoria.Launcher.UpdateRelease", true)!;
    using Stream bytes = File.OpenRead(archive);
    string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
    object release = Activator.CreateInstance(releaseType, stable, "v1.0.0", "Transition", DateTimeOffset.UtcNow, 0L, bytes.Length, digest, build)!;
    string updater = args[5];
    releaseType.GetProperty("UpdaterEntry")!.SetValue(release, updater);
    Type bootstrap = launcher.GetType("Memoria.Launcher.UpdateBootstrapZip", true)!;
    string executable = (string)Call(bootstrap, "Extract", archive, stagingDirectory, release, CancellationToken.None)!;
    if (Path.GetRelativePath(stagingDirectory, executable).Replace('\\', '/') != updater)
    {
        throw new InvalidDataException("The bridge selected an unexpected updater from the modern package.");
    }
    return;
}

Type manifest = platform.GetType("Memoria.Launcher.PackageManifest", true)!;
Type installer = launcher.GetType("Memoria.Launcher.UpdateInstaller", true)!;
Type layout = launcher.GetType("Memoria.Launcher.MacBundleUpdate", true)!;
Type clientType = launcher.GetType("Memoria.Launcher.ReleaseClient", true)!;
using HttpClient transport = new(new BridgeReleaseHandler(archive, build, args[5]));
object client = Activator.CreateInstance(clientType, transport, rid)!;
Task lookup = (Task)clientType.GetMethod("GetAsync")!.Invoke(client, [stable, CancellationToken.None])!;
await lookup;
object selected = lookup.GetType().GetProperty("Result")!.GetValue(lookup) ?? throw new InvalidDataException("The released client found no bridge.");
Type metadata = selected.GetType();
if ((string?)metadata.GetProperty("Tag")!.GetValue(selected) != "v0.10.3" || (string?)metadata.GetProperty("BuildId")!.GetValue(selected) != build)
{
    throw new InvalidDataException("The released client did not select the bridge and its expected build.");
}
string download = Path.Combine(stagingDirectory, "download-" + Path.GetFileName(archive));
try
{
    Task transfer = (Task)clientType.GetMethod("DownloadAsync")!.Invoke(client, [selected, download, null, CancellationToken.None])!;
    await transfer;
    string stage = (string)Call(layout, "StagingPath", root)!;
    Call(manifest, "Extract", download, stage, rid);
    object incoming = Call(manifest, "Read", stage)!;
    Call(installer, "CreateJournal", root, incoming);
    Call(installer, "Apply", root, null);
}
finally
{
    File.Delete(download);
}
Console.WriteLine($"The released {rid} client selected, downloaded, verified and installed the bridge.");

static object? Call(Type type, string method, params object?[] arguments)
{
    MethodInfo target = type.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMethodException(type.FullName, method);
    return target.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null);
}

static Assembly ReadBundledLauncher(BinaryReader reader, int count)
{
    for (int i = 0; i < count; i++)
    {
        long offset = reader.ReadInt64();
        int size = checked((int)reader.ReadInt64());
        int compressed = checked((int)reader.ReadInt64());
        reader.ReadByte();
        if (reader.ReadString() != "Memoria.Launcher.dll")
        {
            continue;
        }
        reader.BaseStream.Position = offset;
        byte[] image = new byte[size];
        if (compressed > 0)
        {
            using DeflateStream decompressor = new(reader.BaseStream, CompressionMode.Decompress, true);
            decompressor.ReadExactly(image);
        }
        else
        {
            reader.BaseStream.ReadExactly(image);
        }
        using MemoryStream assembly = new(image);
        return AssemblyLoadContext.Default.LoadFromStream(assembly);
    }
    throw new InvalidDataException("The released executable contains no launcher assembly.");
}

// Only GitHub's HTTP transport is substituted. Asset naming, selection, hash
// verification and installation all execute in the released client.
sealed class BridgeReleaseHandler(string archive, string build, string labelPrefix) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        const string api = "https://api.github.com/repos/Albeoris/Memoria.FF8/releases/";
        HttpContent content;
        if (request.RequestUri?.AbsoluteUri == api + "latest")
        {
            using Stream bytes = File.OpenRead(archive);
            var asset = new { name = Path.GetFileName(archive), state = "uploaded", id = 42, size = bytes.Length, digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)), label = labelPrefix + build, updated_at = DateTimeOffset.UtcNow };
            content = JsonContent.Create(new { tag_name = "v0.10.3", draft = false, assets = new[] { asset } });
        }
        else if (request.RequestUri?.AbsoluteUri == api + "assets/42")
        {
            content = new StreamContent(File.OpenRead(archive));
        }
        else
        {
            throw new InvalidDataException($"Unexpected request from the released client: {request.RequestUri}");
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request });
    }
}
