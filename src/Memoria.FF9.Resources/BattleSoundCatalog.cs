using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Memoria.Unity.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private int[]? weaponSounds;
    private Dictionary<int, int[]>? effectSounds;

    public int WeaponSound(int serial, bool hit)
    {
        if (weaponSounds == null)
        {
            using PEReader pe = new(File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll")));
            weaponSounds = new PartyTableReader(pe).WeaponSounds();
        }

        if ((uint)serial >= weaponSounds.Length)
        {
            return -1;
        }
        int packed = weaponSounds[serial];
        return (short)(hit ? packed >> 16 : packed);
    }

    /// <summary>Maps a module-local cue to the general game effect bank. A null effect selects the resident sounds.</summary>
    public int SpecialEffectSound(int? effect, int index)
    {
        effectSounds ??= LoadEffectSounds();
        return effectSounds.TryGetValue(effect ?? -1, out int[]? ids) && (uint)index < ids.Length ? ids[index] : -1;
    }

    private Dictionary<int, int[]> LoadEffectSounds()
    {
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        Dictionary<string, int> names = new(StringComparer.OrdinalIgnoreCase);
        foreach ((int id, string name) in SoundNames(Ff9SoundBank.Effect))
        {
            names.TryAdd(name, id);
        }

        Dictionary<int, int[]> sounds = [];
        ReadNames("residentspecialeffect", true);
        ReadNames("specialeffect", false);
        return sounds;

        void ReadNames(string file, bool resident)
        {
            byte[] data = ReadBytes(embedded, $"embeddedasset/manifest/sounds/{file}metadata.txt");
            using JsonDocument document = JsonDocument.Parse(data, new JsonDocumentOptions { AllowTrailingCommas = true });
            foreach (JsonProperty entry in document.RootElement.GetProperty("data").EnumerateObject())
            {
                if (!int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || resident && id != 0)
                {
                    throw new InvalidDataException($"Invalid sound group in {file}.");
                }

                // Preserve positions of stream entries but resolve only effects.
                int[] list = entry.Value.EnumerateArray().Select(value => names.GetValueOrDefault(value.GetString() ?? "", -1)).ToArray();
                if (!sounds.TryAdd(resident ? -1 : id, list))
                {
                    throw new InvalidDataException($"Duplicate sound group in {file}.");
                }
            }
        }
    }
}

internal sealed partial class PartyTableReader
{
    public int[] WeaponSounds()
    {
        Open("FF9Snd", afterField: "ff9battleSoundWeaponSndEffect01");
        int rows = Count();
        if (Count() != 2)
        {
            throw Invalid();
        }

        Method(Newobj, ".ctor");
        // Each character has two adjacent little-endian 16-bit identifiers.
        int[] pairs = Blob(rows, 4);
        Field(Stsfld, "ff9battleSoundWeaponSndEffect02");
        return pairs;
    }
}
