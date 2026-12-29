using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed class FieldEncounterState
{
    public WorldEncounter Scenes { get; set; }
    public int Rate { get; set; }
    public float Distance { get; set; } = -1440;
    public int Danger { get; set; }

    public void SetRate(int value)
    {
        Rate = (byte)value;
        if (Rate == 0)
        {
            Danger = 0;
        }
    }

    public void Reset()
    {
        // Map scripts own the frequency. Returning from battle restores
        // their event context after initializing the travel counters.
        Distance = -1440;
        Danger = 0;
    }

    // Only motion under player control builds danger. Scripted walks, idle
    // input against a wall and suspended field ticks cannot consume a roll.
    public bool Advance(float distance, GameplayRandom random, bool noEncounters = false)
    {
        if (Rate == 0 || distance <= 0)
        {
            return false;
        }
        Distance += distance;
        if (noEncounters || Distance <= 960)
        {
            return false;
        }

        Distance = 0;
        Danger += Rate;
        if (random.Byte() >= Danger >> 3)
        {
            return false;
        }
        Danger = 0;
        return true;
    }
}

public sealed partial class Ff9Session
{
    public bool RandomEncounter => Battle?.RandomEncounter == true;

    private void CheckFieldEncounter(float distance)
    {
        FieldEncounterState encounters = State.Encounters;
        if (!State.UserControl || !encounters.Advance(distance, Progress.Random, Configuration.NoRandomEncounters))
        {
            return;
        }

        int scene = resources.SelectEncounter(encounters.Scenes, Progress.Random.Byte());
        if (scene == Progress.LastFieldEncounter)
        {
            scene = resources.SelectEncounter(encounters.Scenes, Progress.Random.Byte());
        }
        Progress.LastFieldEncounter = scene;
        if (scene != 0)
        {
            StartFieldBattle(scene, 0, random: true);
        }
    }

    internal void StartFieldBattle(int encounter, int options, bool random = false, int pattern = -1)
    {
        State.Encounters.Danger = 0;
        if (World != null)
        {
            Progress.RainStrength = WorldRainStrength >> 4;
        }
        Progress.BattleOptions = options;
        Progress.BattleFlags = encounter & 0x8000;
        Progress.LastBattle = encounter & 0x7fff;
        Progress.LearnEquipmentAbilities(resources.Party, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals));
        Battle = new Ff9Battle(resources.LoadBattle(Progress.LastBattle), Progress, resources.Party, Machine.Globals, pattern: pattern, retainEffectGraphics: retainEffectGraphics, guests: BattleGuests)
        {
            Configuration = Configuration,
            RandomEncounter = random
        };
        SetBattleAssistance(Configuration.BattleAssistance);
    }
}
