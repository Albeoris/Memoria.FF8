using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

/// <summary>Resolves logical party names without changing their physical progress records.</summary>
public static class Ff7CharacterDisplayName
{
    public static string Resolve(IReadOnlyList<Ff7CharacterState> characters, int identity, bool japanese = false, Ff7Installation? installation = null)
    {
        int record = Ff7NativeCharacterIdentity.RecordId(identity);
        if (identity == 9)
        {
            return Localize(installation, 0, characters.Single(character => character.Id == 0).Name);
        }
        Ff7CharacterState character = characters.Single(character => character.Id == record);
        if (identity != 10)
        {
            return Localize(installation, identity, character.Name);
        }
        if (character.NativeRecord is not { Length: 132 })
        {
            throw new InvalidDataException("FFVII character name requires its native character record.");
        }
        string native = Ff7NativeSaveSlot.ReadText(character.NativeRecord.AsSpan(16, 12), japanese);
        if (installation?.Localizer is { } localizer && installation.IsInitialName(record, native))
        {
            return localizer.Find(Ff7TextKeys.InitialName(record)) ?? localizer.Find(Ff7TextKeys.Executable("template", identity)) ?? native;
        }
        return native;
    }

    public static string Localize(Ff7Installation? installation, int identity, string name)
    {
        if (installation?.Localizer is not { } localizer || (uint)identity >= 9)
        {
            return name;
        }
        if (name == Ff7GameTextExport.OriginalCharacterName(installation, identity))
        {
            return Ff7GameTextExport.CharacterName(installation, identity);
        }
        if (name == Ff7GameTextExport.OriginalTemplateName(installation, identity) && installation.CharacterNaming.ResetsRecord((byte)identity))
        {
            return localizer.Find(Ff7TextKeys.Executable("template", identity)) ?? localizer.Find(Ff7TextKeys.CharacterName(identity)) ?? name;
        }
        return name;
    }
}
