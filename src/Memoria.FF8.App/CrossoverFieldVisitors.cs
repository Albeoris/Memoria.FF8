using Memoria.FF7.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverFieldVisitors : IFf7GuestFieldRecovery, IFf7GuestArmorEquipment, IFf7GuestFieldRows
{
    private readonly CharacterAppearanceMapping[] mappings;
    private readonly IFf7GuestFieldVitals? eight;
    private readonly string? gameDirectory;
    private readonly Func<byte[]> read;
    private readonly Action<byte[]> publish;
    private byte[]? projected;
    private readonly Dictionary<int, CrossoverVisitor> profiles = [];
    private readonly List<Ff7GuestFieldVitalsView> views = [];

    internal CrossoverFieldVisitors(CharacterAppearanceMapping[] mappings, IFf7GuestFieldVitals? eight, string? gameDirectory, Func<byte[]> read, Action<byte[]> publish)
    {
        this.mappings = mappings;
        this.eight = eight;
        this.gameDirectory = gameDirectory;
        this.read = read;
        this.publish = publish;
        StoryCharacters = [.. eight?.StoryCharacters ?? [], .. mappings.Select(mapping => mapping.StoryCharacter)];
        if (mappings.Select(mapping => mapping.AppearanceCharacter).Distinct().Count() != mappings.Length || StoryCharacters.Distinct().Count() != StoryCharacters.Count)
        {
            throw new InvalidDataException("A visiting party requires unique characters and occupied slots.");
        }
    }

    public IReadOnlyList<int> StoryCharacters { get; }
    public Ff7GuestEncounterRate EncounterRate => eight?.EncounterRate ?? Ff7GuestEncounterRate.Normal;
    public bool SupportsBracelets => eight is IFf7GuestArmorEquipment { SupportsBracelets: true };

    public bool CanEquipBracelet(int characterId) => eight is IFf7GuestArmorEquipment equipment && equipment.CanEquipBracelet(characterId);

    public void ApplyArmorChange(Ff7Progress candidate)
    {
        if (eight is not IFf7GuestArmorEquipment equipment)
        {
            throw new InvalidOperationException("The selected character cannot equip a bracelet.");
        }
        equipment.ApplyArmorChange(candidate);
    }

    private void Refresh()
    {
        byte[] source = read();
        if (ReferenceEquals(projected, source))
        {
            return;
        }
        using CrossoverFf9Guest visitors = new(gameDirectory, source);
        profiles.Clear();
        views.Clear();
        foreach (CharacterAppearanceMapping mapping in mappings)
        {
            int slot = mapping.AppearanceCharacter;
            CrossoverVisitor visitor = visitors.Read(slot);
            profiles.Add(mapping.StoryCharacter, visitor);
            views.Add(new(mapping.StoryCharacter, visitor.Name, visitor.Level, checked((ushort)visitor.Hp), checked((ushort)visitor.MaxHp))
            {
                Experience = checked((uint)visitors.Member(slot).Experience),
                Mp = checked((ushort)visitor.Mp),
                MaximumMp = checked((ushort)visitor.MaxMp),
                BackRow = visitor.BackRow
            });
        }
        projected = source;
    }

    internal CrossoverVisitor? Profile(int story)
    {
        Refresh();
        return profiles.GetValueOrDefault(story);
    }

    public Ff7GuestFieldVitalsView Read() => ReadAll().Single();

    public IReadOnlyList<Ff7GuestFieldVitalsView> ReadAll()
    {
        Refresh();
        return [.. eight?.ReadAll() ?? [], .. views];
    }

    public void Recover(bool clearStatuses) => RecoverCharacters(StoryCharacters, clearStatuses);

    public void RecoverCharacters(IReadOnlyCollection<int> storyCharacters, bool clearStatuses)
    {
        byte[]? candidate = Prepare(storyCharacters, member =>
        {
            member.Hp = member.MaxHp;
            member.Mp = member.MaxMp;
            if (clearStatuses)
            {
                member.Status &= ~(int)CrossoverFf9Affinity.NineStatuses(uint.MaxValue);
            }
        });
        eight?.RecoverCharacters(storyCharacters, clearStatuses);
        if (candidate is not null)
        {
            publish(candidate);
        }
    }

    public void AddHitPoints(short amount) => AddHitPoints(StoryCharacters.Single(), amount);
    public void SubtractHitPoints(short amount) => SubtractHitPoints(StoryCharacters.Single(), amount);

    public void AddHitPoints(int storyCharacter, short amount)
    {
        if (!Change(storyCharacter, member => member.Hp = Math.Clamp(member.Hp + amount, 0, member.MaxHp)))
        {
            eight?.AddHitPoints(storyCharacter, amount);
        }
    }

    public void SubtractHitPoints(int storyCharacter, short amount)
    {
        if (!Change(storyCharacter, member => member.Hp = Math.Min(member.MaxHp, Ff7NativePartyRecovery.SubtractHitPointWord(checked((ushort)member.Hp), amount))))
        {
            eight?.SubtractHitPoints(storyCharacter, amount);
        }
    }

    public void SetFieldHitPoints(int storyCharacter, ushort hitPoints)
    {
        if (!Change(storyCharacter, member => member.Hp = hitPoints) && eight is IFf7GuestFieldRecovery recovery)
        {
            recovery.SetFieldHitPoints(storyCharacter, hitPoints);
        }
    }

    public void SetFieldVitals(int storyCharacter, ushort hitPoints, ushort magicPoints)
    {
        if (Change(storyCharacter, member =>
        {
            member.Hp = hitPoints;
            member.Mp = magicPoints;
        }))
        {
            return;
        }
        if (eight is not IFf7GuestFieldRecovery recovery || !recovery.StoryCharacters.Contains(storyCharacter))
        {
            throw new InvalidOperationException("The selected guest has no recovery owner.");
        }
        recovery.SetFieldVitals(storyCharacter, hitPoints, magicPoints);
    }

    public bool TryToggleRow(int storyCharacter) => Change(storyCharacter, PartyMenu.ToggleRow);

    private bool Change(int story, Action<PartyMember> update)
    {
        if (Prepare([story], update) is not { } payload)
        {
            return false;
        }
        publish(payload);
        return true;
    }

    private byte[]? Prepare(IReadOnlyCollection<int> characters, Action<PartyMember> edit)
    {
        if (!mappings.Any(mapping => characters.Contains(mapping.StoryCharacter)))
        {
            return null;
        }
        using CrossoverFf9Guest visitors = new(gameDirectory, read());
        foreach (CharacterAppearanceMapping mapping in mappings.Where(mapping => characters.Contains(mapping.StoryCharacter)))
        {
            PartyMember member = visitors.Member(mapping.AppearanceCharacter);
            edit(member);
            if ((uint)member.Hp > member.MaxHp || (uint)member.Mp > member.MaxMp)
            {
                throw new InvalidDataException("Field recovery exceeds the current guest's maximum HP or MP.");
            }
        }
        return visitors.Capture();
    }
}
