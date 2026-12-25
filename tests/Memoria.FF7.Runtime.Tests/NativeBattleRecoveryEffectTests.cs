using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleRecoveryEffectTests
{
    public static void Run()
    {
        ParticleSequence(Ff7BattleCureKind.HiPotion, 0x20, 0x7847);
        ParticleSequence(Ff7BattleCureKind.XPotion, 0x40, 0x7947);
        ParticleSequence(Ff7BattleCureKind.TurboEther, 0x20, 0x7907);
        ParticleSequence(Ff7BattleCureKind.Elixir, 0x40, 0x78C7);
        ParticleSequence(Ff7BattleCureKind.Regen, 0x60, 0x7887);
        ParticleSequence(Ff7BattleCureKind.Howling, 0, 0x7A07);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII recovery effects. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession Open(Ff7Progress party, Ff7BattleSnapshot? saved) => new(formation, party, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: saved, animations: animations);
        InstalledItems(original.Progress, Open);
        InstalledMagic(original.Progress, Open);
    }

    private static void ParticleSequence(Ff7BattleCureKind kind, byte row, ushort clut)
    {
        uint seed = 1;
        int draws = 0;
        int NextRandom()
        {
            seed = unchecked(seed * 214013 + 2531011);
            draws++;
            return (int)(seed >> 16) & 0x7FFF;
        }

        int packets = 0;
        bool elixir = kind == Ff7BattleCureKind.Elixir;
        Ff7BattleCureState state = Ff7BattleCureEffect.Start(1, kind);
        for (int frame = 0; frame <= 38; frame++)
        {
            Ff7BattleCureUpdate update = Ff7BattleCureEffect.Advance(state, _ => 16, (_, bone) => new(10 + bone, -20, 30), NextRandom);
            state = update.State;
            packets += state.Particles.Count;
            Check(update.ImpactTargets == (frame == 29 ? 1 : 0), $"Unexpected contact timing for {kind}.");
            if (frame == 0)
            {
                Ff7BattleCureParticle first = state.Particles[0];
                Check(first.AtlasY == row && first.Clut(kind) == clut && first.Scale == (elixir ? 7382 : 6881), $"Wrong initial material or scale for {kind}.");
                if (elixir)
                {
                    Ff7BattleCureParticle second = state.Particles[1];
                    Check(second.AtlasY == row && second.Clut(kind) == 0x7847 && second.Scale == 4539, "Elixir must select each particle's palette independently of its atlas row.");
                }
            }
        }
        Check(state.Completed && packets == 540 && draws == (elixir ? 420 : 300), $"Unexpected particle lifetime or random consumption for {kind}.");
    }

    private static void InstalledItems(Ff7Progress progress, Func<Ff7Progress, Ff7BattleSnapshot?, Ff7BattleSession> open)
    {
        foreach ((ushort item, ushort sound, Ff7BattleCureKind kind) in new (ushort, ushort, Ff7BattleCureKind)[]
        {
            (1, 7, Ff7BattleCureKind.HiPotion),
            (2, 8, Ff7BattleCureKind.XPotion),
            (4, 31, Ff7BattleCureKind.TurboEther),
            (5, 69, Ff7BattleCureKind.Elixir),
            (6, 69, Ff7BattleCureKind.Elixir)
        })
        {
            Ff7Progress party = progress with { Party = [0, 1, 255], Inventory = [new(item, 2)] };
            Ff7BattleSnapshot snapshot = open(party, null).Capture() with { Intro = null };
            for (int slot = 0; slot < 2; slot++)
            {
                Ff7BattleActorState actor = snapshot.Actors[slot];
                snapshot.Actors[slot] = actor with { AwaitingTurn = slot == 0, Gauge = slot == 0 ? ushort.MaxValue : (ushort)0, Actor = actor.Actor with { HitPoints = 10, MagicPoints = 1 } };
            }
            Ff7BattleSession battle = RunAction(saved => open(party, saved), snapshot, Ff7BattleCommand.Item, item, kind, sound, item == 6 ? 1 : 0);
            Check(battle.Capture().Inventory.Single(entry => entry.ItemId == item).Quantity == 1, $"Recovery item {item} must be spent once.");
            Ff7BattleAiActor target = battle.Actors[0].Actor;
            Check(item == 4 ? target.MagicPoints == target.MaxMagicPoints : target.HitPoints == target.MaxHitPoints, $"Recovery item {item} must restore its target.");
            Ff7BattleAiActor ally = battle.Actors[1].Actor;
            Check(item == 6 ? ally.HitPoints == ally.MaxHitPoints && ally.MagicPoints == ally.MaxMagicPoints : ally.HitPoints == 10 && ally.MagicPoints == 1, $"Recovery item {item} applied the wrong party mask.");
        }
    }

    private static void InstalledMagic(Ff7Progress progress, Func<Ff7Progress, Ff7BattleSnapshot?, Ff7BattleSession> open)
    {
        Ff7CharacterState cloud = progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x49);
        Ff7Progress party = progress with { Party = [0, 255, 255], Characters = progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray() };
        foreach ((ushort spell, ushort sound, Ff7BattleCureKind kind) in new (ushort, ushort, Ff7BattleCureKind)[]
        {
            (1, 8, Ff7BattleCureKind.XPotion),
            (2, 69, Ff7BattleCureKind.Elixir),
            (3, 91, Ff7BattleCureKind.Regen),
            (4, 92, Ff7BattleCureKind.Antidote)
        })
        {
            Ff7BattleSnapshot snapshot = open(party, null).Capture() with { Intro = null };
            Ff7BattleActorState actor = snapshot.Actors[0];
            snapshot.Actors[0] = actor with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = actor.Actor with { HitPoints = 10, MagicPoints = 999, MaxMagicPoints = 999, Statuses = spell == 4 ? Ff7NativeBattleActionResolver.Poison : 0 } };
            Ff7BattleSession battle = RunAction(saved => open(party, saved), snapshot, Ff7BattleCommand.Magic, spell, kind, sound, 0);
            Ff7BattleAiActor target = battle.Actors[0].Actor;
            bool recovered = spell switch
            {
                3 => (target.Statuses & Ff7NativeBattleStatuses.Regen) != 0,
                4 => (target.Statuses & Ff7NativeBattleActionResolver.Poison) == 0,
                _ => target.HitPoints > 10
            };
            Check(recovered, $"Recovery magic {spell} must restore its target.");
        }
    }

    private static Ff7BattleSession RunAction(Func<Ff7BattleSnapshot, Ff7BattleSession> open, Ff7BattleSnapshot snapshot, Ff7BattleCommand command, ushort argument, Ff7BattleCureKind kind, ushort sound, int lastTarget)
    {
        Ff7BattleSession battle = open(snapshot);
        Check(battle.Submit(0, command, argument, 1), $"Unable to use {command} {argument}.");
        int contact = Ff7BattleCureEffect.ImpactFrame(kind);
        List<ushort> sounds = [];
        bool started = false;
        bool casting = false;
        bool restored = false;
        bool released = false;
        for (int tick = 0; tick < 800; tick++)
        {
            battle.Advance(waitForCommand: true);
            sounds.AddRange(battle.DrainSoundRequests().Select(request => request.Sound));
            started |= battle.Action?.Command.CommandId == (byte)command;
            casting |= battle.SecondaryEffects?.LimitPreparations.Count > 0;
            if (battle.Action?.Cure is { } effect)
            {
                Check(effect.Kind == kind, $"Unexpected particle type for {command} {argument}.");
                if (effect.Frame < contact)
                {
                    Check(battle.DisplayedHit is null, $"{command} {argument} displayed a contact before its particles reached the target.");
                }
                if (effect.Frame == contact - 1 && !restored)
                {
                    Ff7BattleSession cold = open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
                    for (int step = 0; step < 4; step++)
                    {
                        battle.Advance(waitForCommand: true);
                        cold.Advance(waitForCommand: true);
                    }
                    Check(JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(cold.Capture()), $"{command} {argument} diverged at the restored particle impact.");
                    battle = cold;
                    restored = true;
                    released = battle.Action?.Cure is { Particles.Count: > 0 } live && live.Frame == contact && battle.DisplayedHit?.Target == lastTarget;
                }
            }
            if (started && battle.Action is null)
            {
                break;
            }
        }
        Check(restored && released && battle.Action is null && sounds.Count(id => id == sound) == 1, $"{command} {argument} must play sound {sound} once and complete its particle impact. Restored={restored}, released={released}, sounds={string.Join(",", sounds)}.");
        Check(command != Ff7BattleCommand.Magic || casting && sounds.Count(id => id == 13) == 1, "Magic must schedule one casting sound and the native preparation mesh.");
        return battle;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
