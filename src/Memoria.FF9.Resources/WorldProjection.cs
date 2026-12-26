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
        // The selected player strips the Camera tree. The asset set links the matching bundle schema by hash.
        files.Open(Path.Combine(streaming, "p0data7.bin"));
        foreach (UnityObject camera in level.Objects.Values)
        {
            if (camera.ClassId != 20)
            {
                continue;
            }
            UnityField descriptor = files.ReadTree(level, camera);
            (UnityArchive source, UnityObject owner) = files.Resolve(level, descriptor["m_GameObject"].Reference());
            if (source.ReadGameObject(owner).Name != "WorldCamera")
            {
                continue;
            }
            float near = descriptor["near clip plane"].Single();
            float far = descriptor["far clip plane"].Single();
            if (!(near > 0 && far > near && float.IsFinite(far)) || descriptor["orthographic"].Byte() != 0)
            {
                throw new InvalidDataException("Invalid world perspective camera.");
            }
            return new WorldProjection(near, far);
        }
        throw new InvalidDataException("Missing world perspective camera.");
    }
}
