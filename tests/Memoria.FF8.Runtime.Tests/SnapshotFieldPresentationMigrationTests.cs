using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime.Tests;

public sealed class SnapshotFieldPresentationMigrationTests
{
    [Theory]
    [InlineData(244, 204380)]
    [InlineData(820, 205532)]
    public void HistoricalFirstCallbackRetainsTheOriginalTimerCallsAndRestoresIdlePresentation(int frame, long totalTimerCalls)
    {
        JsonObject scene = ClassicScene();
        JsonObject vm = new()
        {
            ["Frame"] = frame,
            ["DefaultsStarted"] = true,
            ["PreparedMovie"] = -1,
            ["CurrentMoviePlayback"] = new JsonObject { ["Completed"] = true, ["IsPlaying"] = false }
        };
        scene["FieldCallbackClock"] = new JsonObject { ["Version"] = 1, ["OrdinaryCallbacks"] = frame, ["MovieCallbacks"] = 0, ["TimerCalls"] = frame * 2 };
        scene["NormalBackgroundScrollCenter"] = new JsonObject { ["Version"] = 1, ["CameraIndex"] = 0, ["X"] = 0, ["Y"] = -32 };

        SnapshotFieldPresentationMigration.Apply(vm, scene);

        JsonNode clock = scene["FieldCallbackClock"]!;
        Assert.Equal(1, clock["InitializationTransactions"]!.GetValue<int>());
        Assert.Equal(frame - 1L, clock["OrdinaryCallbacks"]!.GetValue<long>());
        Assert.Equal(0, clock["MenuCallbacks"]!.GetValue<int>());
        Assert.Equal(0, clock["FieldLoaderCallbacks"]!.GetValue<int>());
        Assert.Equal(2L * (frame - 1), clock["TimerCalls"]!.GetValue<long>());
        long allocation = scene["NativeFieldInitialization"]!["TimerClockCallsAtAllocation"]!.GetValue<long>();
        Assert.Equal(totalTimerCalls, allocation + 2 * clock["OrdinaryCallbacks"]!.GetValue<long>());
        Assert.Equal(1, scene["NativeMovieMask"]!["Value"]!.GetValue<int>());
        Assert.Null(scene["NativeMovieMask"]!["Playback"]);
        Assert.Equal(-32L, scene["NativeLayerZeroScrollCurrent"]!["Y"]!.GetValue<long>());
        Assert.Equal(NativeFieldRuntimeProfile.FF8En.AllocatedLadderSpeed, scene["NativeLadderSpeed490E"]!.GetValue<byte>());
        Assert.Null(scene["DrawPointInteraction"]);
    }

    [Fact]
    public void ActiveMovieAndExplicitScrollKeepTheirIndependentAuthorities()
    {
        JsonObject scene = ClassicScene();
        scene["NativeLadderSpeed490E"] = 20;
        scene["ActorBackgroundScroll"] = new JsonObject { ["Layer"] = 0, ["X"] = 3, ["Y"] = 7 };
        scene["BackgroundScrollPositions"] = new JsonObject { ["0"] = new JsonObject { ["X"] = 9, ["Y"] = 11 } };
        scene["DrawPointEnabled"] = 1;
        scene["DrawPointReset"] = new JsonObject { ["SampledDisplayMask"] = 5 };
        scene["FieldCallbackClock"] = new JsonObject { ["Version"] = 1, ["OrdinaryCallbacks"] = 8, ["MovieCallbacks"] = 1, ["InitializationTransactions"] = 1 };
        JsonObject vm = new() { ["PreparedMovie"] = 2, ["MovieProgressExpected"] = true, ["Frame"] = 10, ["DefaultsStarted"] = true };

        SnapshotFieldPresentationMigration.Apply(vm, scene);

        Assert.Null(scene["NativeMovieMask"]);
        Assert.Equal(3L, scene["NativeLayerZeroScrollCurrent"]!["X"]!.GetValue<long>());
        Assert.Equal(7L, scene["NativeLayerZeroScrollCurrent"]!["Y"]!.GetValue<long>());
        Assert.Equal(20, scene["NativeLadderSpeed490E"]!.GetValue<int>());
        Assert.Equal(5, scene["NativeDrawPointDisplayMask"]!.GetValue<int>());
        Assert.Equal(8, scene["FieldCallbackClock"]!["OrdinaryCallbacks"]!.GetValue<int>());
        Assert.Equal(203892L, scene["NativeFieldInitialization"]!["TimerClockCallsAtAllocation"]!.GetValue<long>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IdleFadeAndMissingVibrationRecoverWithoutOverwritingRetainedFields(bool recognized)
    {
        JsonObject scene = ClassicScene();
        scene["FadeOpacity"] = 0;
        scene["MapFadeEnabled"] = true;
        scene["AdditiveColor"] = new JsonObject { ["X"] = recognized ? 0 : 1, ["Y"] = 0, ["Z"] = 0 };
        scene["SubtractiveColor"] = new JsonObject { ["X"] = 0, ["Y"] = 0, ["Z"] = 0 };
        string bankHash = recognized ? new string('A', 64) : "invalid";
        var receipt = new JsonObject { ["Version"] = 1, ["RawPattern"] = 25, ["PatternOffset"] = 0, ["ReturnDomain"] = "MissingPatternOrNoQueue", ["BackendStatus"] = "Muted", ["TableHash"] = bankHash, ["LoadEpoch"] = 95 };
        scene["VibrationRequest"] = receipt;
        JsonObject vm = new() { ["Scene"] = scene };
        JsonObject save = new() { ["EventState"] = vm };

        SnapshotFieldPresentationMigration.PrepareRoot(save, new());
        SnapshotFieldPresentationMigration.Apply(vm, scene);

        if (recognized)
        {
            Assert.Equal(0, save["FieldFade"]!["Physical"]!["Mode"]!.GetValue<int>());
            Assert.Equal(2, save["FieldFade"]!["SyncMode"]!.GetValue<int>());
            Assert.Equal(-1, save["VibrationProcess"]!["LastSetReturn"]!.GetValue<int>());
            Assert.Equal(-1, receipt["NativeReturn"]!.GetValue<int>());
            Assert.Equal(bankHash, receipt["BankSourceHash"]!.GetValue<string>());
            Assert.Equal(2, receipt["Version"]!.GetValue<int>());
            Assert.False(receipt.ContainsKey("ReturnDomain"));
        }
        else
        {
            Assert.False(save.ContainsKey("FieldFade"));
            Assert.False(save.ContainsKey("VibrationProcess"));
            Assert.Equal(1, receipt["Version"]!.GetValue<int>());
        }
        Assert.Equal(95, receipt["LoadEpoch"]!.GetValue<int>());
        Assert.Equal(25, receipt["RawPattern"]!.GetValue<int>());
    }

    private static JsonObject ClassicScene()
    {
        return new JsonObject
        {
            ["CameraIndex"] = 0,
            ["DrawPointEnabled"] = 0,
            ["NativeFieldInitialization"] = new JsonObject
            {
                ["Version"] = 1,
                ["ExecutableHash"] = NativeFieldRuntimeProfile.FF8EnExecutableHash,
                ["FieldClock"] = (int)NativeFieldRuntimeProfile.FF8En.FieldClock,
                ["TimerClockCallsAtAllocation"] = 203892L
            }
        };
    }
}
