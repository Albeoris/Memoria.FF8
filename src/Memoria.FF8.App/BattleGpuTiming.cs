using Microsoft.Xna.Framework.Graphics;
#if !MEMORIA_NATIVE
using SharpDX;
using SharpDX.Direct3D11;
using Direct3DDevice = SharpDX.Direct3D11.Device;
#endif

namespace Memoria.FF8;

internal readonly record struct BattleGpuTimingSample(long Frame, double Milliseconds);

internal sealed class BattleGpuTiming : IDisposable
{
#if !MEMORIA_NATIVE
    private const int Capacity = 8;
    private readonly GraphicsDevice device;
    private readonly QuerySlot?[] slots = new QuerySlot?[Capacity];
    private Direct3DDevice? renderDevice;
    private DeviceContext? context;
    private int readIndex;
    private int pendingCount;
    private bool recording;
#endif

    internal BattleGpuTiming(GraphicsDevice device)
    {
#if MEMORIA_NATIVE
        Status = "unsupported";
#else
        this.device = device;
        Status = "unavailable";
        BindQueries();
        device.DeviceReset += OnDeviceReset;
#endif
    }

    internal string Status { get; private set; }
    internal long SkippedSamples { get; private set; }

    internal void Begin(long frame)
    {
#if !MEMORIA_NATIVE
        if (GetContext() is not { } activeContext)
        {
            return;
        }
        if (pendingCount == Capacity)
        {
            SkippedSamples++;
            return;
        }

        QuerySlot slot = slots[(readIndex + pendingCount) % Capacity]!;
        slot.Frame = frame;
        recording = true;
        try
        {
            activeContext.Begin(slot.Disjoint);
            activeContext.End(slot.Start);
        }
        catch (Exception exception) when (exception is SharpDXException or InvalidOperationException)
        {
            MakeUnavailable();
        }
#endif
    }

    internal void End()
    {
#if !MEMORIA_NATIVE
        if (!recording || GetContext() is not { } activeContext)
        {
            return;
        }

        QuerySlot slot = slots[(readIndex + pendingCount) % Capacity]!;
        try
        {
            activeContext.End(slot.Stop);
            activeContext.End(slot.Disjoint);
            pendingCount++;
            recording = false;
        }
        catch (Exception exception) when (exception is SharpDXException or InvalidOperationException)
        {
            MakeUnavailable();
        }
#endif
    }

    internal bool TryRead(out BattleGpuTimingSample sample)
    {
        sample = default;
#if !MEMORIA_NATIVE
        if (pendingCount == 0 || GetContext() is not { } activeContext)
        {
            return false;
        }

        try
        {
            // The oldest query bounds lookups even when the GPU is several frames behind.
            const AsynchronousFlags flags = AsynchronousFlags.DoNotFlush;
            while (pendingCount > 0)
            {
                QuerySlot slot = slots[readIndex]!;
                if (!activeContext.GetData(slot.Disjoint, flags, out QueryDataTimestampDisjoint disjoint)
                    || !activeContext.GetData(slot.Start, flags, out ulong start)
                    || !activeContext.GetData(slot.Stop, flags, out ulong stop))
                {
                    // SharpDX GetData also returns false for device errors.
                    if (renderDevice!.DeviceRemovedReason.Failure)
                    {
                        MakeUnavailable();
                    }
                    return false;
                }

                readIndex = (readIndex + 1) % Capacity;
                pendingCount--;
                if (disjoint.Disjoint || disjoint.Frequency <= 0 || stop < start)
                {
                    SkippedSamples++;
                    continue;
                }

                sample = new(slot.Frame, (stop - start) * 1000d / disjoint.Frequency);
                return true;
            }
        }
        catch (Exception exception) when (exception is SharpDXException or InvalidOperationException)
        {
            MakeUnavailable();
        }
#endif
        return false;
    }

    public void Dispose()
    {
#if !MEMORIA_NATIVE
        device.DeviceReset -= OnDeviceReset;
        ReleaseQueries();
#endif
    }

#if !MEMORIA_NATIVE
    private DeviceContext? GetContext()
    {
        if (context?.IsDisposed == true || renderDevice?.IsDisposed == true)
        {
            MakeUnavailable();
        }
        return context;
    }

    private void OnDeviceReset(object? sender, EventArgs args)
    {
        MakeUnavailable();
        BindQueries();
    }

    private void BindQueries()
    {
        try
        {
            if (device.Handle is not Direct3DDevice { IsDisposed: false } nativeDevice)
            {
                return;
            }

            for (int index = 0; index < slots.Length; index++)
            {
                slots[index] = new(nativeDevice);
            }

            // SharpDX caches this context on the MonoGame-owned device.
            context = nativeDevice.ImmediateContext;
            renderDevice = nativeDevice;
            Status = "available";
        }
        catch (Exception exception) when (exception is SharpDXException or InvalidOperationException)
        {
            MakeUnavailable();
        }
    }

    private void MakeUnavailable()
    {
        Status = "unavailable";
        ReleaseQueries();
    }

    private void ReleaseQueries()
    {
        SkippedSamples += pendingCount + (recording ? 1 : 0);
        recording = false;
        pendingCount = 0;
        readIndex = 0;
        context = null;
        renderDevice = null;
        for (int index = 0; index < slots.Length; index++)
        {
            slots[index]?.Dispose();
            slots[index] = null;
        }
    }

    private sealed class QuerySlot : IDisposable
    {
        internal QuerySlot(Direct3DDevice device)
        {
            try
            {
                Disjoint = new(device, new QueryDescription { Type = QueryType.TimestampDisjoint });
                Start = new(device, new QueryDescription { Type = QueryType.Timestamp });
                Stop = new(device, new QueryDescription { Type = QueryType.Timestamp });
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal Query Disjoint { get; }
        internal Query Start { get; }
        internal Query Stop { get; }
        internal long Frame { get; set; }

        public void Dispose()
        {
            Stop?.Dispose();
            Start?.Dispose();
            Disjoint?.Dispose();
        }
    }
#endif
}
