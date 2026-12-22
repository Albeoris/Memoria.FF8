using System.Numerics;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleModelSummonPresentation(int BankIndex = 0, int SequenceIndex = 0, int Frame = 0, bool Returning = false)
{
    public int TargetX { get; init; }
    public int VariableDelay { get; init; }
}

public sealed partial class Ff7BattleSession
{
    public Ff7BattleSummonAnimation? RenderSummonAnimation => state.Action?.Summon?.Model is { } model ? animations?.GetSummonAnimation(model.ArchivePrefix) : null;

    // TODO(TD-028) Stage changes and secondary geometry still belong to individual summon controllers.
    private static ReadOnlySpan<int> KnightModelEntries => [115, 169, 228, 272, 336, 387, 429, 493, 536, 652, 718, 779, 895];

    private readonly record struct SummonTiming(int Show, int Hide, int Contact, int Distance);

    private static SummonTiming SummonController(byte attack, int delay) => attack switch
    {
        0x39 => new(34, 198, 235, 5000),
        0x3A => new(14, 182, 197, 5000),
        0x3B => new(104, 209, 239, 5000),
        0x3C => new(19, 134, 184, 3000),
        0x3D => new(84, 273 + delay, 259, 5000),
        0x3E => new(60, 193, 208, 5000),
        0x3F => new(84, 313, 330, 10000),
        0x40 => new(229, 333, 305, 0),
        0x41 => new(43, 289, 291, 5000),
        0x42 => new(74, 213, 215, 5000),
        0x43 => new(207, 518, 561, 0),
        0x44 => new(231, 376, 417, 5500),
        0x45 => new(74, 308, 405, 7000),
        0x46 => new(264, 563, 755, 0),
        0x47 => new(115, 1130, 1130, 0),
        0x61 => new(99, 338, 365, 3400),
        _ => throw new NotSupportedException($"FFVII summon {attack:X2} has no model controller.")
    };

    private Ff7BattleActionState AdvanceModelSummon(Ff7BattleActionState action)
    {
        Ff7BattleSummonPresentation summon = action.Summon!;
        Ff7BattleModelSummonPresentation visual = summon.NativeModel!;
        int age = summon.Age + 1;
        if (summon.Age < 15)
        {
            return action with { Summon = summon with { Age = age } };
        }
        byte attack = action.ResolvedSummonAttack!.Value;
        int cinematicAge = summon.Age - 15;
        if (summon.Camera is null)
        {
            summon = BeginModelCamera(action, summon, attack, cinematicAge);
            visual = summon.NativeModel!;
        }
        SummonTiming timing = SummonController(attack, visual.VariableDelay);
        Ff7BattleSummonModelDraw? model = null;
        if (cinematicAge >= timing.Show && cinematicAge < timing.Hide)
        {
            IReadOnlyList<string> banks = animations!.ActorResources!.SummonModels!.Banks(attack);
            model = attack == 0x47
                ? AdvanceKnightsModels(summon, ref visual, banks, cinematicAge)
                : AdvanceSummonClip(summon, ref visual, banks[0], attack, cinematicAge - timing.Show);
        }
        Ff7BattleSummonCameraState camera = AdvanceSummonCamera(summon, attack, model, out Ff7BattleCameraView? view);
        bool soundsFinished = EmitSummonFrame(attack, cinematicAge, visual.VariableDelay);
        bool completed = visual.Returning && camera.Retired && cinematicAge >= timing.Hide && soundsFinished && NativeActorModelsReady;
        if (!visual.Returning && cinematicAge >= timing.Contact)
        {
            if (attack == 0x3D)
            {
                int index = cinematicAge - timing.Contact;
                if (index % 15 == 0)
                {
                    int target = SummonTarget(action.Command.TargetMask, index / 15);
                    action = PublishTargetReactions(action, [target]);
                }
            }
            else
            {
                action = PublishTargetReactions(action, SummonTargets(action.Command.TargetMask));
            }
            if (attack != 0x3D || cinematicAge >= timing.Contact + visual.VariableDelay - 15)
            {
                RestoreSummonParty(summon.PartyVisible);
                visual = visual with { Returning = true };
            }
        }
        return action with { Summon = summon with { Age = age, NativeModel = visual, Model = model, Camera = camera, CameraView = view, Completed = completed } };
    }

    private static IEnumerable<int> SummonTargets(ushort mask)
    {
        while (mask != 0)
        {
            yield return BitOperations.TrailingZeroCount(mask);
            mask &= (ushort)(mask - 1);
        }
    }

    private static int SummonTarget(ushort mask, int index)
    {
        for (int i = 0; i < index && mask != 0; i++)
        {
            mask &= (ushort)(mask - 1);
        }
        return mask == 0 ? throw new InvalidDataException("FFVII summon contact has no selected target.") : BitOperations.TrailingZeroCount(mask);
    }

    private Ff7BattleSummonModelDraw AdvanceSummonClip(Ff7BattleSummonPresentation summon, ref Ff7BattleModelSummonPresentation visual, string bank, byte attack, int frame)
    {
        var resource = animations!.GetSummonAnimation(bank);
        var sequence = resource.Sequence;
        int clip = sequence.Clips[visual.SequenceIndex];
        Ff7BattleSummonModelDraw model = PlaceSummonModel(summon, bank, clip, visual.Frame, attack, frame);
        if (visual.Frame + 1 < resource.Model.BodyClips[clip].FrameCount)
        {
            visual = visual with { Frame = visual.Frame + 1 };
        }
        else if (visual.SequenceIndex + 1 < sequence.Clips.Count)
        {
            visual = visual with { SequenceIndex = visual.SequenceIndex + 1, Frame = 0 };
        }
        else if (sequence.LoopFrom is int repeat)
        {
            visual = visual with { SequenceIndex = repeat, Frame = 0 };
        }
        return model;
    }

    private Ff7BattleSummonModelDraw? AdvanceKnightsModels(Ff7BattleSummonPresentation summon, ref Ff7BattleModelSummonPresentation visual, IReadOnlyList<string> banks, int cinematicAge)
    {
        ReadOnlySpan<int> entries = KnightModelEntries;
        int bankIndex = visual.BankIndex;
        if (bankIndex + 1 < entries.Length && cinematicAge == entries[bankIndex + 1])
        {
            bankIndex++;
        }
        int localFrame = cinematicAge - entries[bankIndex];
        string bank = banks[bankIndex];
        var resource = animations!.GetSummonAnimation(bank);
        int clip = resource.Sequence.Clips[0];
        Ff7BattleSummonModelDraw? model = localFrame >= 0 && localFrame < resource.Model.BodyClips[clip].FrameCount ? PlaceSummonModel(summon, bank, clip, localFrame, 0x47, localFrame) : null;
        if (visual.BankIndex != bankIndex || visual.Frame != (model?.Frame ?? 0))
        {
            visual = visual with { BankIndex = bankIndex, Frame = model?.Frame ?? 0 };
        }
        return model;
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
        if ((uint)visual.BankIndex >= banks.Count || visual.Frame < 0 || summon.Age < 0 || summon.FatChocobo || summon.Completed && !visual.Returning || !IsValidSummonCamera(identity, summon))
        {
            return false;
        }
        var resource = animations.GetSummonAnimation(banks[visual.BankIndex]);
        var sequence = resource.Sequence;
        if ((uint)visual.SequenceIndex >= sequence.Clips.Count || visual.Frame >= resource.Model.BodyClips[sequence.Clips[visual.SequenceIndex]].FrameCount)
        {
            return false;
        }
        if (summon.Model is not { } model)
        {
            return true;
        }
        if (model.ModelBank is not { } bank || !banks.Contains(bank, StringComparer.Ordinal) || model.FatChocobo || model.Yaw is < 0 or >= 4096 || model.Scale is <= 0 or > short.MaxValue || model.Transparency is < 0 or > 4096 || model.Frame < 0)
        {
            return false;
        }
        var displayed = animations.GetSummonAnimation(bank);
        return (uint)model.Clip < displayed.Model.BodyClips.Count && model.Frame < displayed.Model.BodyClips[model.Clip].FrameCount;
    }
}
