namespace Memoria.FF7.Formats;

public static partial class Ff7TextKeys
{
    private static readonly string[] KernelSections =
    [
        "command.description", "attack.description", "item.description", "weapon.description", "armor.description", "accessory.description", "materia.description", "keyItem.description",
        "command.name", "attack.name", "item.name", "weapon.name", "armor.name", "accessory.name", "materia.name", "keyItem.name", "battle", "summon"
    ];

    public static string Kernel(int section, int index) => $"ff7.kernel.{KernelSections[section]}.{index}";
    public static string InitialName(int slot) => $"ff7.kernel.character.{slot}";
    public static string Executable(string table, int index) => $"ff7.exe.{table}.{index}";
    public static string CharacterName(int identity) => $"ff7.character.name.{identity}";
    public static string SceneEnemy(int scene, int enemy) => $"ff7.scene.{scene}.enemy.{enemy}";
    public static string SceneAttack(int scene, int slot) => $"ff7.scene.{scene}.attack.{slot}";
    public static string EnemyMessage(int scene, int enemy, int callback, int ordinal) => $"ff7.scene.{scene}.enemy.{enemy}.message.{callback}.{ordinal}";
    public static string FormationMessage(int formation, int callback, int ordinal) => $"ff7.formation.{formation}.message.{callback}.{ordinal}";
}
