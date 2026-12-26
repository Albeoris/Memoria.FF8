using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private int sequenceBattle = -1;
    private byte[] sequenceFile = [];

    public string BattleEffectPluginPath => Path.Combine(data, "Plugins", "FF9SpecialEffectPlugin.dll");

    public PsgModel ReadEffectModel(string name) => PsgModel.Read(EffectAsset($"{name}.psg"));

    public PshMotion ReadEffectMotion(string name, PsgModel model) => new(EffectAsset($"{name}.psh"), model.Bones.Length);

    public IndexedTim ReadEffectTexture(string model, int index) => new(EffectAsset($"{model}_{index}.tim"));

    private byte[] EffectAsset(string name)
    {
        return ReadBytes(Archive(Path.Combine(data, "resources.assets")), $"specialeffects/{name}");
    }

    public ReadOnlyMemory<byte> BattleSequence(int battle)
    {
        if (sequenceBattle != battle)
        {
            sequenceFile = ReadBytes(Bundle(2), $"assets/resources/battlemap/battlescene/{BattleName(battle)}/{battle}.raw17.bytes");
            sequenceBattle = battle;
        }

        return sequenceFile;
    }

    public BattleEffectCue? ReadBattleEffectCue(int battle, int ability)
    {
        return BattleVisualSequence.Read(BattleSequence(battle).Span, ability).Effect;
    }

    /// <summary>Returns null for effects built into the installed plug-in.</summary>
    public byte[]? ReadBattleEffect(int effect)
    {
        UnityArchive archive = Archive(Path.Combine(data, "resources.assets"));
        string path = $"specialeffects/ef{effect:D3}";
        return archive.Assets.TryGetValue(path, out UnityObject? asset) ? archive.ReadTextAsset(asset) : null;
    }
}
