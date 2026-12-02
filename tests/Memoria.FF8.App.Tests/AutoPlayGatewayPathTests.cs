using System.Numerics;
using Memoria.FF8.Assets;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayGatewayPathTests
{
    [Theory]
    [InlineData(true, "1:gateway:2")]
    [InlineData(false, "1:gateway:0")]
    public void GatewaySearchUsesReachableNativeExitsAndFavorsTheNextPassage(bool bestAvailable, string expected)
    {
        Dictionary<int, IReadOnlyList<FieldGateway>> topology = new()
        {
            [1] = [Gateway(2, 0), Gateway(3, 0), Gateway(2, 90)],
            [2] = [Gateway(4, 0, 100)],
            [3] = [Gateway(1, 0)],
            [4] = []
        };
        Assert.Equal(expected, GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, id => bestAvailable || id != "1:gateway:2"));
        Assert.Null(GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, id => id == "1:gateway:1"));
    }

    [Fact]
    public void RepeatedObservedDiversionsCanPreferADifferentLandingForTheSameDestination()
    {
        Dictionary<int, IReadOnlyList<FieldGateway>> topology = new()
        {
            [1] = [Gateway(2, 0), Gateway(2, 90)],
            [2] = [Gateway(4, 0, 100)],
            [4] = []
        };
        Assert.Equal("1:gateway:1", GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, _ => true));
        Assert.Equal("1:gateway:0", GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, _ => true, (arrival, exit) => arrival.DestinationX == 90 && exit == "2:gateway:0"));
    }

    [Fact]
    public void SearchCanTakeAnAvailableLongerPathThroughAnAuthoredPassage()
    {
        Dictionary<int, IReadOnlyList<FieldGateway>> topology = new()
        {
            [1] = [Gateway(4, 0), Gateway(2, 0), Gateway(5, 0)],
            [2] = [],
            [3] = [Gateway(4, 0)],
            [4] = [],
            [5] = [Gateway(1, 0)]
        };
        bool Available(string id) => id != "1:gateway:0";
        Assert.Null(GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, Available));
        Assert.Equal("1:gateway:1", GameWorld.SelectAutoPlayGatewayToward(1, 4, topology, Available, scriptPassages: [(2, 3)]));
    }

    [Fact]
    public void ArmouryRecoveryIsDeferredUntilTheKeyAndRemainsCompletedAfterNativeReentry()
    {
        Assert.Equal(CastleArmoryPreparation.None, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.None, 568, 585, hasKey: false, needsPreparation: true));
        Assert.Equal(CastleArmoryPreparation.None, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.None, 593, 595, hasKey: true, needsPreparation: false));
        Assert.Equal(CastleArmoryPreparation.ReturningToBridge, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.None, 593, 595, hasKey: true, needsPreparation: true));
        Assert.Equal(CastleArmoryPreparation.ReturningToBridge, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.None, 568, 585, hasKey: true, needsPreparation: true));
        Assert.Equal(CastleArmoryPreparation.ReturningToBridge, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.ReturningToBridge, 569, 582, hasKey: true, needsPreparation: true));
        Assert.Equal(CastleArmoryPreparation.Completed, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.ReturningToBridge, 569, 596, hasKey: true, needsPreparation: true));
        Assert.Equal(CastleArmoryPreparation.Completed, AutoPlayController.AdvanceArmoryPreparation(CastleArmoryPreparation.Completed, 560, 568, hasKey: true, needsPreparation: true));
    }

    [Fact]
    public void GuardedRemoteExitDoesNotMakeAnUnreachableShortcutLookCloser()
    {
        Dictionary<int, IReadOnlyList<FieldGateway>> topology = new()
        {
            [1] = [Gateway(2, 0), Gateway(3, 0)],
            [2] = [Gateway(5, 0)],
            [3] = [Gateway(4, 0)],
            [4] = [Gateway(5, 0)],
            [5] = []
        };
        Assert.Equal("1:gateway:0", GameWorld.SelectAutoPlayGatewayToward(1, 5, topology, _ => true));
        Assert.Equal("1:gateway:1", GameWorld.SelectAutoPlayGatewayToward(1, 5, topology, _ => true, routeAllows: (field, exit) => field != 2 || exit.DestinationField != 5));
    }

    private static FieldGateway Gateway(ushort field, short arrivalX, int exitX = 0)
    {
        return new(new Vector3(exitX, 0, 0), new Vector3(exitX, 0, 0), arrivalX, 0, 0, field, 0, 0, 0);
    }
}
