using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static readonly ImmutableArray<GuardianEffect> RosterEffectCatalog = Enum.GetValues<GuardianEffectKind>()
        .SelectMany(kind => Enumerable.Range(0, 16).Select(variant => new GuardianEffect(kind, variant)))
        .Where(GuardianEffectRules.IsValid).ToImmutableArray();

    private string RosterPortraitName(int portrait)
    {
        return portrait switch
        {
            16 => RosterUnlock(GuardianUnlock.Angelo),
            17 => RosterUnlock(GuardianUnlock.Boko),
            128 => RosterUnlock(GuardianUnlock.Moomba),
            >= 18 => rosterServices!.Card(portrait - 18),
            _ => RosterNativeName(portrait)
        };
    }

    private string RosterEffectSource(GuardianEffect effect)
    {
        if (effect.Kind == GuardianEffectKind.Howl)
        {
            return RosterUnlock(GuardianUnlock.Angelo);
        }
        return effect.Kind == GuardianEffectKind.Native ? RosterNativeName(effect.Variant) : R("unlock." + effect.Kind.ToString().ToLowerInvariant(), effect.Kind.ToString());
    }

    private string RosterEffectName(GuardianEffect effect)
    {
        if (effect.Kind == GuardianEffectKind.Howl)
        {
            return R("howl", "Howl");
        }
        string name = rosterServices!.Effect(effect);
        return string.IsNullOrWhiteSpace(name) ? RosterEffectSource(effect) : name;
    }

    private string RosterEffectCaption(GuardianEffect effect, string name)
    {
        string source = RosterEffectSource(effect);
        return source.Equals(name, StringComparison.OrdinalIgnoreCase) ? "" : source;
    }

    private static UiImageSource RosterEffectIcon(GuardianEffect effect)
    {
        return effect.Kind switch
        {
            GuardianEffectKind.Native => new(UiImageKind.GuardianForcePortrait, effect.Variant),
            GuardianEffectKind.Angelo or GuardianEffectKind.Howl => new(UiImageKind.AngeloPortrait, 0),
            GuardianEffectKind.Boko => new(UiImageKind.ChocoboPortrait, 0),
            _ => RosterIcon(217)
        };
    }

    private void ShowRosterChoices(string picker, int index = 0)
    {
        rosterPicker = picker;
        Push(RosterChoices);
        _selections[RosterChoices] = index;
    }

    private IList<RosterOption> RosterPickerOptions(GuardianDefinition? row)
    {
        GuardianDefinition draft = row!;
        List<RosterOption> choices = [];
        void SelectDraft(GuardianDefinition changed)
        {
            rosterDraft = changed;
            Back();
        }

        string NumberKey(int id) => id.ToString(CultureInfo.InvariantCulture);
        switch (rosterPicker)
        {
            case "original":
                foreach (int id in Enumerable.Range(0, 16))
                {
                    GuardianDefinition? change = rosterRows.FirstOrDefault(candidate => candidate.NativeId == id);
                    GuardianDefinition preview = change ?? new GuardianDefinition { Id = "workshop/native-" + NumberKey(id), NativeId = id };
                    choices.Add(new(NumberKey(id), RosterNativeName(id), change is null ? "" : R("edited", "Edited"), R("original.help", "Change an existing GF or remove it while the package is active."), () =>
                    {
                        Back();
                        StartRosterEdit(preview);
                    }, RosterPortrait(preview), Preview: preview));
                }
                break;
            case "portrait":
                foreach (int id in Enumerable.Range(0, 129))
                {
                    GuardianDefinition preview = draft with { Portrait = id };
                    choices.Add(new(NumberKey(id), RosterPortraitName(id), "", R("portrait.help", "Use a GF portrait or artwork from your card collection."), () => SelectDraft(preview), RosterPortrait(preview), Preview: preview));
                }
                break;
            case "growth":
                foreach (int id in Enumerable.Range(0, 16))
                {
                    choices.Add(new(NumberKey(id), RosterNativeName(id), "", R("growth.help", "Use another GF's HP and experience curve."), () => SelectDraft(draft with { GrowthSource = id, Growth = null }), new(UiImageKind.GuardianForcePortrait, id)));
                }
                break;
            case "character":
                foreach (int id in Enumerable.Range(-1, 12))
                {
                    int? character = id < 0 ? null : id;
                    choices.Add(new(NumberKey(id), RosterOwner(character), "", R("character.help", "Choose who can junction this GF."), () => SelectDraft(draft with { Character = character }), id < 0 ? null : new(UiImageKind.CharacterPortrait, id)));
                }
                break;
            case "auto":
                foreach (GuardianAutoSummon auto in Enum.GetValues<GuardianAutoSummon>())
                {
                    bool enabled = auto == GuardianAutoSummon.None || !rosterRows.Any(other => other.Id != draft.Id && other.AutoSummon == auto);
                    choices.Add(new(auto.ToString(), RosterAuto(auto), "", enabled ? R("auto.help", "The player can switch this passive on or off in the GF menu.") : R("taken", "Another GF already controls this trigger."), () => SelectDraft(draft with { AutoSummon = auto }), RosterIcon(221), enabled));
                }
                break;
            case "unlock":
                foreach (GuardianUnlock unlock in Enum.GetValues<GuardianUnlock>())
                {
                    choices.Add(new(unlock.ToString(), RosterUnlock(unlock), "", R("unlock.help", "Choose the existing event or reward that unlocks this GF."), () => SelectDraft(draft with { Unlock = unlock, InheritSharedAbilities = unlock == GuardianUnlock.Gilgamesh && draft.InheritSharedAbilities })));
                }
                break;
            case "damage":
                foreach (int power in Enumerable.Range(0, 256))
                {
                    choices.Add(new(NumberKey(power), power == 0 ? R("native", "Original") : NumberKey(power), "", R("damage.help", "Choose the original effect or set damage power for the GF command. Automatic summons keep the original effect."), () => SelectDraft(draft with { DamagePower = power == 0 ? null : power, FinishBelowOrEqualPercent = power == 0 ? null : draft.FinishBelowOrEqualPercent })));
                }
                break;
            case "abilities":
                draft = draft with { Learned = RosterLearned(draft) };
                foreach (int id in Enumerable.Range(1, 115))
                {
                    string? name = guardianAbilityName?.Invoke(id);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }
                    string state = draft.Learned.Contains(id) ? R("learned", "Learned") : draft.Abilities.Contains(id) ? R("available", "Learn with AP") : "—";
                    choices.Add(new(NumberKey(id), name, state, guardianAbilityDescription?.Invoke(id) ?? "", () => ToggleRosterAbility(draft, id), NativeAbilityMenuMetadata.Icon(id)));
                }
                foreach (EngineGuardianAbilities.Skill skill in EngineGuardianAbilities.Skills)
                {
                    bool selected = draft.AbilityKeys.Contains(skill.Key);
                    string name = SystemText(skill.Key.Replace('/', '.') + ".name", skill.Name);
                    string description = SystemText(skill.Key.Replace('/', '.') + ".help", skill.Description);
                    choices.Add(new(skill.Key, name, selected ? R("available", "Learn with AP") : "—", description, () =>
                    {
                        rosterDraft = draft with { AbilityKeys = selected ? draft.AbilityKeys.Remove(skill.Key) : draft.AbilityKeys.Add(skill.Key) };
                    }, RosterIcon(216 + (int)skill.Kind)));
                }
                break;
            case "effect":
                foreach (GuardianEffect effect in RosterEffectCatalog)
                {
                    GuardianDefinition preview = draft with { Effects = rosterStep == draft.Effects.Length ? draft.Effects.Add(effect) : draft.Effects.SetItem(rosterStep, effect) };
                    string name = RosterEffectName(effect);
                    choices.Add(new(effect.Kind + "-" + NumberKey(effect.Variant), name, RosterEffectCaption(effect, name), R("effect.help", "Use this effect at the selected position."), () =>
                    {
                        SelectDraft(preview);
                        if (ScreenId == RosterStep)
                        {
                            Back();
                        }
                        SelectEntry(RosterEffects, "step-" + rosterStep);
                    }, RosterEffectIcon(effect), Preview: preview));
                }
                break;
        }
        return choices;
    }

    private void ToggleRosterAbility(GuardianDefinition draft, int id)
    {
        if (draft.Learned.Contains(id))
        {
            if (draft.NativeId is null && draft.Learned.Length == 1)
            {
                Message = R("one.learned", "Choose another starting ability first.");
                SetActionSound(MenuSound.Error);
                return;
            }
            rosterDraft = draft with { Learned = draft.Learned.Remove(id), Abilities = draft.Abilities.Add(id) };
        }
        else if (draft.Abilities.Contains(id))
        {
            rosterDraft = draft with { Abilities = draft.Abilities.Remove(id) };
        }
        else
        {
            rosterDraft = draft with { Learned = draft.Learned.Add(id) };
        }
    }

    private IList<RosterOption> RosterEffectOptions(GuardianDefinition draft)
    {
        if (ScreenId == RosterStep)
        {
            GuardianEffect step = draft.Effects[rosterStep];
            string help = RosterEffectName(step);
            void ChangeStep(int delta)
            {
                ImmutableArray<GuardianEffect> changed = draft.Effects.RemoveAt(rosterStep);
                if (delta != 0)
                {
                    changed = changed.Insert(rosterStep + delta, step);
                }
                rosterDraft = draft with { Effects = changed };
                Back();
                SelectEntry(RosterEffects, changed.IsEmpty ? "append" : "step-" + Math.Min(rosterStep + delta, changed.Length - 1));
            }
            return
            [
                new("replace", R("replace", "Replace"), "", help, () => ShowRosterChoices("effect", RosterEffectCatalog.IndexOf(step))),
                new("earlier", R("earlier", "Move earlier"), "", help, () => ChangeStep(-1), Enabled: rosterStep > 0),
                new("later", R("later", "Move later"), "", help, () => ChangeStep(1), Enabled: rosterStep + 1 < draft.Effects.Length),
                new("remove", R("remove", "Remove effect"), "", help, () => ChangeStep(0), Enabled: draft.Effects.Length > 1 || draft.NativeId.HasValue)
            ];
        }
        List<RosterOption> steps =
        [
            new("mode", R("mode", "Playback"), RosterMode(draft.Mode), R("mode.help", "Play every effect in order or choose one at random per summon."), () => rosterDraft = draft with { Mode = draft.Mode == GuardianEffectMode.Random ? GuardianEffectMode.Sequential : GuardianEffectMode.Random }),
            new("append", R("append", "Add effect"), draft.Effects.Length + " / 16", R("effects.help", "Combine up to 16 effects and choose their order."), () =>
            {
                rosterStep = draft.Effects.Length;
                ShowRosterChoices("effect");
            }, RosterIcon(217), draft.Effects.Length < 16)
        ];
        foreach (int index in Enumerable.Range(0, draft.Effects.Length))
        {
            GuardianEffect effect = draft.Effects[index];
            string name = RosterEffectName(effect);
            steps.Add(new("step-" + index, (index + 1) + ".  " + name, RosterEffectCaption(effect, name), R("step.help", "Replace, reorder or remove this effect."), () =>
            {
                rosterStep = index;
                Push(RosterStep);
                _selections[RosterStep] = 0;
            }, RosterEffectIcon(effect)));
        }
        if (draft.Effects.Any(effect => effect.Kind == GuardianEffectKind.Angelo))
        {
            steps.Add(new("learned-limit", R("limits", "Angelo attacks"), draft.RequireLearnedLimit ? R("learned", "Learned") : R("all", "All"), R("limits.help", "Use only learned Combine attacks. Wishing Star stays exclusive to Combine."), () => rosterDraft = draft with { RequireLearnedLimit = !draft.RequireLearnedLimit }));
        }
        return steps;
    }
}
