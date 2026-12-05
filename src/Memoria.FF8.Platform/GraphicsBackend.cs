using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Platform;

[JsonConverter(typeof(JsonStringEnumConverter<GraphicsBackend>))]
public enum GraphicsBackend
{
    Auto = 0,
    Direct3D12 = 2,
    Vulkan = 3
}

public static class GraphicsBackendSelection
{
    public static GraphicsBackend Parse(string value)
    {
        if (!Enum.TryParse(value, true, out GraphicsBackend backend) || !Enum.IsDefined(backend))
        {
            throw new ArgumentException("Graphics backend must be Auto, Direct3D12 or Vulkan.", nameof(value));
        }
        return backend;
    }

    public static GraphicsBackend Resolve(GraphicsBackend? commandLine, GraphicsBackend? saved) => commandLine ?? saved ?? GraphicsBackend.Auto;

    public static IReadOnlyList<GraphicsBackend> Available(HostPlatform platform)
    {
        return Available(platform, HasDirect3D12Runtime(platform));
    }

    internal static IReadOnlyList<GraphicsBackend> Available(HostPlatform platform, bool direct3D12Runtime)
    {
        if (platform != HostPlatform.Windows)
        {
            return [GraphicsBackend.Vulkan];
        }
        return direct3D12Runtime ? [GraphicsBackend.Auto, GraphicsBackend.Direct3D12, GraphicsBackend.Vulkan] : [GraphicsBackend.Auto, GraphicsBackend.Vulkan];
    }

    public static string? UnavailableReason(GraphicsBackend backend, HostPlatform platform)
    {
        return UnavailableReason(backend, platform, HasDirect3D12Runtime(platform));
    }

    private static string? UnavailableReason(GraphicsBackend backend, HostPlatform platform, bool direct3D12Runtime)
    {
        if (!Enum.IsDefined(backend))
        {
            return "Unknown graphics backend. Try Auto.";
        }
        if (backend == GraphicsBackend.Direct3D12)
        {
            if (platform != HostPlatform.Windows)
            {
                return "Direct3D12 requires Windows. Try Auto to use Vulkan on this platform.";
            }
            if (!direct3D12Runtime)
            {
                return "Direct3D12 requires the Windows Direct3D 12 and DXGI 1.6 APIs. Try Auto to use Vulkan.";
            }
        }
        return null;
    }

    public static IReadOnlyList<GraphicsBackend> InitializationOrder(GraphicsBackend requested, HostPlatform platform)
    {
        return InitializationOrder(requested, platform, HasDirect3D12Runtime(platform));
    }

    internal static IReadOnlyList<GraphicsBackend> InitializationOrder(GraphicsBackend requested, HostPlatform platform, bool direct3D12Runtime)
    {
        if (UnavailableReason(requested, platform, direct3D12Runtime) is string reason)
        {
            throw new PlatformNotSupportedException(reason);
        }
        if (requested != GraphicsBackend.Auto)
        {
            return [requested];
        }
        return platform == HostPlatform.Windows && direct3D12Runtime ? [GraphicsBackend.Direct3D12, GraphicsBackend.Vulkan] : [GraphicsBackend.Vulkan];
    }

    private static readonly Lazy<bool> Direct3D12Runtime = new(() => OperatingSystem.IsWindows() && ProbeDirect3D12Runtime());

    public static bool HasDirect3D12Runtime(HostPlatform platform)
    {
        return platform == HostPlatform.Windows && Direct3D12Runtime.Value;
    }

    [SupportedOSPlatform("windows")]
    private static bool ProbeDirect3D12Runtime()
    {
        if (!NativeLibrary.TryLoad("d3d12.dll", typeof(GraphicsBackendSelection).Assembly, DllImportSearchPath.System32, out nint library))
        {
            return false;
        }
        try
        {
            if (!NativeLibrary.TryGetExport(library, "D3D12CreateDevice", out _))
            {
                return false;
            }

            // MonoGame enumerates adapters through IDXGIFactory6. Device and driver readiness are checked by the host.
            Guid factoryInterface = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
            if (CreateDXGIFactory2(0, in factoryInterface, out nint factory) < 0)
            {
                return false;
            }
            Marshal.Release(factory);
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateDXGIFactory2(uint flags, in Guid interfaceId, out nint factory);
}
