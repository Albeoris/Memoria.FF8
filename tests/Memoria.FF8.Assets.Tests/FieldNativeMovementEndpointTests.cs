using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldNativeMovementEndpointTests
{
    [Fact]
    public void FullInteriorProbeRetainsItsPathWithoutAllocatingACycleSet()
    {
        FieldWalkmesh mesh = Square();
        FieldNativeGroundProbe first = FieldNativeMovementProbe.Probe(mesh, 0, 100 * 4096, 100 * 4096, 0, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 1000; index++)
        {
            FieldNativeMovementProbe.Probe(mesh, 0, 100 * 4096, 100 * 4096, 0, 0);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated <= 200_000, $"Interior path reports allocated {allocated} bytes.");
        Assert.Equal([0], first.TraversedTriangles);
        Assert.Equal(40, first.NativeHeight);
    }

    [Theory]
    [InlineData(500, 500, 0, false, 0)]
    [InlineData(960, 960, 96, false, 0)]
    [InlineData(949, 500, 64, false, 0)]
    [InlineData(949, 500, 64, false, 1)]
    [InlineData(949, 500, 64, true, 0)]
    public void EndpointMatchesTheFullOrderedEvaluator(int x, int y, byte direction, bool scripted, byte retry)
    {
        FieldWalkmesh mesh = Square();
        FieldNativeMovementRequest request = new(0, x * 4096, y * 4096, 40 * 4096, direction, 2696, 40, true, scripted, retry, true);
        FieldNativeMovementResult full = FieldNativeMovementProbe.Resolve(mesh, request);
        var endpoint = FieldNativeMovementProbe.ResolveEndpoint(mesh, request);
        Assert.Equal((full.Status, full.FixedX, full.FixedY, full.FixedZ, full.Triangle, full.Direction, full.EarlyRetryState, full.RetryCount, full.UnsupportedReason), (endpoint.Status, endpoint.FixedX, endpoint.FixedY, endpoint.FixedZ, endpoint.Triangle, endpoint.Direction, endpoint.EarlyRetryState, endpoint.RetryCount, endpoint.UnsupportedReason));
        bool straightInterior = full.Status == FieldNativeMovementStatus.Accepted && full.Proposals.Count == 1 && full.Triangle == request.Triangle && full.CenterProbe!.TraversedTriangles.Count == 1 && full.Proposals[0].FanProbes.All(probe => probe.Triangle == request.Triangle && probe.TraversedTriangles.Count == 1);
        Assert.Equal(straightInterior, endpoint.StraightInterior);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EndpointEvaluatesEveryOrderedCollisionBeforeRejectingAnOrdinaryStep(int contactFan)
    {
        FieldWalkmesh mesh = Square();
        FieldNativeMovementRequest request = new(0, 500 * 4096, 500 * 4096, 40 * 4096, 64, 2696, 40, true, false, 0, true);
        List<(int X, int Y, int Height)> fullQueries = [];
        List<(int X, int Y, int Height)> endpointQueries = [];
        FieldNativeMovementResult full = FieldNativeMovementProbe.Resolve(mesh, request, hasActorCollision: probe =>
        {
            fullQueries.Add((probe.FixedX, probe.FixedY, probe.NativeHeight!.Value));
            return fullQueries.Count - 1 == contactFan;
        });
        var endpoint = FieldNativeMovementProbe.ResolveEndpoint(mesh, request, hasActorCollision: probe =>
        {
            endpointQueries.Add((probe.FixedX, probe.FixedY, probe.NativeHeight));
            return endpointQueries.Count - 1 == contactFan;
        });
        Assert.Equal(fullQueries, endpointQueries);
        Assert.Equal(3, endpointQueries.Count);
        Assert.Equal(FieldNativeMovementStatus.Blocked, endpoint.Status);
        Assert.Equal((full.FixedX, full.FixedY, full.FixedZ, full.Triangle, full.Direction), (endpoint.FixedX, endpoint.FixedY, endpoint.FixedZ, endpoint.Triangle, endpoint.Direction));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(40)]
    public void CycleChecksPreserveTheExactPathAcrossTheSmallWorkspaceBoundary(int count)
    {
        WalkmeshTriangle[] triangles = Enumerable.Range(0, count).Select(index => new WalkmeshTriangle(new Vector3(0, 0, 40), new Vector3(0, 100, 40), new Vector3(100, 0, 40), (short)((index + 1) % count), (short)((index + 1) % count), (short)((index + 1) % count))).ToArray();
        FieldWalkmesh mesh = new(triangles);
        FieldNativeGroundProbe full = FieldNativeMovementProbe.Probe(mesh, 0, 1000 * 4096, 1000 * 4096, 0, 0);
        Assert.False(full.Supported);
        Assert.Contains("cycle", full.UnsupportedReason!);
        Assert.Equal(Enumerable.Range(0, count), full.TraversedTriangles);
        FieldNativeMovementRequest request = new(0, 1000 * 4096, 1000 * 4096, 40 * 4096, 0, 2696, 0, true, false, 0, true);
        var endpoint = FieldNativeMovementProbe.ResolveEndpoint(mesh, request);
        Assert.Equal(FieldNativeMovementStatus.Unsupported, endpoint.Status);
        Assert.Equal(full.UnsupportedReason, endpoint.UnsupportedReason);
    }

    [Fact]
    public void EndpointStorageIsLocalWhileFullReportsRemainRetainedAndReentrant()
    {
        FieldWalkmesh mesh = Square();
        FieldNativeMovementRequest request = new(0, 500 * 4096, 500 * 4096, 40 * 4096, 64, 2696, 40, true, false, 0, true);
        FieldNativeMovementResult retained = FieldNativeMovementProbe.Resolve(mesh, request);
        string before = JsonSerializer.Serialize(retained);
        int contacts = 0;
        FieldNativeMovementProbe.Resolve(mesh, request, hasActorCollision: _ =>
        {
            contacts++;
            Assert.Equal(FieldNativeMovementStatus.Accepted, FieldNativeMovementProbe.ResolveEndpoint(mesh, request).Status);
            return false;
        });
        Assert.Equal(3, contacts);
        Parallel.For(0, 32, _ => Assert.Equal(FieldNativeMovementStatus.Accepted, FieldNativeMovementProbe.ResolveEndpoint(mesh, request).Status));
        Assert.Equal(before, JsonSerializer.Serialize(retained));
        FieldNativeMovementProbe.ResolveEndpoint(mesh, request);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 1000; index++)
        {
            FieldNativeMovementProbe.ResolveEndpoint(mesh, request);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
    }

    private static FieldWalkmesh Square()
    {
        return new([
            new(new Vector3(0, 0, 40), new Vector3(0, 1000, 40), new Vector3(1000, 0, 40), -1, 1, -1),
            new(new Vector3(1000, 1000, 40), new Vector3(1000, 0, 40), new Vector3(0, 1000, 40), -1, 0, -1)
        ]);
    }
}
