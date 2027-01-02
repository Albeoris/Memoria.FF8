using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayMovementEndpointProviderTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(0, 20, 48, true, false)]
    [InlineData(0, -20, -48, true, false)]
    [InlineData(20, 0, 48, false, true)]
    [InlineData(0, 0, 47, true, true)]
    [InlineData(0, 0, 48, false, false)]
    public void DoorPredictionUsesTheProposedFloorWhileGatewaysKeepTheApproachHeight(int fromHeight, int toHeight, int lineHeight, bool crossesDoor, bool crossesGateway)
    {
        EventEngine engine = Create();
        Vector3 start = new(0, -20, lineHeight);
        Vector3 end = new(0, 20, lineHeight);
        typeof(ActorState).GetProperty(nameof(ActorState.LineStart))!.SetValue(engine.Actors[0], start);
        typeof(ActorState).GetProperty(nameof(ActorState.LineEnd))!.SetValue(engine.Actors[0], end);
        engine.InfGateways = [new(start, end, new FieldTransition(101, 0, 0, 0, 0))];
        FieldFixedPosition from = new(-2 * 4096, 0, fromHeight * 4096);
        FieldFixedPosition to = new(2 * 4096, 0, toHeight * 4096);

        Assert.Equal(crossesDoor, engine.CrossesAutoPlayDoor(from, to, 0));
        Assert.Equal(crossesGateway ? 0 : -1, engine.ProbeInfMovementGateway(from, to));
    }

    [Fact]
    public void ExistingFullProviderAlsoServesEndpointQueriesWithoutACompanion()
    {
        EventEngine engine = Create();
        int calls = 0;
        engine.ResolveNativePlayerMovement = query =>
        {
            calls++;
            return Full(query, 77);
        };
        var endpoint = engine.CreateAutoPlayRouteEndpointProbe()(new(0, 0, 0), 0, Vector2.UnitX);
        Assert.Equal(77, endpoint.FixedX);
        Assert.Equal(1, calls);
        Assert.Null(engine.ResolveNativePlayerMovementEndpoint);
    }

    [Fact]
    public void ReplacingFullProviderInvalidatesTheCompanionEvenForAnExistingSearch()
    {
        EventEngine engine = Create();
        int compactCalls = 0;
        engine.SetNativePlayerMovementProviders(query => Full(query, 11), query =>
        {
            compactCalls++;
            return new(22, query.FixedY, query.FixedZ, query.Triangle, query.Direction, true);
        });
        var search = engine.CreateAutoPlayRouteEndpointProbe();
        Assert.Equal(22, search(new(0, 0, 0), 0, Vector2.UnitX).FixedX);
        engine.ResolveNativePlayerMovement = query => Full(query, 33);
        Assert.Null(engine.ResolveNativePlayerMovementEndpoint);
        Assert.Equal(33, search(new(0, 0, 0), 0, Vector2.UnitX).FixedX);
        Assert.Equal(1, compactCalls);
    }

    [Fact]
    public void BoundEndpointQueriesDoNotDiscardFullDiagnosticRequests()
    {
        EventEngine engine = Create();
        int fullCalls = 0;
        int endpointCalls = 0;
        Func<NativePlayerMovementQuery, NativePlayerMovementResult?> full = query =>
        {
            fullCalls++;
            return Full(query, 11);
        };
        engine.SetNativePlayerMovementProviders(full, query =>
        {
            endpointCalls++;
            return new(22, query.FixedY, query.FixedZ, query.Triangle, query.Direction, true);
        });
        engine.CreateAutoPlayRouteEndpointProbe()(new(0, 0, 0), 0, Vector2.UnitX);
        Assert.Equal(0, fullCalls);
        NativePlayerMovementResult diagnostic = engine.CreateAutoPlayRouteProbe()(new(0, 0, 0), 0, Vector2.UnitX);
        Assert.Equal(11, diagnostic.FixedX);
        Assert.Single(diagnostic.Proposals);
        Assert.Equal(3, Assert.Single(diagnostic.ProposalGroundProbes!).Count);
        Assert.Equal(1, fullCalls);
        Assert.Equal(1, endpointCalls);
    }

    [Fact]
    public void UnsupportedCompanionIsNotReplacedByAnotherMovementDecision()
    {
        EventEngine engine = Create();
        engine.SetNativePlayerMovementProviders(query => throw new InvalidOperationException("The selected endpoint provider is authoritative."), _ => null);
        Assert.Throws<NotSupportedException>(() => engine.CreateAutoPlayRouteEndpointProbe()(new(0, 0, 0), 0, Vector2.UnitX));
    }

    private static NativePlayerMovementResult Full(NativePlayerMovementQuery query, int fixedX)
    {
        NativePlayerGroundProbe[] probes = [new(fixedX, query.FixedY, query.FixedZ >> 12), new(fixedX, query.FixedY, query.FixedZ >> 12), new(fixedX, query.FixedY, query.FixedZ >> 12)];
        return new(fixedX, query.FixedY, query.FixedZ, query.Triangle, query.Direction, [new(fixedX, query.FixedY, query.Direction)], [probes]);
    }

    private static EventEngine Create()
    {
        GameSession cold = GameSession.CreateColdProcess();
        NativeInputConfiguration input = new(NativeInputConfiguration.OriginalInitHash, 0x00020001, Enumerable.Range(1, 12).Select(value => (byte)value).ToImmutableArray());
        GameSession session = new(cold.State with { Scene = SceneKind.Field, FieldId = 100, InputConfiguration = input, FieldButtonInput = new NativeFieldButtonInput(3, 0, 0, 0, 100, 0, 0, 0, 0) });
        EventEngine engine = new(session) { CanUseNativePlayerMovement = _ => true };
        byte[] script = new byte[22];
        script[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(6), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(14), (int)Jsm.Opcode.LBL << 24);
        BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(18), (int)Jsm.Opcode.RET);
        engine.LoadField(100, script, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
        engine.Scene.NativeActorObjectIds.Clear();
        engine.Scene.NativeActorObjectIds.Add(0);
        engine.Scene.FieldPartyNativeActorIds.Clear();
        engine.Scene.FieldPartyNativeActorIds.AddRange([0, 255, 255]);
        typeof(SceneEventState).GetProperty(nameof(SceneEventState.NativeActorLayoutVersion))!.SetValue(engine.Scene, 1);
        typeof(SceneEventState).GetProperty(nameof(SceneEventState.NativePlayerEarlyRetryState))!.SetValue(engine.Scene, (byte)0);
        return engine;
    }
}
