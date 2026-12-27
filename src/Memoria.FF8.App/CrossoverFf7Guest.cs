using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed class CrossoverFf7Guest(Ff7Installation installation, Ff7SessionSave save, int character)
{
    private readonly Ff7Session.VisitingCharacter visitor = new(installation, save.Progress, character);

    public Ff7CharacterState Character => visitor.Character;
    public int WeaponModel => visitor.WeaponModel;
    public Ff7CharacterSheetStats Stats => visitor.Stats;
    public string Name { get; } = Ff7CharacterDisplayName.Resolve(save.Progress.Characters, character, installation: installation);
    public IReadOnlyList<Ff7BattleSpell> Spells => visitor.Spells;
    public IEnumerable<Ff7BattleSpell> SpellCatalog => visitor.SpellCatalog;
    public IEnumerable<Ff7BattleSpell> EnemySkills => visitor.EnemySkills();
    public IReadOnlyList<Ff7BattleSummon> Summons => visitor.Summons;
    public Ff7BattlePlayerStats BattleStats => visitor.BattleStats;
    public string CommandName(Ff7BattleCommand command) => Ff7BattleCommandResources.Load(installation).Name((byte)command);
    public string SpellName(byte attackId) => installation.KernelText.SpellNames[attackId];

    public Ff7SessionSave Apply(Ff7SessionSave destination, int hp, int mp, int experience, int abilityPoints)
    {
        return destination with { Progress = visitor.Settle(destination.Progress, hp, mp, experience, abilityPoints) };
    }
}
