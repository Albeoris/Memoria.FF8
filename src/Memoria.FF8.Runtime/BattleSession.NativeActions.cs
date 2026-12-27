using Memoria.Battle;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private BattleActionPresentation? resolvingNativeAction;
    private BattleNativeAction FindInstalledNativeAction(byte command, ushort id, byte? crisis = null)
    {
        return installedActions.FindNative(command, id, crisis) ?? throw new NotSupportedException($"Native command {command}/{id} does not identify one installed action for crisis {crisis}.");
    }

    private BattleNativeAction FindNativeCommandAction(BattleCombatant actor, byte command, ushort id, byte? crisis = null, BattleNativeCommandBinding? learnedBinding = null)
    {
        if (command is EngineGuardianAbilities.TauntCommand or EngineGuardianAbilities.SightUnseeingCommand && id == 0 && crisis is null)
        {
            BattleNativeCommandBinding binding = actor.NativeCommands.Single(choice => choice.Command == command);
            BattleNativeAction weapon = actor.NativeAttack ?? throw new InvalidOperationException("The selected command requires the user's weapon.");
            return weapon with
            {
                Command = command,
                DispatchCommand = 1,
                Name = binding.Name,
                ActionId = 0,
                HitCount = 1,
                TargetFlags = binding.TargetFlags,
                AttackType = 1,
                AttackFlags = 0,
                MagicId = 0,
                Formula = null,
                Extension = null,
                StatusAttack = 0,
                Statuses0 = 0,
                Statuses1 = 0
            };
        }
        if (command == 11 && id == 0)
        {
            return NativeDuelControl(actor, crisis ?? throw new InvalidDataException("Native Duel control requires its retained crisis BYTE."));
        }
        if (command == 0 && id == 5)
        {
            return NativeReturnDamageAction();
        }
        if (command == 0 && id == 8)
        {
            return NativePhoenixRevivalAction();
        }
        if (command == 0 && id is 2 or 4 or 6)
        {
            return NativePostActionEffect(id);
        }
        if (crisis is null && FindNativeCommandVariant(command, id, NativeBattleCommandVariantKind.WeaponAttack) is not null)
        {
            BattleNativeAction attack = actor.NativeAttack ?? throw new NotSupportedException("A native weapon command variant requires the equipped weapon and junction metadata.");
            BattleNativeCommandBinding? binding = learnedBinding ?? actor.NativeCommands.FirstOrDefault(candidate => candidate.Command == command);
            return attack with { Command = command, DispatchCommand = command, ActionId = id, Name = binding?.Name ?? definition.NativeCommandNames.ElementAtOrDefault(command) ?? attack.Name, TargetFlags = binding?.TargetFlags ?? attack.TargetFlags };
        }
        if (command == 38 && id == byte.MaxValue && crisis is null)
        {
            BattleNativeAction dance = FindInstalledNativeAction(240, 6);
            return dance with { Command = command, DispatchCommand = command, ActionId = id, TargetFlags = null };
        }
        if (command is 1 or 12 or 28 && id == 0)
        {
            if (GetGuardianForm(actor.Id) is { EntryCompleted: true } form)
            {
                BattleGuardianFormActionBinding formBinding = GetGuardianFormPhysicalBinding(form);
                BattleNativeAction physical = ResolveGuardianFormAction(form, formBinding).NativeAction!;
                BattleNativeCommandBinding? formCommand = learnedBinding ?? actor.NativeCommands.FirstOrDefault(candidate => candidate.Command == command);
                return physical with { Command = command, DispatchCommand = command, ActionId = id, TargetFlags = formCommand?.TargetFlags ?? physical.TargetFlags, Name = formCommand?.Name ?? formBinding.Name };
            }
            BattleNativeAction attack = actor.NativeAttack ?? throw new NotSupportedException("Native physical command requires its character-owned equipped weapon and junction metadata.");
            BattleNativeCommandBinding? binding = learnedBinding ?? actor.NativeCommands.FirstOrDefault(binding => binding.Command == command);
            string? name = binding?.Name ?? (command == 28 && HasRetainedReservedCommand(actor, command) ? definition.NativeCommandNames.ElementAtOrDefault(command) : null);
            return attack with { Command = command, DispatchCommand = command, Name = name ?? attack.Name, TargetFlags = binding?.TargetFlags ?? attack.TargetFlags };
        }
        return FindInstalledNativeAction(command, id, crisis);
    }

    private bool NativeAiRejectedEmptyTarget(byte? callback, BattleTargetRequest request)
    {
        return callback is not null && request.Selection is NativeBattleTargetRequestAdapter.DeferredOperands { IsEmpty: true } && nativeActionScratch.TargetUnavailableB0E == true;
    }

    private BattleCombatant? ReadOriginalAiAnchor(AiTargetSelection selection)
    {
        return selection.Request.OriginalProjection is { } projection ? ReadOriginalSelectedActor(projection.Operands, activeOnly: false) : null;
    }

    private static bool IsNativeRevive(BattleActionDefinition action)
    {
        return action.NativeAction?.AttackType is 5 or 6 || action.Effect == BattleActionEffect.Revive;
    }

    private bool ActionHasValidTarget(BattleTargetRequest request, BattleNativeGraphicCommand? graphic = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        return graphic is not null || (request.Selection switch
        {
            BattleTargetSelection.None => true,
            NativeBattleTargetRequestAdapter.DeferredOperands original => NativeBattleTargetRequestAdapter.IsOriginalSelectionAdmitted(
                original, ReadOriginalTargetOccupant, reference => IsBattleTargetEligible(FindTargetActor(reference)!, request),
                request.Replacement == BattleTargetReplacement.UseCurrentBattlePolicy && !nativeScriptState.DisableAutomaticTargetReplacement),
            _ => ResolveBattleTargets(request, sampleRandom: false).Length != 0
        });
    }

    private static void ValidateNativeActionContract(BattleNativeAction action)
    {
        action.Formula?.TargetMissingHpPower?.Validate();
        if (action.Extension is { } extension)
        {
            if (action.AttackType <= 36 || action.Formula is not null)
            {
                throw new InvalidDataException("A named damage extension must own a custom action record.");
            }
            extension.Validate();
        }
        if (action.PresentationOnly && (action.Command != 0 || action.ActionId != 9 || action.MagicId != 0 || action.AttackType != 0 || action.Power != 0 || action.HitCount != 1 || action.Element != 0 || action.Statuses0 != 0 || action.Statuses1 != 0 || action.AttackFlags != 3 || action.DamagePresentation != 0))
        {
            throw new InvalidDataException("A presentation-only action requires the empty native control command without damage, status or effect payloads.");
        }
        if (action.AttackType > 36 && action.Extension is null && action.Formula?.Damage != BattleActionDamageFormula.Magic)
        {
            throw new NotSupportedException($"Native action {action.Command}/{action.ActionId} attack type {action.AttackType} requires its original invocation or persistent effect owner.");
        }
        if (action.HitCount == 0 || action.RawRecord.IsDefault || action.SupplementalRecord.IsDefault)
        {
            throw new InvalidDataException("Native action lacks its effective hit count or source records.");
        }
    }

    private int? PrepareNativeMiniMog()
    {
        int? failure = ReadMiniMogFailure();
        if (failure is null && !TrySpendNativeMoogleGil(NativeMiniMogGilCost()))
        {
            throw new InvalidOperationException("MiniMog lost its available Gil before admission.");
        }
        return failure;
    }

    private int? ReadMiniMogFailure()
    {
        NativePocketStationState pocket = definition.NativePocketStation ?? throw new NotSupportedException("MiniMog requires the saved PocketStation block.");
        if (!NativeBattleMiniMogRules.IsAvailable(pocket, definition.ChocoboWorldMode, definition.ChocoboRewards))
        {
            return 72;
        }
        return ReadNativeMoogleGil() >= NativeMiniMogGilCost() ? null : 53;
    }

    private uint NativeMiniMogGilCost()
    {
        return NativeBattleMiniMogRules.GilCost(allies.Where(member => member.IsActive).Select(member => member.Level));
    }

    private void ResolveInstalledNativeHitCore(BattleCombatant actor, BattleCombatant recipient, BattleActionPresentation command, BattleActionDefinition action, BattleNativeAction native, int? hpCostAmount)
    {
        if (native.Command is EngineGuardianAbilities.TauntCommand or EngineGuardianAbilities.SightUnseeingCommand)
        {
            if (native.Command == EngineGuardianAbilities.TauntCommand || !HasStatus(actor, BattleStatusKind.Blind))
            {
                if (native.Command == EngineGuardianAbilities.TauntCommand && !recipient.IsPlayer && recipient.IsAlive)
                {
                    taunts[recipient.Id] = actor.Id;
                    Log("Taunt", actor.Id, recipient.Id, 0, $"{actor.Name} will intercept {recipient.Name}'s next attack.");
                }
                else
                {
                    Log("Miss", actor.Id, recipient.Id, 0, $"{actor.Name} is no longer blind.");
                }
                MarkNativeContactFlags(1, 0);
                SetNativeContactDamage(0);
                FinalizeNativeContactPresentation();
                NoteNativeContactCommit(recipient);
                RefreshNativePresentationStatus(recipient);
                return;
            }
            RemoveNativeStatuses(actor, 8, 0);
            RefreshNativePresentationStatus(actor);
        }
        if (native.PresentationOnly)
        {
            MarkNativeContactFlags(1, 0);
            SetNativeContactSequence(0);
            SetNativeContactDamage(0);
            FinalizeNativeContactPresentation();
            NoteNativeContactCommit(recipient);
            RefreshNativePresentationStatus(recipient);
            return;
        }
        if (native.Command == 241 && native.ActionId is 65530 or 65532)
        {
            SetNativeReflectionReactionHold(recipient, held: false);
            MarkNativeContactFlags(1, 0);
            FinalizeNativeContactPresentation();
            ApplyDamage(actor, recipient, 0, action.Name, publishDamage: false);
            if (native.ActionId == 65532)
            {
                BeginNativeContactSecondary(actor, 0, false);
                NativeContactWorking contact = nativeContactWorking!;
                contact.Secondary = contact.Secondary! with { Flags2 = 1 };
                ApplyDamage(recipient, actor, 0, action.Name, counterEligible: false, publishDamage: false);
                EndNativeContactSecondary();
            }
            return;
        }
        if (native.Command == 0 && native.ActionId == 9)
        {
            //48FE20's internal9 default has zero magnitude and DF5 suppresses action-memory/counter production.
            SetNativeContactDamage(0);
            FinalizeNativeContactPresentation();
            ApplyDamage(actor, recipient, 0, action.Name, counterEligible: false, publishDamage: false);
            return;
        }
        if (native.Command == 246 && native.ActionId == 43 && actor == recipient)
        {
            // 48FE20 case F6 sets KO and emits a zero-amount death contact through 494410.
            MarkNativeContactFlags(1, 0);
            recipient.NativeStatus0 |= 1;
            ApplyDamage(actor, recipient, 0, action.Name, counterEligible: false, publishDamage: false, cause: EncounterHpCause.DeathStatus);
            return;
        }
        if (ResolveNativeGraphicHit(actor, recipient, native) || ResolveNativePostActionHit(actor, recipient, native, hpCostAmount))
        {
            return;
        }
        if (native.AttackType > 36 && native.Extension is null && native.Formula is null)
        {
            throw new NotSupportedException($"Native attack type {native.AttackType} requires a selected action formula.");
        }
        if (native.UsesMagicDamageFormula || native.AttackType is 3 or 5 or 6 or 21)
        {
            SetNativeReflectionReactionHold(recipient, held: false);
        }
        if (TryResolveNativeReturnDamage(actor, recipient, command, native))
        {
            return;
        }
        //4922B0 removes Sleep/Confuse before its formula dispatch, including special attack types.
        if (nativeContactWorking is { } formulaContact)
        {
            formulaContact.FormulaStarted = true;
        }
        if (nativeContactWorking is { AttackClass: 0 })
        {
            RemoveNativeStatuses(recipient, 0, 0x4001);
        }
        BattleTechnique? technique = action.Ability == BattleAbility.Technique ? actor.Technique(action.Id) : null;
        if (technique is { Inspect: true } or { Theft: CombatTheft.Steal })
        {
            MarkNativeContactFlags(1, 0);
            if (technique.Inspect)
            {
                ResolveNativeScan(actor, recipient);
            }
            RecordNativeActionMemory(actor, recipient, command);
            SetNativeContactDamage(0);
            FinalizeNativeContactPresentation();
            return;
        }
        if (technique?.Meal is { } meal)
        {
            ResolveMeal(actor, recipient, meal, action.Name);
            return;
        }
        if (TryResolveNativeSpecialHit(actor, recipient, command, native))
        {
            return;
        }
        byte setupCommand = command.NativeQueuedCommand ?? native.Command;
        NativeBattleCommandVariant? weaponVariant = FindNativeWeaponVariant(command, native);
        if (weaponVariant is not null && native.Hit is byte hit)
        {
            native = native with { Hit = weaponVariant.ApplyHit(hit) };
        }
        NativeBattleWeaponSetupPowerRule? weaponSetup = FindWeaponSetupPower(actor, native, setupCommand);
        bool redirectedWeaponSetup = RedirectWeaponSetupAttackType(weaponSetup);
        if (redirectedWeaponSetup)
        {
            native = native with { AttackType = 10, Command = setupCommand };
            if (definition.NativeDamageStages?.GunbladeSharedPhysical is null)
            {
                PrepareRedirectedLegacyWeaponPresentation();
            }
        }
        if (native.AttackType == 24)
        {
            MarkNativeContactFlags(1, 0);
            ResolveMoogleDance(actor, recipient, command);
            return;
        }
        ushort saved = NativeSavedStatusBits(recipient);
        uint statuses = NativeBattleStatusBits(recipient);
        if (native.AttackType is 13 or 16)
        {
            ResolveNativeLevelChange(actor, recipient, command, native);
            return;
        }
        bool bypass = native.IgnoresImmunity;
        bool physical = native.UsesPhysicalDamageFormula;
        bool replacesInvincibility = !UsesDoubleStatusAlias && actor == recipient && (statuses & InvincibilityStatus) != 0 &&
            definition.AngelWingPolicy is { } policy && (policy.BlockedBattleStatusMask & InvincibilityStatus) != 0 && IsExpandedAngelWingLimit(native);
        uint contactStatuses = replacesInvincibility ? statuses & ~InvincibilityStatus : statuses;
        bool offensiveContactBlocked = NativeOffensiveContactBlocked(native, saved, contactStatuses);
        bool curative = native.AttackType is 3 or 4 or 5 or 6 or 21 or 25 or 32;
        if (native.Command is 243 or 248 or 251 or 253 && NativeGunbladeAttack.TriggerSucceeded(ReadGunbladeTiming(actor, command)))
        {
            //48FE20 publishes ADEbit2 before the type10 formula, including its immunity return and separate damage critical byte.
            MarkNativeContactFlags(0, 2);
        }
        if (physical && offensiveContactBlocked)
        {
            Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {recipient.Name} is immune.");
            return;
        }
        if (curative && (native.AttackType is not (5 or 6) || (saved & 0x40) == 0))
        {
            MarkNativeContactFlags(0, 1);
        }
        (int preparedPower, native) = PrepareNativeFormulaOperands(actor, native);
        CombatSpell? sourceSpell = action.Ability == BattleAbility.Magic ? actor.MagicPoints?.Spells.GetValueOrDefault(action.Id) : null;
        if (sourceSpell?.Contact is { } sourceContact)
        {
            if (sourceContact.Effect.Operation is CombatOperation.Damage or CombatOperation.Heal)
            {
                preparedPower = sourceContact.Power;
            }
            if (sourceContact.Effect.Conditions != CombatCondition.None && sourceContact.Effect.Operation == CombatOperation.Damage)
            {
                native = native with { StatusAttack = checked((byte)sourceContact.Chance) };
            }
        }
        int damage;
        byte statusChance = ResolveNativeStatusChance(actor, native);
        if (physical && UsesNativeWeaponJunctionSetup(native, native.Command) && definition.NativeWeaponDamage?.AttackStatus?.FirstOrDefault(rule => rule.Equipped.Matches(actor)) is { } statusRule)
        {
            native = statusRule.Apply(native, ref statusChance);
        }
        bool applyStatuses = true;
        if (native.AttackType is 5 or 6)
        {
            if ((saved & 0x40) != 0)
            {
                curative = false;
                //491940/4935A0 enter the complete491AD0 contract, including immunity before RNG/statuses.
                if (NativeMagicContactBlocked(native, saved, statuses))
                {
                    MarkNativeContactFlags(0, 4);
                    Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {recipient.Name} is immune.");
                    return;
                }
                (preparedPower, native, bool ignoreSpirit) = PrepareSharedMagicDispatch(actor, native, preparedPower, recipient.CurrentHp, recipient.MaximumHp);
                int spirit = ignoreSpirit ? 0 : NativeMagicDamageSpirit(recipient, saved, statuses);
                (int power, statusChance) = ResolveWeaponMagicPower(actor, native, preparedPower);
                int magic = definition.Tuning.HealingStat is { UseForZombieRevival: true } healing ? healing.ZombieRevivalMagic(actor.Magic, actor.Spirit) : actor.Magic;
                int rawDamage = CalculateSharedMagicFormula(actor, native, magic, spirit, preparedPower, power, NextRandomByte());
                RecordNativeReturnDamageBeforeMitigation(rawDamage, spirit, definition.NativeDamageStages?.MagicDefenseBase ?? 265);
                damage = ModifyNativeMagicDamage(recipient, native, rawDamage);
            }
            else if ((saved & 1) != 0 || recipient.CurrentHp == 0)
            {
                MarkNativeContactFlags(4, 1);
                byte fieldRules = definition.NativeFieldBattleRules ?? throw new NotSupportedException("Native revival requires the current field battle prohibition byte.");
                if ((fieldRules & 0x40) == 0)
                {
                    ApplyNativeActionStatuses(actor, recipient, native with { Statuses0 = 1, Statuses1 = 0 }, true);
                }
                else
                {
                    MarkNativeContactFlags(0, 4);
                }
                bool doubled = false;
                if (native.AttackType == 5 && native.Command is 4 or 13 && actor.IsPlayer)
                {
                    uint passiveFlags = actor.StatusPassiveFlags ?? throw new NotSupportedException("Native item revival requires the equipped character-ability flags.");
                    if ((passiveFlags & 2) != 0)
                    {
                        doubled = true;
                    }
                }
                int revived = RevivedHp(native, recipient.MaximumHp, doubled);
                SetNativeContactDamage(-revived);
                FinalizeNativeContactPresentation();
                StoreNativeHealing(recipient, 1);
                int diagnosticBeforeHp = recipient.CurrentHp;
                recipient.SetRecoveredHitPoints(revived);
                ObserveDiagnosticResolution("healing", actor, recipient, revived, diagnosticBeforeHp, recipient.CurrentHp);
                RecordNativeActionMemory(actor, recipient, command);
                Log("Healing", actor.Id, recipient.Id, revived, $"{action.Name}: {recipient.Name} revived.");
                DispatchNativeActionCounter(recipient);
                return;
            }
            else
            {
                MarkNativeContactFlags(0, 5);
                Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {recipient.Name} is not KO.");
                return;
            }
        }
        else if (physical)
        {
            NativeGunbladeSharedPhysical? shared = definition.NativeDamageStages?.GunbladeSharedPhysical;
            bool rollsCritical = native.AttackType != 10 || shared is not null;
            bool rollsPhysicalHit = rollsCritical || definition.NativeDamageStages?.GunbladeChecksAccuracy == true;
            if (rollsPhysicalHit && technique?.Contact?.AlwaysHits != true && !NativePhysicalActionHits(actor, recipient, native))
            {
                MarkNativeContactFlags(0, 4);
                Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {actor.Name} missed.");
                return;
            }
            bool canCrit = technique?.Damage == null && technique?.Contact?.Effect.Operation is null or CombatOperation.Damage;
            bool critical = canCrit && (technique?.Contact?.ForceCritical == true || rollsCritical && NativePhysicalCritical(actor, native));
            if (critical)
            {
                MarkNativeContactFlags(0, 2);
            }
            int vitality = ReadNativePhysicalVitality(recipient, native, native.AttackType == 10);
            int power = NativePhysicalFormulaPower(actor, recipient, native, preparedPower: preparedPower);
            (int percent, bool blocked) = native.AttackType == 7 ? ReadNativePercentageDamage(actor, recipient, native, preparedPower, action.Level) : default;
            if (blocked)
            {
                MarkNativeContactFlags(0, 4);
            }
            damage = native.AttackType switch
            {
                _ when technique?.Damage is { } formula => formula(TechniqueTargetFor(actor, recipient, native, action.RecipientCount, vitality)),
                _ when technique?.Contact is { DirectAmount: int amount } => amount,
                _ when native.Extension is { } extension => ExtensionDamage(extension, actor, recipient, preparedPower, vitality),
                7 => percent,
                18 => NativeKamikazeDamage(actor),
                10 when redirectedWeaponSetup => ResolveRedirectedWeaponDamage(actor, recipient, native, vitality, power),
                34 when !UsesSelectedOrdinaryPhysicalDispatch(native) => recipient.IsPlayer ? preparedPower * recipient.NativeKillCount : 0,
                10 or 34 or 36 when native.AttackType == 10 || UsesSelectedTriggerTiming(native) => ReadTriggeredGunbladeDamage(actor, recipient, native.Command, vitality, power, ResolveGunbladeTiming(actor, recipient, command), NextRandomByte, retainSelector: native.AttackType == 10),
                _ => CalculateNativePhysicalDamage(actor, native, vitality, power, NextRandomByte())
            };
            if (native.AttackType is 1 or 9 or 36)
            {
                int recorded = unchecked(damage * (critical ? 2 : 1) * ((statuses & 0x800000) != 0 ? 2 : 1));
                RecordNativeReturnDamageBeforeMitigation(recorded, vitality, definition.NativeDamageStages?.PhysicalDefenseBase ?? 265);
            }
            if (nativeContactWorking is { } physicalContact)
            {
                physicalContact.ProtectMitigatesDamage = true;
            }
            if ((statuses & 0x20) != 0)
            {
                if (damage != 0)
                {
                    MarkNativeContactFlags(0x10, 0);
                    SpendMitigationCharge(recipient, NativeStatusId.Protect);
                }
                damage = definition.NativeDamageStages?.ProtectScale?.Apply(damage) ?? (damage >> 1);
            }
            if ((statuses & 0x800000) != 0)
            {
                damage *= 2;
            }
            if (critical)
            {
                damage = shared?.ScaleCritical(damage, native.Command) ?? damage * 2;
            }
            if (NativePhysicalZombieMitigation(actor, saved))
            {
                damage >>= 1;
            }
            damage = ModifyNativeElement(recipient, native, damage, true, NativePhysicalElementPercent(actor, native));
        }
        else
        {
            int spirit = native.AttackType is 15 or 22 ? 0 : NativeMagicDamageSpirit(recipient, saved, statuses);
            bool magic = native.UsesMagicDamageFormula;
            bool magicCure = native.AttackType is 3 or 21;
            bool earthImmune = native.HasEarthElement && HasNativeFloat(statuses);
            if (offensiveContactBlocked || magicCure && !bypass && ((saved & 1) != 0 || (statuses & 0x200000) != 0 || earthImmune))
            {
                if (magic || magicCure)
                {
                    MarkNativeContactFlags(0, 4);
                }
                Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {recipient.Name} is immune.");
                return;
            }
            if (magic)
            {
                (preparedPower, native, bool ignoreSpirit) = PrepareSharedMagicDispatch(actor, native, preparedPower, recipient.CurrentHp, recipient.MaximumHp);
                if (ignoreSpirit)
                {
                    spirit = 0;
                }
                statusChance = ResolveNativeStatusChance(actor, native);
            }
            switch (native.AttackType)
            {
                case var _ when technique?.Damage is { } formula:
                    damage = formula(TechniqueTargetFor(actor, recipient, native, action.RecipientCount, spirit));
                    break;
                case var _ when technique?.Contact is { DirectAmount: int amount }:
                    damage = amount;
                    break;
                case > 36 when native.Extension is { } extension:
                    damage = ExtensionDamage(extension, actor, recipient, preparedPower);
                    break;
                case 0:
                case 12:
                case 14:
                case 30 when native.Formula is null:
                case 31 when native.Formula is null:
                    MarkNativeContactFlags(1, 0);
                    damage = 0;
                    applyStatuses = false;
                    if (native.AttackType == 12)
                    {
                        ResolveNativeScan(actor, recipient);
                    }
                    break;
                case 3:
                    damage = -CalculateNativeCure(actor, preparedPower, NextRandomByte());
                    break;
                case 4:
                case 25:
                case 32:
                    if ((native.Hit ?? 255) <= NextRandomByte() % 100 + 1)
                    {
                        MarkNativeContactFlags(0, 4);
                        Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: {recipient.Name} was unaffected.");
                        return;
                    }
                    damage = native.AttackType == 32 ? (int)(-(long)NativePercentageHealingPower(actor, preparedPower) * recipient.MaximumHp / 16) : native.AttackType == 25 ? -MissingHpHealing(actor, recipient, preparedPower) : -50 * preparedPower;
                    if ((native.AttackFlags & 3) == 2 && (actor.IsPlayer))
                    {
                        uint passiveFlags = actor.StatusPassiveFlags ?? throw new NotSupportedException("Native item healing requires the equipped character-ability flags.");
                        if ((passiveFlags & 2) != 0)
                        {
                            damage *= 2;
                        }
                    }
                    applyStatuses = native.StatusAttack > NextRandomByte() % 100 + 1;
                    break;
                case 21:
                    damage = (int)(-(long)preparedPower * recipient.MaximumHp / 16);
                    break;
                case 8:
                case 20:
                    (damage, bool blocked) = ReadNativePercentageDamage(actor, recipient, native, preparedPower, action.Level, sourceSpell?.Contact ?? technique?.Contact);
                    if (blocked)
                    {
                        MarkNativeContactFlags(0, 4);
                    }
                    break;
                case 11:
                case 15:
                    damage = NativeBattleDamage.GuardianForce(spirit, preparedPower, action.Level, native.LevelModifier ?? 0, native.PowerModifier ?? 0, action.DamagePercent, NextRandomByte(), native.Command == 254 ? nativeActionScratch.GuardianBoostPercent ?? throw new NotSupportedException("Native GF formula lacks its4850A0 Boost byte.") : 100, definition.NativeDamageStages?.DamageVarianceRadius);
                    break;
                case 26:
                    if (recipient.Level % (native.Hit ?? 255) != 0)
                    {
                        MarkNativeContactFlags(0, 4);
                        Log("Miss", actor.Id, recipient.Id, 0, $"{action.Name}: level condition failed.");
                        return;
                    }
                    goto default;
                case 27:
                    applyStatuses = false;
                    damage = 100 * preparedPower - (native.Hit ?? 255);
                    break;
                case 28:
                    applyStatuses = false;
                    damage = Math.Max(0, recipient.CurrentHp - 1);
                    break;
                case 29:
                    applyStatuses = false;
                    damage = CalculateNativeFixedSummonDamage(preparedPower, action.Level);
                    break;
                case 35:
                    applyStatuses = false;
                    damage = 1;
                    break;
                case 33:
                    uint counter = definition.NativeElapsedCounter ?? throw new NotSupportedException("Native attack type33 requires its field elapsed counter DWORD at battle entry.");
                    damage = CalculateElapsedMagicDamage(actor, preparedPower, counter);
                    break;
                default:
                    (int power, statusChance) = ResolveWeaponMagicPower(actor, native, preparedPower);
                    damage = CalculateSharedMagicFormula(actor, native, actor.Magic, spirit, preparedPower, power, NextRandomByte());
                    RecordNativeReturnDamageBeforeMitigation(damage, spirit, definition.NativeDamageStages?.MagicDefenseBase ?? 265);
                    break;
            }
            if (curative)
            {
                if (native.AttackType is 3 or 21 && (statuses & 0x40) != 0 && definition.NativeDamagePreparation?.IgnoreCurativeShell != true)
                {
                    if (damage != 0)
                    {
                        MarkNativeContactFlags(0x20, 0);
                    }
                    damage >>= 1;
                }
                if ((saved & 4) != 0 && native.AttackType is 3 or 21)
                {
                    damage = 0;
                }
                if ((saved & 0x40) != 0)
                {
                    damage = -damage;
                }
            }
            else if (magic)
            {
                damage = ModifyNativeMagicDamage(recipient, native, damage);
            }
        }
        if (sourceSpell?.ScaleDamage is { } scale)
        {
            damage = scale(damage, actor.MagicPoints!.Repeats(action.Id), command.TargetRequest.Selection is BattleTargetSelection.SideGroup);
        }
        if (technique?.ScaleDamage is { } scaleTechnique)
        {
            damage = scaleTechnique(damage, action.RecipientCount > 1);
        }
        if (physical || native.UsesMagicDamageFormula)
        {
            damage = recipient.SourceDefinition.Modifiers.Incoming(damage);
        }
        bool drainFormula = physical || native.UsesMagicDamageFormula || native.AttackType is 5 or 6 && !curative;
        int? drainDamage = null;
        bool drainHealing = false;
        if (drainFormula && native.DrainsHitPoints)
        {
            //48F600/491AD0 resolve the secondary half before statuses and primary commitment modifiers.
            int percent = native.StatusAttack - GetNativeStatusResistance(recipient, 23);
            long signedDrain = percent <= 0 ? 0 : -(long)damage * percent / 100;
            if (((NativeSavedStatusBits(actor) ^ saved) & 0x40) != 0)
            {
                signedDrain = -signedDrain;
            }
            drainHealing = percent <= 0 || signedDrain < 0;
            drainDamage = checked((int)Math.Min(9_999, Math.Abs(signedDrain)));
        }
        if (applyStatuses)
        {
            if (recipient.NativeRemainingHits is null or 0 && !curative
                && (physical || native.UsesMagicDamageFormula || native.AttackType is 5 or 6)
                && native.Formula?.Statuses != BattleActionStatusOperation.Remove)
            {
                ApplyActionFatigue(actor, command, native, physical);
            }
            if (native.Formula?.Statuses == BattleActionStatusOperation.Remove)
            {
                if (recipient.NativeRemainingHits is null or 0)
                {
                    ApplyNativeActionStatuses(actor, recipient, native with { StatusAttack = statusChance }, cure: true);
                }
                // The removal callback returns zero to the shared magic contact. Zero power marks ADE bit 2.
                if (preparedPower == 0)
                {
                    MarkNativeContactFlags(0, 4);
                }
            }
            else
            {
                ApplyNativeActionStatuses(actor, recipient, native with { Statuses1 = native.AppliedBattleStatuses, StatusAttack = statusChance }, curative);
                if (!curative && (physical || native.UsesMagicDamageFormula) && definition.Tuning.ShowStatusImmunityFeedback && nativeContactWorking is { } contact)
                {
                    uint requested = physical ? native.Statuses1 : native.Statuses1 & ~0x8000u;
                    contact.ImmuneStatusIndex = NativeBattleStatusImmunity.Select(recipient.NativeStatusResistances, native.Statuses0, requested, statusChance);
                }
            }
            if (replacesInvincibility && HasNativeAngelWing(recipient))
            {
                RemoveNativeStatuses(recipient, 0, InvincibilityStatus, preservePermanent: false);
            }
        }
        if (!curative && (native.UsesMagicDamageFormula || native.AttackType is 5 or 6))
        {
            damage = ApplyNativeLevelMatchedMagicDamage(actor, recipient, command.NativeQueuedCommand ?? native.Command, statusChance, damage);
        }
        if (command.DrawCast)
        {
            damage = NativeBattleDrawRules.ScaleCast(damage, () => (byte)NextRandomByte(), definition.DrawPolicy?.Cast);
        }
        if (native.Command is 1 or 12 or 28 or 243 or 248 or 251 or 253 && actor.IsBerserk && technique?.Damage == null)
        {
            damage = damage * 3 >> 1;
        }
        if (native.Command is 28 or 243)
        {
            damage *= definition.NativeDamageStages?.DarksideMultiplier ?? NativeBattleOrdinaryCommandRules.DarksideMultiplier;
        }
        if (ReadNativeAttackRandomBonus(actor, native) is { } randomBonus)
        {
            damage = randomBonus.AddToSignedAmount(damage, NextRandomByte());
        }
        if (native.Command == EngineGuardianAbilities.SightUnseeingCommand)
        {
            damage = checked(damage * 2);
        }
        if (weaponVariant is not null)
        {
            damage = weaponVariant.ApplyDamage(damage);
        }
        damage = ApplyFinalStatusDamageMultiplier(actor, native, damage, stockAngelWingMultiplies: definition.AngelWingPolicy is null || !curative);
        if (nativeContactWorking is { CoverSource: not null })
        {
            damage = ApplyNativeCoverScale(actor, damage);
        }
        int maximum = NativeBattleDamage.HitPointLimit(native.AttackFlags);
        int damageLimit = actor.IsPlayer && command.Ability == BattleAbility.GuardianForce && action.Ability == BattleAbility.GuardianForce &&
            native.Command == 254 && (native.SummonEffect is not null || native.KernelSection == 2 && native.KernelIndex == action.Id) && native.ActionId == action.Id + 64 &&
            action.GuardianForceSummonDamageLimit is int summonLimit
            ? summonLimit
            : NativePrimaryDamageLimit(native.AttackFlags);
        damage = Math.Clamp(damage, -maximum, damageLimit);
        SetNativeContactDamage(damage);
        FinalizeNativeContactPresentation();
        if (damage > 0 && recipient.GuardianFormVitals is not null && native is { Command: 8, KernelSection: 3, KernelIndex: 335, ActionId: 335 })
        {
            // Original anti-GF contact keeps its fixed-damage presentation while defeating the bound GF.
            damage = Math.Max(damage, recipient.CurrentHp);
        }
        bool deathStatus = (NativeSavedStatusBits(recipient) & 1) != 0 && recipient.CurrentHp > 0;
        if (deathStatus || native is { Command: 254, SplitOnDefeat: true } && !recipient.IsPlayer &&
            definition.MagicVitals?.GetGuardianDefinition(action.Id)?.FinishBelowOrEqualPercent is int threshold &&
            GuardianBattleRules.CanFinish(recipient.CurrentHp, recipient.MaximumHp, damage, threshold, GetNativeStatusResistance(recipient, 24)))
        {
            damage = recipient.CurrentHp;
        }
        var absorb = native.Command == 2 ? sourceSpell?.AbsorbHp : technique?.AbsorbHp;
        if (drainDamage is null && absorb != null)
        {
            int recovered = absorb(damage, recipient.CurrentHp);
            if (recovered != 0)
            {
                drainDamage = Math.Abs(recovered);
                drainHealing = recovered > 0;
            }
        }
        RecordNativeActionMemory(actor, recipient, command);
        if (damage >= 0)
        {
            ApplyDamage(actor, recipient, damage, action.Name, bypassDamageLimit: true, cause: deathStatus ? EncounterHpCause.DeathStatus : EncounterHpCause.Damage);
        }
        else
        {
            ApplyHealing(recipient, -damage, action.Name);
            DispatchNativeActionCounter(recipient);
        }
        if (drainDamage is int drain)
        {
            BeginNativeContactSecondary(actor, drain, drainHealing);
            if (!drainHealing)
            {
                ApplyDamage(recipient, actor, drain, action.Name, counterEligible: false, publishDamage: drain > 0, bypassDamageLimit: true);
            }
            else
            {
                ApplyHealing(actor, drain, action.Name);
            }
            EndNativeContactSecondary();
        }
    }

    private int NativePrimaryDamageLimit(byte attackFlags)
    {
        return NativeBattleDamage.PrimaryHitPointLimit(attackFlags, definition.NativePrimaryDamageLimit, definition.Tuning.MaximumDamage);
    }

    private NativeBattleWeaponRandomBonus? ReadNativeAttackRandomBonus(BattleCombatant actor, BattleNativeAction? action)
    {
        return action is { Command: 1, KernelSection: 4, UsesPhysicalDamageFormula: true }
            ? definition.NativeWeaponDamage?.AttackRandomBonus?.FirstOrDefault(rule => rule.Equipped.Matches(actor))
            : null;
    }

    private int PhysicalTargetLuck(BattleCombatant target)
    {
        return definition.FormulaRules?.Evasion?.IgnoreTargetLuck == true ? 0 : target.Luck;
    }

    private int ApplyNativeCoverScale(BattleCombatant attacker, int amount)
    {
        if (definition.FormulaRules?.Cover is { } rule)
        {
            return Math.Sign(amount) * BattleExpression.Evaluate(rule.Damage, new(Amount: Math.Abs(amount)));
        }
        BattleDamageShiftScale? scale = definition.NativeWeaponDamage?.CoveredAttackScale?.FirstOrDefault(rule => rule.Equipped.Matches(attacker))?.Scale ?? definition.NativeDamageStages?.CoverScale;
        return scale is null ? amount / 2 : Math.Sign(amount) * scale.Apply(Math.Abs(amount));
    }

    private int ApplyFinalStatusDamageMultiplier(BattleCombatant actor, BattleNativeAction? action, int amount, bool stockAngelWingMultiplies = true)
    {
        if (HasNativeAngelWing(actor) && NativeBattleAngelWingRules.DamageMultiplier(action, definition.NativeDamageStages, stockAngelWingMultiplies) is int multiplier)
        {
            return amount * multiplier;
        }
        if (definition.NativeDamageStages?.StatusActionDamageMultiplier is { } rule && action?.Command == rule.Command && action.ActionId == rule.Action &&
            (NativeBattleStatusBits(actor) & rule.RequiredBattleStatus) != 0)
        {
            return amount * rule.Multiplier;
        }
        return amount;
    }

    private bool UsesSelectedOrdinaryPhysicalDispatch(BattleNativeAction native)
    {
        return definition.NativeDamageStages?.GunbladeSharedPhysical is not null && NativeGunbladeSharedPhysical.UsesOrdinaryDispatch(native.Command);
    }

    private bool UsesSelectedTriggerTiming(BattleNativeAction native)
    {
        return UsesSelectedOrdinaryPhysicalDispatch(native) && NativeGunbladeSharedPhysical.UsesTriggerTiming(native.Command);
    }

    private int ReadNativePhysicalVitality(BattleCombatant target, BattleNativeAction? native, bool gunblade = false)
    {
        const uint Vit0 = 0x1000000;
        if (gunblade && definition.NativeDamageStages is { GunbladeSharedPhysical: null, LegacyGunbladeVitalityShift: int shift } && (NativeBattleStatusBits(target) & Vit0) != 0)
        {
            return EffectiveStat(target, BattleStatId.Vitality, NativeSavedStatusBits(target), NativeBattleStatusBits(target) & ~Vit0) >> shift;
        }
        return native is { AttackType: 36 } && !UsesSelectedOrdinaryPhysicalDispatch(native) ? 0 : EffectiveStat(target, BattleStatId.Vitality);
    }

    private int ReadTriggeredGunbladeDamage(BattleCombatant actor, BattleCombatant target, byte command, int vitality, int power, short timing, Func<int> draw, bool retainSelector)
    {
        if (retainSelector && definition.NativeDamageStages?.GunbladeSharedPhysical is not null && WeaponSetupMemory.UsesSharedSelectorFallback)
        {
            return target.RequireNativeActorIndex();
        }
        return CalculateNativeGunbladeDamage(actor, command, vitality, power, draw(), timing);
    }

    private int CalculateNativeGunbladeDamage(BattleCombatant actor, byte command, int vitality, int power, int randomByte, short timing)
    {
        int strength = EffectiveStat(actor, BattleStatId.Strength);
        NativeBattleDamageStages? stages = definition.NativeDamageStages;
        if (stages?.GunbladeSharedPhysical is not { } shared)
        {
            return NativeGunbladeAttack.Damage(strength, vitality, power, randomByte, timing, stages?.LegacyGunbladeTimingBase ?? 2, null, stages?.PhysicalDefenseBase ?? 265, stages?.DamageVarianceRadius);
        }
        int? randomBase = ReadSharedPhysicalRandomBase(actor);
        return NativeGunbladeSharedPhysical.UsesTriggerTiming(command)
            ? NativeGunbladeAttack.Damage(strength, vitality, power, randomByte, timing, shared.TimingBase, randomBase, stages.PhysicalDefenseBase ?? 265, stages.DamageVarianceRadius)
            : NativeBattleDamage.Physical(strength, vitality, power, randomByte, randomBase: randomBase, defenseBase: stages.PhysicalDefenseBase ?? 265, varianceRadius: stages.DamageVarianceRadius);
    }

    private int NativeKamikazeDamage(BattleCombatant actor)
    {
        return (definition.NativeDamageStages?.KamikazeMaxHpMultiplier ?? NativeBattleOrdinaryCommandRules.KamikazeMultiplier) * actor.MaximumHp;
    }

    private bool HasNativePartyAura(BattleCombatant actor)
    {
        return actor.IsPlayer && actor.NativeActorIndex is >= 0 and < 3 && (NativeBattleStatusBits(actor) & 0x100) != 0;
    }

    private int? ReadSharedPhysicalRandomBase(BattleCombatant actor)
    {
        return HasNativePartyAura(actor) ? definition.NativeDamageStages?.SharedPhysicalAuraRandomBase : null;
    }

    private int CalculateNativePhysicalDamage(BattleCombatant actor, BattleNativeAction? native, int vitality, int power, int randomByte)
    {
        bool partyAura = HasNativePartyAura(actor);
        int powerPercent = partyAura && (native is null || native.AttackType is 1 or 9) ? definition.NativeDamageStages?.PhysicalAuraPowerPercent ?? 100 : 100;
        int? randomBase = native?.AttackType is 34 or 36 ? ReadSharedPhysicalRandomBase(actor) : null;
        return NativeBattleDamage.Physical(EffectiveStat(actor, BattleStatId.Strength), vitality, power, randomByte, powerPercent, randomBase, definition.NativeDamageStages?.PhysicalDefenseBase ?? 265, definition.NativeDamageStages?.DamageVarianceRadius);
    }

    private bool NativePhysicalActionHits(BattleCombatant actor, BattleCombatant recipient, BattleNativeAction native)
    {
        int hit = actor.SourceDefinition.Modifiers.Accuracy(native.Hit ?? 255);
        uint targetStatus = NativeBattleStatusBits(recipient);
        bool checkMaximumHit = definition.NativeDamageStages?.MaximumHitChecksAccuracy == true;
        int draw = NativeBattleDamage.GuaranteesPhysicalHit(hit, targetStatus, checkMaximumHit) ? 0 : NextRandomByte();
        return NativeBattleDamage.PhysicalHits(hit, actor.Luck, recipient.Evasion, PhysicalTargetLuck(recipient), NativeSavedStatusBits(actor), targetStatus, draw, checkMaximumHit);
    }

    private bool NativePhysicalCritical(BattleCombatant actor, BattleNativeAction native)
    {
        int roll = NextRandomByte();
        if (!actor.IsPlayer && definition.StatusTimingPolicy?.EnemyCriticalStatusMask is uint mask && (NativeBattleStatusBits(actor) & mask) != 0)
        {
            return true;
        }
        return NativeBattleDamage.PhysicalCritical(native.Critical.GetValueOrDefault(), actor.Luck, roll);
    }

    private bool NativePhysicalZombieMitigation(BattleCombatant actor, ushort targetSavedStatus)
    {
        return (targetSavedStatus & 0x40) != 0 && definition.NativeWeaponDamage?.IgnorePhysicalZombieMitigation?.Any(rule => rule.Matches(actor)) != true;
    }

    private int NativePhysicalFormulaPower(BattleCombatant actor, BattleCombatant target, BattleNativeAction action, byte? previewCommand = null, int? preparedPower = null)
    {
        int basePower = preparedPower ?? PrepareNativeFormulaOperands(actor, action).Power;
        if (actor.Gauge is { } gauge && actor.SourceDefinition.GaugeRules?.WeaponPower is { } weaponPower && action.Command == 1)
        {
            basePower = weaponPower(gauge, GaugeConditions(actor), basePower);
        }
        byte command = previewCommand ?? action.Command;
        if (FindWeaponSetupPower(actor, action, command) is { } setup)
        {
            basePower += ReadWeaponSetupPower(actor, target, setup);
        }
        bool trigger = command is 243 or 248 or 251 or 253;
        NativeBattleWeaponPhysicalPowerRule[]? rules = trigger ? definition.NativeWeaponDamage?.PhysicalTriggerPower : definition.NativeWeaponDamage?.PhysicalBasePower;
        if (rules is null)
        {
            return basePower;
        }
        byte contactClass = trigger ? (byte)0 : action.KernelSection switch
        {
            4 => action.Critical.GetValueOrDefault(),
            21 => action.ElementPercent.GetValueOrDefault(),
            _ => (byte)0
        };
        uint statuses = NativeBattleStatusBits(target);
        NativeBattleWeaponPhysicalPowerRule? rule = rules.FirstOrDefault(candidate => candidate.Matches(actor, target, command, contactClass, statuses));
        return basePower + (rule?.AddPower ?? 0);
    }

    private (int Power, byte StatusChance) ResolveWeaponMagicPower(BattleCombatant actor, BattleNativeAction action, int? preparedPower = null)
    {
        if (preparedPower is null)
        {
            (preparedPower, action) = PrepareNativeFormulaOperands(actor, action);
        }
        NativeBattleWeaponMagicPowerRule? rule = definition.NativeWeaponDamage?.MagicBasePower?.FirstOrDefault(candidate => candidate.Matches(actor, action));
        return (preparedPower.Value + (rule?.AddPower ?? 0), rule?.StatusChance ?? ResolveNativeStatusChance(actor, action));
    }

    private byte NativePhysicalElementPercent(BattleCombatant actor, BattleNativeAction action, byte? previewCommand = null)
    {
        int percent = action.ElementPercent.GetValueOrDefault();
        byte command = previewCommand ?? action.Command;
        if (!UsesNativeWeaponJunctionSetup(action, command) || action.Element == 0)
        {
            return (byte)percent;
        }
        if (definition.NativeDamageStages?.GuardianElementAttack is { } guardians)
        {
            percent += guardians.Where(rule => (action.Element & rule.Element) != 0 && GuardianForceIsAssignedToActor(actor, rule.GuardianForce)).Sum(rule => rule.AddPercent);
        }
        NativeBattleWeaponElementAttackRule? weapon = definition.NativeWeaponDamage?.PhysicalElementAttack?.FirstOrDefault(rule => (action.Element & rule.Element) != 0 && rule.Equipped.Matches(actor));
        // 4903BF's command setup publishes the adjusted byte before 48F600 consumes it.
        return unchecked((byte)(percent + (weapon?.AddPercent ?? 0)));
    }

    private bool UsesNativeWeaponJunctionSetup(BattleNativeAction action, byte command)
    {
        return action.KernelSection == 4 && (command is 1 or 12 or 28 or 243 or 248 or 253 || UsesNativeWeaponVariant(command));
    }

    private int CalculateNativeCure(BattleCombatant actor, int power, int randomByte)
    {
        if (power != 0 && definition.NativeDamageStages?.GuardianCurePower is { } rules)
        {
            power += rules.Where(rule => GuardianForceIsAssignedToActor(actor, rule.GuardianForce)).Sum(rule => rule.AddPower);
        }
        if (definition.Tuning.HealingStat is { } healing)
        {
            return (int)((long)healing.CureBase(actor.Magic, actor.Spirit, power) * NativeBattleDamage.VarianceNumerator(randomByte, definition.NativeDamageStages?.DamageVarianceRadius) / 256);
        }
        return NativeBattleDamage.Cure(actor.Magic, power, randomByte, definition.NativeDamageStages?.DamageVarianceRadius);
    }

    private int ReadGuardianWeaponPower(BattleCombatant actor, BattleNativeAction action)
    {
        int power = action.Power;
        if (definition.NativeDamageStages?.GuardianActionPower is { } rules)
        {
            power += rules.Where(rule => action.Command == rule.Command && action.KernelSection == rule.KernelSection && (action.Element & rule.ElementMask) != 0 && GuardianForceIsAssignedToActor(actor, rule.GuardianForce)).Sum(rule => rule.AddPower);
        }
        return power;
    }

    private int NativeMagicDamageSpirit(BattleCombatant target, ushort saved, uint statuses)
    {
        if (definition.NativeDamageStages?.Vit0SpiritShift is int shift && (statuses & NativeBattleParameterRules.DefenseReductionStatus) != 0)
        {
            return EffectiveStat(target, BattleStatId.Spirit, saved, statuses & ~NativeBattleParameterRules.DefenseReductionStatus) >> shift;
        }
        return EffectiveStat(target, BattleStatId.Spirit, saved, statuses);
    }

    private int ModifyNativeMagicDamage(BattleCombatant recipient, BattleNativeAction native, int damage)
    {
        uint statuses = NativeBattleStatusBits(recipient);
        if ((native.AttackFlags & 3) == 1 && damage != 0)
        {
            if (nativeContactWorking is { } contact)
            {
                contact.ShellMitigatesDamage = true;
            }
            if ((statuses & 0x40) != 0)
            {
                MarkNativeContactFlags(0x20, 0);
                SpendMitigationCharge(recipient, NativeStatusId.Shell);
            }
        }
        return ApplySharedMagicTargetDefense(recipient, native, damage, statuses);
    }

    private int ModifyNativeElement(BattleCombatant recipient, BattleNativeAction native, int damage, bool physical, byte? physicalPercent = null)
    {
        if (native.Element == 0)
        {
            return damage;
        }
        int defense = ReadAttackElementDefense(recipient, native.Element, physical);
        return NativeBattleDamage.Element(damage, native.Element, defense, physical, physicalPercent ?? native.ElementPercent.GetValueOrDefault());
    }

    private byte SelectAttackElements(byte mask)
    {
        return definition.NativeDamageStages?.AverageElementDefense == true ? mask : (byte)(mask & -mask);
    }

    private int ReadAttackElementDefense(BattleCombatant target, byte mask, bool physical)
    {
        uint elements = SelectAttackElements(mask);
        int count = System.Numerics.BitOperations.PopCount(elements);
        int total = 0;
        while (elements != 0)
        {
            int index = System.Numerics.BitOperations.TrailingZeroCount(elements);
            total += physical ? EffectiveNativeElementDefense(target, index) : ReadNativeMagicElementDefense(target, index);
            elements &= elements - 1;
        }
        return total / count;
    }

    private static int EffectiveNativeElementDefense(BattleCombatant target, int element)
    {
        return element == 7 && (NativeSavedStatusBits(target) & 0x40) != 0 ? 700 : target.ElementDefenseAt(element);
    }

    private static bool HasNativeFloat(uint battleStatuses) => (battleStatuses & 0x2000) != 0;

    private bool NativeMagicContactBlocked(BattleNativeAction native, ushort saved, uint statuses)
    {
        return !native.IgnoresImmunity && ((saved & 5) != 0 || (statuses & (0x200000 | ActiveInvincibilityMask)) != 0 || native.HasEarthElement && HasNativeFloat(statuses));
    }

    private bool NativeOffensiveContactBlocked(BattleNativeAction native, ushort saved, uint statuses)
    {
        if (native.UsesPhysicalDamageFormula)
        {
            return !native.IgnoresImmunity && ((saved & 4) != 0 || (statuses & (0x180000 | ActiveInvincibilityMask)) != 0);
        }
        if (native.UsesMagicDamageFormula)
        {
            return NativeMagicContactBlocked(native, saved, statuses);
        }
        return native.UsesFixedDamageFormula && ((saved & 4) != 0 || (statuses & ActiveInvincibilityMask) != 0);
    }


    private void DispatchNativeActionCounter(BattleCombatant recipient)
    {
        NoteNativeContactCommit(recipient);
        if (recipient.IsPlayer || recipient.NativeAi is not null)
        {
            QueueNativeReaction(recipient, 2);
            if (!recipient.IsPlayer && NativeImmediateCounterAllowed(recipient) && (recipient.NativeCombatantFlags & 0x10) != 0)
            {
                RunNativeAi(recipient, 4);
            }
        }
        RefreshNativePresentationStatus(recipient);
    }
}
