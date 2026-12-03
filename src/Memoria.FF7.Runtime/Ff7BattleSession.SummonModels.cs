using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleModelSummonPresentation(int BankIndex = 0, int SequenceIndex = 0, int Frame = 0, bool Returning = false);

public sealed partial class Ff7BattleSession
{
    // TODO(TD-028) Use each summon controller's stage, camera, model transforms and contact callbacks.
    private static ReadOnlySpan<int> KnightModelEntries => [115, 169, 228, 272, 336, 387, 429, 493, 536, 652, 718, 779, 895];

    private Ff7BattleActionState AdvanceModelSummon(Ff7BattleActionState action)
    {
        Ff7BattleSummonPresentation summon = action.Summon!;
        Ff7BattleModelSummonPresentation visual = summon.NativeModel!;
        int age = summon.Age + 1;
        if (summon.Age < 15)
        {
            return action with { Summon = summon with { Age = age } };
        }
        if (visual.Returning)
        {
            return action with { Summon = summon with { Age = age, Model = null, Completed = NativeActorModelsReady } };
        }

        byte attack = action.ResolvedSummonAttack!.Value;
        int cinematicAge = summon.Age - 15;
        IReadOnlyList<string> banks = animations!.ActorResources!.SummonModels!.Banks(attack);
        if (attack == 0x47)
        {
            return AdvanceKnightsModels(action, summon, visual, banks, cinematicAge, age);
        }
        bool phoenix = attack == 0x42;
        if (phoenix && cinematicAge == 215)
        {
            return ReleaseModelSummon(action, summon, visual, age, null);
        }
        string bank = banks[visual.BankIndex];
        var resource = animations.GetSummonModel(bank);
        var sequence = resource.Sequence!;
        int clip = sequence.Clips[visual.SequenceIndex];
        Ff7BattleSummonModelDraw model = PlaceSummonModel(action, bank, clip, visual.Frame);
        if (visual.Frame + 1 < resource.Model.BodyClips[clip].FrameCount)
        {
            visual = visual with { Frame = visual.Frame + 1 };
        }
        else if (visual.SequenceIndex + 1 < sequence.Clips.Count)
        {
            visual = visual with { SequenceIndex = visual.SequenceIndex + 1, Frame = 0 };
        }
        else if (sequence.LoopFrom is int repeat && (phoenix || HasPrimaryPresentationCallbacks))
        {
            visual = visual with { SequenceIndex = repeat, Frame = 0 };
        }
        else
        {
            return ReleaseModelSummon(action, summon, visual, age, model);
        }
        return action with { Summon = summon with { Age = age, NativeModel = visual, Model = model } };
    }

    private Ff7BattleActionState AdvanceKnightsModels(Ff7BattleActionState action, Ff7BattleSummonPresentation summon, Ff7BattleModelSummonPresentation visual, IReadOnlyList<string> banks, int cinematicAge, int age)
    {
        if (cinematicAge == 1130)
        {
            return ReleaseModelSummon(action, summon, visual, age, null);
        }
        ReadOnlySpan<int> entries = KnightModelEntries;
        int bankIndex = visual.BankIndex;
        if (bankIndex + 1 < entries.Length && cinematicAge == entries[bankIndex + 1])
        {
            bankIndex++;
        }
        int localFrame = cinematicAge - entries[bankIndex];
        string bank = banks[bankIndex];
        var resource = animations!.GetSummonModel(bank);
        int clip = resource.Sequence!.Clips[0];
        Ff7BattleSummonModelDraw? model = localFrame >= 0 && localFrame < resource.Model.BodyClips[clip].FrameCount ? PlaceSummonModel(action, bank, clip, localFrame) : null;
        visual = visual with { BankIndex = bankIndex, Frame = model?.Frame ?? 0 };
        return action with { Summon = summon with { Age = age, NativeModel = visual, Model = model } };
    }

    private Ff7BattleSummonModelDraw PlaceSummonModel(Ff7BattleActionState action, string bank, int clip, int frame)
    {
        var center = TargetRootCenter(action.Command.TargetMask);
        int yaw = center.Z < VisualPlacement(action.Command.ActorSlot).Position.Z ? 0x800 : 0;
        return new(false, clip, frame, new(center.X, center.Y, center.Z), yaw) { ModelBank = bank };
    }

    private Ff7BattleActionState ReleaseModelSummon(Ff7BattleActionState action, Ff7BattleSummonPresentation summon, Ff7BattleModelSummonPresentation visual, int age, Ff7BattleSummonModelDraw? model)
    {
        action = PublishTargetReactions(action, state.Actors.Where(actor => (action.Command.TargetMask & (1 << actor.Actor.Slot)) != 0).Select(actor => actor.Actor.Slot));
        RestoreSummonParty(summon.PartyVisible);
        return action with { Summon = summon with { Age = age, NativeModel = visual with { Returning = true }, Model = model } };
    }

    private void RestoreSummonParty(ushort partyVisible)
    {
        foreach (Ff7BattleActorState member in state.Actors.Where(actor => (partyVisible & (1 << actor.Actor.Slot)) != 0))
        {
            BeginActorFade(member.Actor.Slot, true, 14);
        }
    }

    private bool IsValidModelSummon(byte? attack, Ff7BattleSummonPresentation summon)
    {
        if (attack is not byte identity || animations?.ActorResources?.SummonModels is not { } models || summon.NativeModel is not { } visual)
        {
            return false;
        }
        IReadOnlyList<string> banks = models.Banks(identity);
        if ((uint)visual.BankIndex >= banks.Count || visual.Frame < 0 || summon.Age < 0 || summon.Camera is not null || summon.CameraView is not null || summon.FatChocobo || summon.Completed && !visual.Returning)
        {
            return false;
        }
        var resource = animations.GetSummonModel(banks[visual.BankIndex]);
        var sequence = resource.Sequence!;
        if ((uint)visual.SequenceIndex >= sequence.Clips.Count || visual.Frame >= resource.Model.BodyClips[sequence.Clips[visual.SequenceIndex]].FrameCount)
        {
            return false;
        }
        if (summon.Model is not { } model)
        {
            return true;
        }
        if (model.ModelBank is not { } bank || !banks.Contains(bank, StringComparer.Ordinal) || model.FatChocobo || model.Yaw is not (0 or 0x800) || model.Frame < 0)
        {
            return false;
        }
        var displayed = animations.GetSummonModel(bank);
        return (uint)model.Clip < displayed.Model.BodyClips.Count && model.Frame < displayed.Model.BodyClips[model.Clip].FrameCount;
    }
}
