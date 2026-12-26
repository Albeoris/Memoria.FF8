namespace Memoria.Unity.Formats;

/// <summary>Enabled scene components without additional serialized fields.</summary>
public readonly record struct UnitySceneComponent(UnityReference Owner, bool Enabled);
public sealed record UnityAudioCurves(UnityScalarCurve Rolloff, UnityScalarCurve Pan, UnityScalarCurve Spread, UnityScalarCurve Reverb);
public sealed record UnityAudioSource(UnityReference Owner, bool Enabled, UnityReference Mixer, UnityReference Clip, bool PlayOnAwake, float Volume, float Pitch, bool Loop, bool Mute, bool Spatialize, bool SpatializePostEffects, int Priority, float Doppler, float MinDistance, float MaxDistance, float Pan, int RolloffMode, bool BypassEffects, bool BypassListenerEffects, bool BypassReverbZones, UnityAudioCurves Curves);

public sealed partial class UnityArchive
{
    public UnitySceneComponent ReadAudioListener(UnityObject asset) => ReadSceneComponent(asset, 81);
    public UnitySceneComponent ReadGuiLayer(UnityObject asset) => ReadSceneComponent(asset, 92);
    public UnitySceneComponent ReadFlareLayer(UnityObject asset) => ReadSceneComponent(asset, 124);

    private UnitySceneComponent ReadSceneComponent(UnityObject asset, int classId)
    {
        UnityReader reader = UnityModelData.Open(this, asset, classId);
        UnitySceneComponent result = new(reader.Pointer(), AlignedFlag(reader));
        reader.Finish();
        return result;
    }

    public UnityAudioSource ReadAudioSource(UnityObject asset)
    {
        if (asset.ClassId != 82)
        {
            throw new InvalidDataException($"Unity object {asset.PathId} is not an AudioSource.");
        }
        UnityField tree = UnityField.Parse(ReadObject(asset), UnityPlayerTypes.Schema(82)!);
        UnityAudioCurves curves = new(
            new UnityScalarCurve(tree["rolloffCustomCurve"]),
            new UnityScalarCurve(tree["panLevelCustomCurve"]),
            new UnityScalarCurve(tree["spreadCustomCurve"]),
            new UnityScalarCurve(tree["reverbZoneMixCustomCurve"]));
        return new UnityAudioSource(
            tree["m_GameObject"].Reference(), Flag("m_Enabled"), tree["OutputAudioMixerGroup"].Reference(), tree["m_audioClip"].Reference(),
            Flag("m_PlayOnAwake"), tree["m_Volume"].Single(), tree["m_Pitch"].Single(), Flag("Loop"), Flag("Mute"), Flag("Spatialize"), Flag("SpatializePostEffects"),
            tree["Priority"].Int32(), tree["DopplerLevel"].Single(), tree["MinDistance"].Single(), tree["MaxDistance"].Single(), tree["Pan2D"].Single(),
            tree["rolloffMode"].Int32(), Flag("BypassEffects"), Flag("BypassListenerEffects"), Flag("BypassReverbZones"), curves);

        bool Flag(string name) => tree[name].Byte() != 0;
    }
}
