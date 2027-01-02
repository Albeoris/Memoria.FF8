using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleCommandGrantTests
{
    public static void Run()
    {
        RankAndBackwardGrantSelection();
        NativeOrderDedupAndSelectors();
        EnemySkillBitsAndCopies();
        ReplacementsAndCommandUpgrades();
        QuadraChargeExclusions();
        QuadraTargets();
        DoubleCommandGrants();
        VisitorDoubleMagic();
        MalformedResourcesAreRejected();
        OriginalSenseAndManipulate();
        Console.WriteLine("PASS native equipped battle command grants");
    }

    private static void QuadraTargets()
    {
        byte[] kernel = new byte[3988];
        kernel[0xE1C] = byte.MaxValue;
        Ff7BattleRng random = new(kernel, new(new byte[8]));
        Ff7BattleTargetMasks masks = new(0x37, 0x37, 0, 0x37, 0, 0);
        foreach (ushort queued in (ReadOnlySpan<ushort>)[0, 0x10, 0x20, 0x30])
        {
            ushort group = Ff7NativeBattleTargets.Resolve(0, queued, 0x0F, 0x900, false, masks, random, command: 2, quadraMagic: true);
            Check(group == 0x30 && random.Capture().Indices[0] == 0, "Quadra must expand a selected enemy or the automatic target to the enemy side before any numerical draw.");
        }
        ushort selected = 0x30;
        for (int pass = 1; pass <= 4; pass++)
        {
            selected = Ff7NativeBattleTargets.ResolveNumericalPass(selected, 0x0F, 2, random, quadraMagic: true);
            Check(selected == 0x20 && random.Capture().Indices[0] == pass, "Quadra must pick one enemy and draw again from the retained singleton on each repeat.");
        }
        Check(Ff7NativeBattleTargets.ResolveNumericalPass(0x30, 0x34, 2, random, quadraMagic: true) == 0x30 && Ff7NativeBattleTargets.ResolveNumericalPass(0x30, 0x0F, 3, random, quadraMagic: true) == 0x30 && random.Capture().Indices[0] == 4, "Inherently grouped spells and summons must preserve the whole side without a Quadra draw.");
    }

    private static void QuadraChargeExclusions()
    {
        byte[] materia = Materia();
        Set(materia, 0, [1, 2, 3, 4], [0x63], 0x35);
        Set(materia, 1, [1, 65535, 65535, 65535], [0x19, 0x1A], 0x19);
        Set(materia, 2, [65535, 65535, 65535, 65535], [0x47], 0x3B);
        Set(materia, 3, [65535, 65535, 65535, 65535], [], 0x0A);
        Set(materia, 4, [65535, 65535, 65535, 65535], [], 0x0C);
        byte[] weapon = new byte[128 * 44];
        byte[] armor = new byte[32 * 36];
        ReadOnlySpan<byte> pairs = [6, 7, 2, 3];
        pairs.CopyTo(weapon.AsSpan(28));
        pairs.CopyTo(armor.AsSpan(13));
        KernelSection[] kernel = Enumerable.Range(0, 9).Select(id => new KernelSection((ushort)id, id switch { 5 => weapon, 6 => armor, 8 => materia, _ => Array.Empty<byte>() })).ToArray();
        Ff7CharacterState actor = Character();
        Equip(actor, 0, 0, 400);
        Equip(actor, 1, 1, 100);
        Equip(actor, 2, 2, 0);
        Equip(actor, 3, 0, 400);
        Equip(actor, 12, 0, 0);
        Equip(actor, 13, 3, 0);
        Equip(actor, 14, 4, 0);
        Equip(actor, 15, 0, 0);
        var links = Ff7NativeLinkedCommandEffects.Read(actor, kernel);
        Check(links.Count == 70, "Both Master banks must contribute each ability once.");
        foreach (Ff7LinkedCommandEffect link in links)
        {
            bool excluded = link.Argument is 0x19 or 0x47;
            bool stacked = excluded || link.Argument == 0x1A;
            Check(link.QuadraMagicCopies == (stacked ? 2 : 1), "Quadra must retain the linked copy count across weapon and armor.");
            Check(link.QuadraMagicUses == (excluded ? 0 : stacked ? 6 : 1) && link.QuadraMagicCasts == (excluded ? 0 : stacked ? 5 : 4), $"Only Escape and Knights of Round lose their charges after combining all links, ability {link.Argument:X2}.");
        }
    }

    private static void VisitorDoubleMagic()
    {
        Ff7BattleSpell Spell(byte id, ushort cost)
        {
            Ff7BattleAttack record = Ff7BattleAttack.Read(new byte[Ff7BattleAttack.RecordSize]);
            return new Ff7BattleSpell(id, record with { CastingCost = cost });
        }
        Ff7VisitorMenu menu = new([Spell(1, 0), Spell(2, 4), Spell(3, 10)])
        {
            DoubleCastSpells = new HashSet<ushort> { 2, 3 }
        };
        Check(!menu.CanCastTwice(null, 7) && menu.CanCastTwice(null, 8), "A visitor must be able to afford two spells in the same casting menu.");
        Check(!menu.CanCastTwice(1, 100), "A cheap single-cast spell must not open the double-cast command.");
        Check(!menu.CanCastTwice(3, 13) && menu.CanCastTwice(3, 14), "The second spell must fit the MP left by the selected first spell.");
    }

    private static void DoubleCommandGrants()
    {
        byte[] materia = Materia();
        for (byte index = 0; index < 3; index++)
        {
            Set(materia, index, [1, 65535, 65535, 65535], [(byte)(0x15 + index), 255, 255, 255, 255], 0x33);
        }
        KernelSection[] kernel = [new(8, materia)];
        Ff7CharacterState actor = Character();
        Equip(actor, 0, 2, 0);
        Equip(actor, 1, 0, 0);
        Equip(actor, 8, 1, 100);
        Equip(actor, 9, 0, 200);
        Check(Ff7NativeBattleCommandGrants.ReadDoubleCommands(actor, kernel).SequenceEqual(new byte[] { 0x15, 0x16, 0x17 }) && Ff7NativeBattleCommandGrants.Read(actor, kernel).Count == 0, "Double commands must upgrade distinct menu categories independently of AP, socket order and extra copies.");
    }

    private static void ReplacementsAndCommandUpgrades()
    {
        byte[] materia = Materia();
        ushort[] thresholds = [1, 2, 65535, 65535];
        Set(materia, 1, thresholds, [0x18, 0x1A, 255, 255, 255], 0x12);
        Set(materia, 2, thresholds, [0x19, 0x1B, 255, 255, 255], 0x12);
        Set(materia, 3, thresholds, [0x51, 1, 2, 3, 4], 0x34);
        Set(materia, 4, thresholds, [5, 0x11, 255, 255, 255]);
        KernelSection[] kernel = [new(8, materia)];
        Ff7CharacterState actor = Character();
        Ff7BattleCommand? Replacement() => Ff7NativeBattleCommandGrants.ReadAttackReplacement(actor, kernel);
        Check(Replacement() is null, "Empty sockets should retain the weapon's ordinary attack.");
        Equip(actor, 0, 1, 99);
        Check(Replacement() == Ff7BattleCommand.SlashAll, "Slash-All must remain active before the first upgrade.");
        Equip(actor, 0, 1, 100);
        Check(Replacement() == Ff7BattleCommand.Flash, "The exact AP threshold must upgrade Slash-All to Flash.");
        Equip(actor, 8, 2, 0);
        Check(Replacement() == Ff7BattleCommand.DoubleCut, "A later armor socket must override an upgraded weapon socket.");
        Equip(actor, 8, 2, 0xFFFFFF);
        Check(Replacement() == Ff7BattleCommand.FourCut, "A mastered Double Cut must retain its last nonempty command.");
        Equip(actor, 1, 3, 0);
        Check(Replacement() == Ff7BattleCommand.SlashAll, "Mega All must replace Four Cut regardless of socket order.");
        Equip(actor, 15, 1, 0xFFFFFF);
        Check(Replacement() == Ff7BattleCommand.Flash && Ff7NativeBattleCommandGrants.Read(actor, kernel).Count == 0, "Mega All must preserve Flash without duplicating an attack slot.");
        Equip(actor, 2, 4, 0);
        Equip(actor, 3, 4, 100);
        Check(Ff7NativeBattleCommandGrants.Read(actor, kernel).Single().Command == (byte)Ff7BattleCommand.Mug, "Mug must replace Steal in the final menu even with two equipped copies.");
        Check(Ff7NativeBattleCommandGrants.ReadGrants(actor, kernel, beforeUpgrades: true).Count == 2, "Linked reactions are evaluated before Steal is removed.");
    }

    private static void EnemySkillBitsAndCopies()
    {
        byte[] materia = Materia();
        Set(materia, 1, [65535, 65535, 65535, 65535], [13, 255, 255, 255, 255], 0x57);
        Set(materia, 2, [65535, 65535, 65535, 65535], [13, 255, 255, 255, 255], 7);
        KernelSection[] kernel = [new(8, materia)];
        Ff7CharacterState actor = Character();
        Equip(actor, 0, 3, 0xFFFFFF);
        Check(Ff7NativeBattleCommandGrants.ReadEnemySkillMask(actor, kernel) is null, "Ordinary materia AP must never become enemy skills.");
        Equip(actor, 1, 1, 0);
        Check(Ff7NativeBattleCommandGrants.ReadEnemySkillMask(actor, kernel) == 0, "Empty Enemy Skill must allow learning without supplying a command argument.");
        Equip(actor, 1, 1, 0x800101);
        Equip(actor, 15, 2, 0x010180);
        Check(Ff7NativeBattleCommandGrants.Read(actor, kernel).Single() == new Ff7NativeBattleCommandGrant(13, 1, 1, 1), "Duplicate Enemy Skill must grant a single native command from its first equipped copy.");
        Check(Ff7NativeBattleCommandGrants.ReadEnemySkills(actor, kernel).SequenceEqual(new byte[] { 0, 7, 8, 16, 23 }), "Enemy Skill must merge all 24 AP bits without duplicating known skills.");
        Equip(actor, 1, 1, 0xFFFFFF);
        Check(Ff7NativeBattleCommandGrants.ReadEnemySkills(actor, kernel).SequenceEqual(Enumerable.Range(0, 24).Select(id => (byte)id)), "A full Enemy Skill must expose all 24 bank arguments.");
    }

    private static void RankAndBackwardGrantSelection()
    {
        byte[] materia = Materia();
        Set(materia, 2, [1, 2, 3, 4], [5, 255, 7, 255, 11]);
        foreach ((uint ap, byte rank, byte command) in new (uint, byte, byte)[] { (0, 1, 5), (99, 1, 5), (100, 2, 5), (199, 2, 5), (200, 3, 7), (300, 4, 7), (400, 5, 11), (0xFFFFFF, 5, 11) })
        {
            Ff7CharacterState character = Character();
            Equip(character, 0, 2, ap);
            string before = JsonSerializer.Serialize(character);
            Ff7NativeBattleCommandGrant grant = Ff7NativeBattleCommandGrants.Read(character, [new(8, materia)]).Single();
            Check(grant == new Ff7NativeBattleCommandGrant(command, 2, rank, 0), "Command grant lost native AP rank, descendingFF fallback or source identity.");
            Check(before == JsonSerializer.Serialize(character), "Command projection mutated its source character.");
        }
        Set(materia, 2, [3, 65535, 2, 4], [5, 6, 7, 11, 12]);
        Ff7CharacterState irregular = Character();
        Equip(irregular, 0, 2, 200);
        Check(Ff7NativeBattleCommandGrants.Read(irregular, [new(8, materia)]).Single() is { Rank: 4, Command: 11 }, "Command ranks did not use the shared descending threshold scan over an interiorFFFF.");
    }

    private static void NativeOrderDedupAndSelectors()
    {
        byte[] materia = Materia();
        Set(materia, 2, [1, 65535, 65535, 65535], [11, 255, 255, 255, 255]);
        Set(materia, 3, [1, 65535, 65535, 65535], [11, 255, 255, 255, 255], 0xF6);
        Set(materia, 4, [65535, 65535, 65535, 65535], [6, 255, 255, 255, 255]);
        Set(materia, 5, [65535, 65535, 65535, 65535], [31, 255, 255, 255, 255], 0x19);
        Ff7CharacterState character = Character();
        Equip(character, 0, 3, 100);
        Equip(character, 1, 2, 0);
        Equip(character, 5, 5, 0);
        Equip(character, 15, 4, 0);
        IReadOnlyList<Ff7NativeBattleCommandGrant> grants = Ff7NativeBattleCommandGrants.Read(character, [new(8, materia)]);
        Check(grants.SequenceEqual(new Ff7NativeBattleCommandGrant[] { new(11, 3, 2, 0), new(6, 4, 1, 15) }), "Command grants were sorted, duplicated, high-nibble gated or projected from a different materia category.");
        Check(Ff7NativeBattleCommandGrants.Read(Character(), [new(8, materia)]).Count == 0, "Empty equipment invented a command grant.");
        Set(materia, 4, [65535, 65535, 65535, 65535], [255, 255, 255, 255, 255]);
        Ff7CharacterState emptyGrant = Character();
        Equip(emptyGrant, 0, 4, 0);
        Reject(emptyGrant, [new(8, materia)]);
    }

    private static void MalformedResourcesAreRejected()
    {
        Ff7CharacterState character = Character();
        Equip(character, 0, 2, 0);
        foreach ((ushort[] thresholds, byte[] commands) in new (ushort[], byte[])[]
        {
            ([1, 65535, 65535, 65535], [6, 32, 255, 255, 255])
        })
        {
            byte[] materia = Materia();
            Set(materia, 2, thresholds, commands);
            Reject(character, [new(8, materia)]);
        }
        Reject(character, []);
        Reject(character, [new(8, Materia()), new(8, Materia())]);
        Reject(character, [new(8, new byte[96 * 20 - 1])]);
        Reject(character with { NativeRecord = new byte[131] }, [new(8, Materia())]);
        Equip(character, 0, 96, 0);
        Reject(character, [new(8, Materia())]);
    }

    private static void OriginalSenseAndManipulate()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP original command grants: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7CharacterState character = Character();
        Equip(character, 0, 42, 0);
        Equip(character, 8, 37, 0);
        IReadOnlyList<Ff7NativeBattleCommandGrant> grants = Ff7NativeBattleCommandGrants.Read(character, kernel);
        Check(grants.SequenceEqual(new Ff7NativeBattleCommandGrant[] { new(0x0B, 42, 1, 0), new(6, 37, 1, 8) }), "Original Manipulate or Sense materia lost its native command or source slot.");
        EnemySkillLearning(installation, kernel);
        NativeMateriaCatalogTests.Run(installation, kernel);
        NativeMateriaDoubleCommandTests.Run(installation, kernel);
    }

    private static void EnemySkillLearning(Ff7Installation installation, IReadOnlyList<KernelSection> kernel)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7CharacterState[] members = basis.Progress.Characters.ToArray();
        members[0] = members[0] with { NativeRecord = members[0].NativeRecord.ToArray() };
        members[0].NativeRecord[28] = 3;
        members[0].NativeRecord[29] = 3;
        members[0].NativeRecord.AsSpan(64, 64).Fill(byte.MaxValue);
        Equip(members[0], 0, 44, 1);
        Equip(members[0], 1, 49, 0);
        Equip(members[0], 8, 44, 0x800000);
        Ff7Progress progress = basis.Progress with { Party = [0, 255, 255], Characters = members };
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 33);
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, systemMessages: messages, installation: installation);
        Ff7BattleSession original = Start();
        Ff7CharacterState empty = members[0] with { NativeRecord = members[0].NativeRecord.ToArray() };
        Equip(empty, 0, 44, 0);
        Equip(empty, 8, 44, 0);
        Ff7Progress untrained = progress with { Characters = [empty, .. members.Skip(1)] };
        Ff7BattleSnapshot ready = original.Capture();
        ready.Actors[0] = ready.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
        Ff7BattleSession blank = new(formation, untrained, kernel, modifiers, 1, snapshot: ready);
        Check(blank.PlayerMenuCommands(0).All(option => option.Command != Ff7BattleCommand.EnemySkill) && blank.PlayerMenuCommands(0).Any(option => option.Command == Ff7BattleCommand.Attack), "Empty copies must not publish an unusable skill command.");
        SceneBattleEnemy caster = original.Data.Enemies.First(enemy => enemy.Attacks.Any(attack => attack.AttackId == 0x52));
        SceneBattleAttack matra = original.Data.Attacks.Single(attack => attack.Id == 0x52);
        Ff7BattleQueuedCommand command = new(2, caster.FormationSlot + 4, 0x20, checked((ushort)matra.Slot), 1, matra.Id);
        Ff7BattleSnapshot opening = original.Capture();
        opening.Actors[0] = opening.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
        Ff7BattleSnapshot queued = opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, command) };
        Ff7BattleSession battle = Start(queued);
        Check(!HasMatraMagic(battle), "The two equipped copies must begin without Matra Magic.");
        AdvanceToHit(battle);
        Check(battle.Actors[0].LearnedEnemySkills == 1u << 10 && HasMatraMagic(battle), "An enemy contact must unlock Matra Magic immediately on the resident's next menu.");
        string learned = messages.FormatEnemySkillLearned(installation.KernelText.SpellNames[0x52]);
        Ff7BattleSnapshot contact = battle.Capture();
        Check(contact.Messages?.Pending.Count(entry => entry.Text == learned) == 1, "The learned-skill message must use the localized skill name once.");
        Ff7BattleSession restored = Start(contact);
        battle.Advance(waitForCommand: true);
        restored.Advance(waitForCommand: true);
        Check(HasMatraMagic(restored) && JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored.Capture()), "The first callback after restoring the learned skill changed its menu, message or state.");
        Ff7BattleSession disabled = Start(queued with { RequestFlags = 0x40 });
        AdvanceToHit(disabled);
        Check(disabled.Actors[0].LearnedEnemySkills == 0 && !HasMatraMagic(disabled), "The original training flag must suppress learning.");

        Ff7BattleSnapshot victory = contact with
        {
            Outcome = Ff7BattleOutcome.Victory,
            Action = null,
            Actors = contact.Actors.Select(actor => actor.Actor.Slot < 3 ? actor : actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } }).ToArray()
        };
        Ff7BattleSession winner = Start(victory);
        Ff7VictoryProjection result = winner.ProjectVictory(progress, 1);
        Check(result.Reward.AbilityPoints > 0 && result.Materia.Single().MateriaId == 49, "Only ordinary materia may earn victory AP.");
        Check(Mask(result.Progress, 0) == 0x401 && Mask(result.Progress, 8) == 0x800400, "Victory must add only newly learned bits to each copy, preserving their different starting skills.");
        Check(Mask(progress, 0) == 1 && Mask(progress, 8) == 0x800000 && ReferenceEquals(result.Progress, winner.ProjectVictory(result.Progress, 1).Progress), "Victory projection must not mutate progress or award the same battle twice.");
        Ff7Progress suppressed = Start(victory with { RequestFlags = 0x80 }).ProjectVictory(progress, 1).Progress;
        Ff7Progress escaped = Start(contact with { Outcome = Ff7BattleOutcome.Escaped, Action = null }).PublishVitals(progress);
        Check(Mask(suppressed, 0) == 1 && Mask(escaped, 8) == 0x800000, "Escaping or suppressing rewards must discard pending learning.");
        Ff7SessionSave saved = basis.Capture() with { Progress = result.Progress };
        using Ff7Session field = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(saved))!);
        Check(field.EquippedMateria(0).Single(socket => socket.Slot == 8).AbilityPoints == 0x800400 && Ff7NativeBattleCommandGrants.ReadEnemySkills(field.Progress.Characters[0], kernel).SequenceEqual(new byte[] { 0, 10, 23 }), "A restored field save must retain the individual skill masks and their merged command list.");

        static bool HasMatraMagic(Ff7BattleSession battle) => battle.Commands(0).Any(option => option is { Command: Ff7BattleCommand.EnemySkill, Argument: 10, Cost: 8 });

        static uint Mask(Ff7Progress value, int slot) => BinaryPrimitives.ReadUInt32LittleEndian(value.Characters[0].NativeRecord.AsSpan(64 + slot * 4)) >> 8;

        static void AdvanceToHit(Ff7BattleSession battle)
        {
            for (int tick = 0; tick < 120 && battle.LastHit is null; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Check(battle.LastHit is { Source: >= 4, Target: 0, AttackId: 0x52 }, "The original enemy must hit the equipped resident with Matra Magic.");
        }
    }

    private static Ff7CharacterState Character()
    {
        byte[] data = new byte[132];
        data.AsSpan(64, 64).Fill(255);
        return new(0, "Sample", 1, 0, 1, 1, data);
    }

    private static byte[] Materia()
    {
        byte[] data = new byte[96 * 20];
        for (int id = 0; id < 96; id++)
        {
            data.AsSpan(id * 20, 8).Fill(255);
            data.AsSpan(id * 20 + 14, 5).Fill(255);
        }
        return data;
    }

    private static void Set(byte[] materia, int id, ushort[] thresholds, byte[] grants, byte category = 0x16)
    {
        for (int index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(materia.AsSpan(id * 20 + index * 2), thresholds[index]);
        }
        materia[id * 20 + 13] = category;
        grants.CopyTo(materia, id * 20 + 14);
    }

    private static void Equip(Ff7CharacterState character, int slot, byte id, uint ap)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(character.NativeRecord.AsSpan(64 + slot * 4), id | (ap << 8));
    }

    private static void Reject(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        try
        {
            Ff7NativeBattleCommandGrants.Read(character, kernel);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Malformed native command grant data was accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
