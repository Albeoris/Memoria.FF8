using System.Buffers.Binary;
using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void CheckSceneComponent(UnityArchive file, UnityObject asset, UnityField tree)
    {
        UnityReference? owner = asset.ClassId switch
        {
            54 => file.ReadRigidbody(asset).Owner,
            64 => file.ReadMeshCollider(asset).Collider.Owner,
            65 => file.ReadBoxCollider(asset).Collider.Owner,
            81 => file.ReadAudioListener(asset).Owner,
            92 => file.ReadGuiLayer(asset).Owner,
            102 => file.ReadTextMesh(asset).Owner,
            124 => file.ReadFlareLayer(asset).Owner,
            132 => file.ReadGuiText(asset).Owner,
            136 => file.ReadCapsuleCollider(asset).Collider.Owner,
            222 => file.ReadCanvasRenderer(asset),
            223 => file.ReadCanvas(asset).Owner,
            _ => null
        };
        if (owner.HasValue)
        {
            Require(owner.Value == tree["m_GameObject"].Reference(), "scene component owner");
        }
        switch (asset.ClassId)
        {
            case 82:
                UnityAudioSource source = file.ReadAudioSource(asset);
                Require(source.Owner == tree["m_GameObject"].Reference() && source.Pitch == tree["m_Pitch"].Single(), "audio source flags and pitch");
                Require(source.Curves.Rolloff.Sample(0) == 1 && source.Curves.Spread.Sample(1) == 0, "source rolloff and spatial spread");
                break;
            case 109:
                UnityCgProgram program = file.ReadCgProgram(asset);
                Require(program.Name == tree["m_Name"].String() && program.Script.Length == 0 && program.PathName.Length == 0, "empty CG program");
                break;
            case 128:
                UnityFont font = file.ReadFont(asset);
                Require(font.Name == tree["m_Name"].String() && font.FontNames.SequenceEqual(tree["m_FontNames"].Elements().Select(entry => entry.String())), "font family list");
                break;
        }
    }

    private static void TestSceneRecords()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] camera = new byte[117];
            camera[12] = 1;
            BinaryPrimitives.WriteSingleLittleEndian(camera.AsSpan(52), -2);
            BinaryPrimitives.WriteSingleLittleEndian(camera.AsSpan(56), 500);
            camera[64] = 1;
            BinaryPrimitives.WriteSingleLittleEndian(camera.AsSpan(68), 123);
            BinaryPrimitives.WriteUInt32LittleEndian(camera.AsSpan(76), 0x80000004);
            camera[105] = 1;
            camera[116] = 1;
            UnityCamera view = Read(20, camera, (f, a) => f.ReadCamera(a));
            Require(view is { Enabled: true, Near: -2, Far: 500, Orthographic: true, OrthographicSize: 123, CullingMask: 0x80000004, Hdr: false, OcclusionCulling: true, StereoMirror: true }, "orthographic camera and flag alignment");
            Expect<InvalidDataException>(() => Read(20, camera[..^1], (f, a) => f.ReadCamera(a)));
            BinaryPrimitives.WriteSingleLittleEndian(camera.AsSpan(68), float.NaN);
            Expect<InvalidDataException>(() => Read(20, camera, (f, a) => f.ReadCamera(a)));

            using MemoryStream data = new();
            using BinaryWriter writer = new(data);
            writer.Write(0);
            writer.Write(1);
            for (int i = 0; i < 8; i++)
            {
                writer.Write(i);
            }
            for (int i = 0; i < 12; i++)
            {
                writer.Write((float)i);
            }
            writer.Write(0);
            writer.Write(1);
            writer.Write(new byte[16]);
            writer.Write(0);
            writer.Write(1);
            writer.Write(1);
            writer.Write(1f);
            writer.Write(2f);
            writer.Write(3f);
            writer.Write(0);
            writer.Write(1);
            for (int i = 0; i < 27; i++)
            {
                writer.Write(i / 2f);
            }
            byte[] bytes = data.ToArray();
            UnityLightProbes probes = Read(258, bytes, (f, a) => f.ReadLightProbes(a));
            Require(probes.Tetrahedra.Single().Neighbors.D == 7 && probes.Tetrahedra.Single().Row2.W == 11 && probes.Positions.Single() == new Vector3(1, 2, 3) && probes.BakedCoefficients.Single().Coefficients[26] == 13, "probe matrix and baked channels");
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), int.MaxValue);
            Expect<InvalidDataException>(() => Read(258, bytes, (f, a) => f.ReadLightProbes(a)));
        }
        finally
        {
            File.Delete(path);
        }

        T Read<T>(int classId, byte[] payload, Func<UnityArchive, UnityObject, T> decode)
        {
            File.WriteAllBytes(path, BuildBundle(lastClass: classId, lastObject: payload));
            using UnityArchive file = UnityArchive.Open(path);
            return decode(file, file.Objects[2]);
        }
    }
}
