using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

[Flags]
public enum Ff7MateriaCommandEffect : byte
{
    None = 0,
    AbsorbMp = 1,
    AbsorbHp = 2,
    Steal = 8,
    AddedCut = 16
}

public readonly record struct Ff7LinkedCommandEffect(byte Command, byte Argument, Ff7MateriaCommandEffect Effects);

internal static class Ff7NativeLinkedCommandEffects
{
    internal static IReadOnlyList<Ff7LinkedCommandEffect> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> directory = kernel[8].Data.Span;
        Dictionary<(byte Command, byte Argument), Ff7MateriaCommandEffect> effects = [];
        HashSet<byte>? commands = null;
        foreach (Ff7LinkedMateriaPair pair in Ff7NativeEquipmentEffects.ReadLinkedMateria(character, kernel))
        {
            Ff7MateriaCommandEffect effect = directory[(byte)pair.Support * 20 + 14] switch
            {
                0x59 => Ff7MateriaCommandEffect.AbsorbMp,
                0x5A => Ff7MateriaCommandEffect.AbsorbHp,
                0x5C => Ff7MateriaCommandEffect.AddedCut,
                0x5D => Ff7MateriaCommandEffect.Steal,
                _ => Ff7MateriaCommandEffect.None
            };
            if (effect == Ff7MateriaCommandEffect.None)
            {
                continue;
            }

            ReadOnlySpan<byte> partner = directory.Slice((byte)pair.Partner * 20, 20);
            int kind = partner[13] & 15;
            switch (kind)
            {
                case 6:
                case 8:
                    commands ??= Ff7NativeBattleCommandGrants.Read(character, kernel).Select(grant => grant.Command).ToHashSet();
                    if (kind == 8)
                    {
                        Add((byte)Ff7BattleCommand.Attack, 0, effect);
                        Add((byte)Ff7BattleCommand.Item, 0, effect);
                        foreach (byte command in commands)
                        {
                            Add(command, 0, effect);
                        }
                    }
                    else
                    {
                        if (commands.Contains(partner[14]))
                        {
                            Add(partner[14], 0, effect);
                        }
                        if (partner[15] is 7 or 0x11 && commands.Contains(partner[15]))
                        {
                            Add(partner[15], 0, effect);
                        }
                    }
                    break;
                case 9:
                    int rank = Ff7NativeMateriaInventory.ReadLevel(partner, pair.Partner >> 8);
                    foreach (byte spell in partner.Slice(14, rank))
                    {
                        if (spell < 0x36)
                        {
                            Add((byte)Ff7BattleCommand.Magic, spell, effect);
                        }
                    }
                    break;
                case 10:
                    for (byte spell = 0; spell < 0x36; spell++)
                    {
                        Add((byte)Ff7BattleCommand.Magic, spell, effect);
                    }
                    break;
                case 11:
                    Add((byte)Ff7BattleCommand.Summon, partner[14], effect);
                    break;
                case 12:
                    for (byte summon = 0x38; summon < 0x48; summon++)
                    {
                        Add((byte)Ff7BattleCommand.Summon, summon, effect);
                    }
                    break;
            }
        }
        return effects.Count == 0 ? Array.Empty<Ff7LinkedCommandEffect>() : Array.AsReadOnly(effects.OrderBy(row => row.Key).Select(row => new Ff7LinkedCommandEffect(row.Key.Command, row.Key.Argument, row.Value)).ToArray());

        void Add(byte command, byte argument, Ff7MateriaCommandEffect effect)
        {
            var key = (command, argument);
            effects[key] = effects.GetValueOrDefault(key) | effect;
        }
    }

    internal static Ff7MateriaCommandEffect ForAction(IReadOnlyList<Ff7LinkedCommandEffect> effects, byte command, ushort argument)
    {
        int ability = command is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon ? argument : 0;
        foreach (Ff7LinkedCommandEffect effect in effects)
        {
            if (effect.Command == command && effect.Argument == ability)
            {
                return effect.Effects;
            }
        }
        return Ff7MateriaCommandEffect.None;
    }
}
