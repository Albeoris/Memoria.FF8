using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

[Flags]
public enum Ff7MateriaCommandEffect : byte
{
    None = 0,
    AbsorbMp = 1,
    AbsorbHp = 2,
    Steal = 8,
    AddedCut = 16,
    QuadraMagic = 32
}

public readonly record struct Ff7LinkedCommandEffect(byte Command, byte Argument, Ff7MateriaCommandEffect Effects)
{
    public int QuadraMagicCopies { get; init; }
    public int QuadraMagicUses { get; init; }
    public int QuadraMagicCasts => QuadraMagicUses == 0 || QuadraMagicCopies == 0 ? 0 : Math.Min(8, 3 + QuadraMagicCopies);
}

public static class Ff7NativeLinkedCommandEffects
{
    internal static IReadOnlyList<Ff7LinkedCommandEffect> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> directory = kernel[8].Data.Span;
        Dictionary<(byte Command, byte Argument), Ff7LinkedCommandEffect> effects = [];
        HashSet<byte>? commands = null;
        foreach (Ff7LinkedMateriaPair pair in Ff7NativeEquipmentEffects.ReadLinkedMateria(character, kernel))
        {
            ReadOnlySpan<byte> support = directory.Slice((byte)pair.Support * 20, 20);
            Ff7MateriaCommandEffect effect = support[14] switch
            {
                0x59 => Ff7MateriaCommandEffect.AbsorbMp,
                0x5A => Ff7MateriaCommandEffect.AbsorbHp,
                0x5C => Ff7MateriaCommandEffect.AddedCut,
                0x5D => Ff7MateriaCommandEffect.Steal,
                0x63 => Ff7MateriaCommandEffect.QuadraMagic,
                _ => Ff7MateriaCommandEffect.None
            };
            if (effect == Ff7MateriaCommandEffect.None)
            {
                continue;
            }

            ReadOnlySpan<byte> partner = directory.Slice((byte)pair.Partner * 20, 20);
            int kind = partner[13] & 15;
            int quadraRank = effect == Ff7MateriaCommandEffect.QuadraMagic ? Ff7NativeMateriaInventory.ReadLevel(support, pair.Support >> 8) : 0;
            if (quadraRank != 0 && kind is not (9 or 10 or 11 or 12))
            {
                continue;
            }
            switch (kind)
            {
                case 6:
                case 8:
                    // Enemy Skill dispatch reads its own ability bank, independent of the command's support flags.
                    commands ??= Ff7NativeBattleCommandGrants.Read(character, kernel).Select(grant => grant.Command).Where(command => command != (byte)Ff7BattleCommand.EnemySkill).ToHashSet();
                    if (kind == 8)
                    {
                        Add((byte)(Ff7NativeBattleCommandGrants.ReadAttackReplacement(character, kernel) ?? Ff7BattleCommand.Attack), 0, effect);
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
                            Add((byte)Ff7BattleCommand.Magic, spell, effect, quadraRank);
                        }
                    }
                    break;
                case 10:
                    for (byte spell = 0; spell < 0x36; spell++)
                    {
                        Add((byte)Ff7BattleCommand.Magic, spell, effect, quadraRank);
                    }
                    break;
                case 11:
                    Add((byte)Ff7BattleCommand.Summon, partner[14], effect, quadraRank);
                    break;
                case 12:
                    for (byte summon = 0x38; summon < 0x48; summon++)
                    {
                        Add((byte)Ff7BattleCommand.Summon, summon, effect, quadraRank);
                    }
                    break;
            }
        }
        return effects.Count == 0 ? Array.Empty<Ff7LinkedCommandEffect>() : Array.AsReadOnly(effects.OrderBy(row => row.Key).Select(row => row.Value).ToArray());

        void Add(byte command, byte argument, Ff7MateriaCommandEffect effect, int quadraRank = 0)
        {
            var key = (command, argument);
            Ff7LinkedCommandEffect existing = effects.GetValueOrDefault(key, new(command, argument, Ff7MateriaCommandEffect.None));
            effects[key] = existing with
            {
                Effects = existing.Effects | effect,
                QuadraMagicCopies = existing.QuadraMagicCopies + (quadraRank == 0 ? 0 : 1),
                // The native menu retains the copies but clears both direct and Master charges for Escape and Knights of Round.
                QuadraMagicUses = argument is 0x19 or 0x47 ? 0 : existing.QuadraMagicUses + quadraRank
            };
        }
    }

    internal static Ff7MateriaCommandEffect ForAction(IReadOnlyList<Ff7LinkedCommandEffect> effects, byte command, ushort argument) => ActionEntry(effects, command, argument).Effects;

    public static Ff7LinkedCommandEffect ActionEntry(IReadOnlyList<Ff7LinkedCommandEffect> effects, byte command, ushort argument)
    {
        int ability = command is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon ? argument : 0;
        for (int index = 0; index < effects.Count; index++)
        {
            Ff7LinkedCommandEffect effect = effects[index];
            if (effect.Command == command && effect.Argument == ability)
            {
                return effect;
            }
        }
        return default;
    }
}
