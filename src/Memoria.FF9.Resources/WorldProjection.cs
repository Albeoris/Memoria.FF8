using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct WorldProjection(float Near, float Far);

public sealed partial class Ff9Resources
{
    private WorldProjection ReadWorldProjection()
    {
        using UnityAssetSet files = new();
        UnityArchive main = files.Open(Path.Combine(data, "mainData"));
        UnityObject settings = main.Objects.Values.Single(o => o.ClassId == 141);
        // The first scene is in mainData. The numbered files begin with the next scene.
        int index = files.ReadTree(main, settings)["scenes"].Elements().Select((scene, i) => (Name: Path.GetFileName(scene.String()), Level: i - 1)).Single(entry => entry.Name == "WorldMap.unity").Level;
        UnityArchive level = files.Open(Path.Combine(data, $"level{index}"));
        foreach (UnityObject camera in level.Objects.Values)
        {
            if (camera.ClassId != 20)
            {
                continue;
            }
            UnityCamera descriptor = level.ReadCamera(camera);
            (UnityArchive source, UnityObject owner) = files.Resolve(level, descriptor.Owner);
            if (source.ReadGameObject(owner).Name != "WorldCamera")
            {
                continue;
            }
            float near = descriptor.Near;
            float far = descriptor.Far;
            if (!(near > 0 && far > near) || descriptor.Orthographic)
            {
                throw new InvalidDataException("Invalid world perspective camera.");
            }
            return new WorldProjection(near, far);
        }
        throw new InvalidDataException("Missing world perspective camera.");
    }
}
