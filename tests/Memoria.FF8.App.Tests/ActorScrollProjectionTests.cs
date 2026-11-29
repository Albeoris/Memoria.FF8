using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ActorScrollProjectionTests
{
    [Fact]
    public void SharedProjectionUsesTheSelectedRetainedActorAndAProvedNonzeroCenter()
    {
        // Synthetic camera metadata isolates the native projection contract, not a played checkpoint.
        byte[] scriptIdentity = [5, 6];
        FieldCamera camera = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(90, -10, 3896), Vector2.Zero, 640);
        FieldInformation information = new(0, 200, Enumerable.Repeat(new FieldBounds(-512, 512, 512, -512), 8).ToArray(), [new FieldBounds(0, 224, 320, 0)], [], []);
        FieldModel model = new("synthetic", [], [], [], [], []);
        FieldAssets field = new(600, "synthetic-actor-camera", scriptIdentity, [], [], camera, new FieldWalkmesh([]), [model]) { Information = information, NativeExecutableHash = NativeFieldRuntimeProfile.FF8EnExecutableHash };
        NativeFieldInitializationProof initialization = new(1, NativeFieldRuntimeProfile.FF8EnExecutableHash, field.Id, Convert.ToHexString(SHA256.HashData(scriptIdentity)), 20, NativeFieldInitializationStage.Completed);
        JsonObject checkpoint = JsonSerializer.SerializeToNode(new SceneEventState())!.AsObject();
        checkpoint[nameof(SceneEventState.NativeFieldInitialization)] = JsonSerializer.SerializeToNode(initialization);
        checkpoint[nameof(SceneEventState.NativeFieldLoadVersion)] = 1;
        checkpoint[nameof(SceneEventState.NativeActorLayoutVersion)] = 1;
        checkpoint[nameof(SceneEventState.NativeActorObjectIds)] = new JsonArray(0, 1);
        checkpoint[nameof(SceneEventState.BackgroundScrollLayers)] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 8).ToDictionary(layer => layer, _ => new BackgroundScrollSettings(0, 0, 256, 256)));
        SceneEventState scene = checkpoint.Deserialize<SceneEventState>()!;
        ActorState leader = CreateActor(0, -45, -170);
        ActorState target = CreateActor(1, -80, 110);
        Assert.Equal(((short)1, (short)15), ActorBackgroundScrollCertificate.Resolve(field, scene, [leader, target], 1));
        Assert.Equal(((short)7, (short)-28), ActorBackgroundScrollCertificate.Resolve(field, scene, [leader, target], 0));
        Assert.Null(ActorBackgroundScrollCertificate.Resolve(field, scene, [leader, target], 255));
        Assert.Null(ActorBackgroundScrollCertificate.Resolve(field with { Information = null }, scene, [leader, target], 1));
        FieldAssets otherFieldId = field with { Id = 601 };
        Assert.Null(ActorBackgroundScrollCertificate.Resolve(otherFieldId, scene, [leader, target], 1));
        FieldNativeCameraResult endpoint = NormalCameraCertificate.ProjectActorCenter(field, scene, target);
        Assert.Equal(new FieldNativeCameraCenter(1, 15), endpoint.Center);
        Assert.True(endpoint.Supported);
        checkpoint[nameof(SceneEventState.ActorBackgroundScroll)] = JsonSerializer.SerializeToNode(new NativeActorBackgroundScroll(1, 1, 1, 1, 1, 1, 15, null, null));
        SceneEventState following = checkpoint.Deserialize<SceneEventState>()!;
        Assert.True(ActorBackgroundScrollCertificate.CanRestore(field, following, [leader, target]));
        Assert.Equal(new Vector2(-1, -15), ActorBackgroundScrollCertificate.Prepare(field, following)!.ActorOffset);
        checkpoint[nameof(SceneEventState.ActorBackgroundScroll)] = JsonSerializer.SerializeToNode(new NativeActorBackgroundScroll(1, 1, 1, 1, 0, null, null, null, null));
        SceneEventState pending = checkpoint.Deserialize<SceneEventState>()!;
        Assert.Throws<NotSupportedException>(() => ActorBackgroundScrollCertificate.Prepare(field, pending));
    }

    private static ActorState CreateActor(int objectId, float x, float y)
    {
        JsonObject actor = JsonSerializer.SerializeToNode(new ActorState(objectId, objectId))!.AsObject();
        actor[nameof(ActorState.ModelId)] = 0;
        actor[nameof(ActorState.X)] = x;
        actor[nameof(ActorState.Y)] = y;
        return actor.Deserialize<ActorState>()!;
    }
}
