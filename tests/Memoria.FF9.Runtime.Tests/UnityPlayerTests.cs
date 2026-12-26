using System.Buffers.Binary;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void CheckPlayerLayout(UnityArchive file, UnityObject asset, UnityField tree)
    {
        switch (asset.ClassId)
        {
            case 11:
                Require(tree["m_RealVoiceCount"].Int32() == 32 && tree["m_DisableAudio"].Byte() == 0, "audio manager voice budget and flags");
                break;
            case 19:
                Require(tree["m_MaxRotationSpeed"].Single() == 360 && tree["m_QueriesHitTriggers"].Byte() == 1 && tree["m_QueriesStartInColliders"].Byte() == 1, "2D solver and queries");
                break;
            case 47:
                UnityField[] presets = tree["m_QualitySettings"].Elements().ToArray();
                Require(presets.Length == 6 && presets[0]["softParticles"].Byte() == 0 && presets[^1]["softParticles"].Byte() == 1, "quality settings flag boundaries");
                break;
            case 82:
                foreach (UnityField key in tree["rolloffCustomCurve"]["m_Curve"].Elements())
                {
                    Require(float.IsFinite(key["time"].Single()) && float.IsFinite(key["value"].Single()), "audio source curve");
                }
                break;
            case 104:
                foreach (string name in new[] { "m_AmbientProbe", "m_AmbientProbeInGamma" })
                {
                    Require(tree[name].Fields().Count() == 27 && tree[name].Fields().All(value => float.IsFinite(value.Single())), "spherical harmonic coefficients");
                }
                break;
            case 109:
                Require(tree["m_Script"].String().Length == 0 && tree["m_PathName"].String().Length == 0, "empty program source and path");
                break;
            case 129:
                Require(tree["defaultScreenWidth"].Int32() == 1024 && tree["defaultScreenHeight"].Int32() == 768 && tree["accelerometerFrequency"].Int32() == 60, "screen and device settings");
                Require(tree["m_MTRendering"].Byte() == 1 && tree["m_SupportedAspectRatios"]["16:9"].Byte() == 1 && tree["bundleVersion"].String().Length > 0, "player rendering settings");
                break;
            case 141:
                Require(tree["m_Version"].String() == file.UnityVersion && tree["scenes"].Elements().Count() == 29 && tree["runtimeClassHashes"].Elements().Any(), "player build catalog");
                Require(tree["m_GraphicsAPIs"].Elements().Single().Int32() == 1, "graphics API selection");
                byte[] malformed = tree.Raw.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(^8), int.MaxValue);
                Expect<InvalidDataException>(() => UnityField.Parse(malformed, tree.Node));
                break;
            case 157:
                Require(tree["m_GISettings"]["m_BounceScale"].Single() == 1 && tree["m_RuntimeCPUUsage"].Int32() == 25, "lightmap settings");
                break;
            case 258:
                Require(!tree["m_Data"]["m_Positions"].Elements().Any() && !tree["m_BakedCoefficients"].Elements().Any(), "empty player probe set");
                break;
            case 300:
                UnityField[] types = tree["m_ClassInfos"].Elements().ToArray();
                UnityField[] methods = tree["m_ClassMethodInfos"].Elements().ToArray();
                Require(methods.Length > 0 && methods.All(method => (uint)method["m_ClassIndex"].Int32() < types.Length && method["m_MethodName"].String().Length > 0), "initialization callback metadata");
                break;
        }
    }
}
