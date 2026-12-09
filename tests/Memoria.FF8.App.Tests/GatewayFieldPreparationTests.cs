using System.Numerics;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GatewayFieldPreparationTests
{
    [Fact]
    public void PredictionUsesNearestEligibleGatewayInThreeDimensions()
    {
        InfGateway upper = Gateway(140, 25, 800);
        InfGateway lower = Gateway(141, 200, 0);
        InfGateway other = Gateway(142, 450, 0);
        InfGateway world = Gateway(1, -100, 0);
        InfGateway sameField = Gateway(139, -270, 0);
        InfGateway disabled = Gateway(143, 0, 0) with { Destination = new(143, 0, 0, 0xFFFF, 0) };
        InfGateway sentinel = Gateway(0x7FFF, 0, 0);
        InfGateway[] gateways = [upper, lower, other, world, sameField, disabled, sentinel];

        Assert.Equal(lower.Destination, GameWorld.SelectNearbyGateway(139, new Vector3(150, 0, 0), gateways));
        Assert.Equal(upper.Destination, GameWorld.SelectNearbyGateway(139, new Vector3(30, 0, 790), gateways));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-120, 0, 0), gateways));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-250, 0, 0), gateways));
        Assert.Null(GameWorld.SelectNearbyGateway(139, new Vector3(-3000, 0, 0), gateways));

        static InfGateway Gateway(int destination, float x, float z)
        {
            return new(new(x, -100, z), new(x, 100, z), new FieldTransition(destination, 0, 0, 0, 0));
        }
    }
}
