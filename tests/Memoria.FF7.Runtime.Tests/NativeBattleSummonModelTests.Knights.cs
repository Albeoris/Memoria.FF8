using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunKnights()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Knights because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        Ff7BattleCameraMath angles = Ff7PcExecutableData.LoadBattleCameraMath(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        IReadOnlyList<string> banks = models.Banks(0x47);
        ReadOnlySpan<ulong> expected = [0x388703D6377D1F19, 0xAFCE5DC744EB0163, 0xA2F03790BA80BD5C, 0x056059A12808F894, 0x0A81947EC83CB21A, 0xD0D19E51FAC76FBD, 0x480CD938A9B795D8, 0xFF6E7C8874098DC8, 0x9662E8C88719ECA4, 0x1821C6FA07018122, 0x1FC122793C67D3F4, 0x65F6B0244EBA63F4, 0x1F3DE9C4EECC83D6];
        Check(banks.Count == expected.Length, "The original summon requires thirteen Knight banks.");
        for (int bank = 0; bank < banks.Count; bank++)
        {
            Ff7BattleSummonAnimation animation = Ff7BattleSummonAnimation.Load(archive, banks[bank]);
            ulong hash = 14695981039346656037;
            for (int time = 0; time <= 1130; time++)
            {
                if (Ff7BattleKnights.Pose(angles, animation, bank, time, 0, 0) is not { } model)
                {
                    continue;
                }
                Mix(model.Frame);
                Mix(model.Position.X);
                Mix(model.Position.Y);
                Mix(model.Position.Z);
                Mix(model.Scale);
                Mix(model.Transparency);
                Mix(model.KnightTurn.X);
                Mix(model.KnightTurn.Y);
                Mix(model.KnightTurn.Z);
                Ff7BattleSearchScopeBasis axes = model.KnightBasis!;
                Mix(axes.Right.X);
                Mix(axes.Up.X);
                Mix(axes.Forward.X);
                Mix(axes.Right.Y);
                Mix(axes.Up.Y);
                Mix(axes.Forward.Y);
                Mix(axes.Right.Z);
                Mix(axes.Up.Z);
                Mix(axes.Forward.Z);
            }
            Check(hash == expected[bank], $"Knight {bank + 1} changed frame, placement, basis, turn, scale or fade ({hash:X16}).");

            void Mix(int value)
            {
                hash = unchecked((hash ^ (ushort)value) * 1099511628211);
            }
        }
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7BattleSummonCameraResources cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        RunCast(installation, original, models, cameras, 0x47);
        Console.WriteLine("PASS installed FFVII Knights");
    }

    private static int CheckKnightStrike(Ff7BattleSession battle, Ff7BattleActionState action, int age, int strike)
    {
        if (age >= 0)
        {
            Check(battle.PrimaryEffects!.HideScene == (age is >= 84 and < 1040), $"Knights changed arena visibility at {age}.");
            if (age is 84 or 1039 or 1040)
            {
                Check(battle.PrimaryEffects.StageTransparency == (age == 1040 ? 0 : 4095), $"Knights changed arena transparency at {age}.");
            }
        }
        if (age is 581 or 680 or 814 or 944)
        {
            CheckKnightCamera(battle, action.Summon!, age);
        }
        ReadOnlySpan<int> expected = [165, 219, 274, 324, 371, 401, 479, 519, 637, 703, 774, 835, 1007];
        if (age < expected[0])
        {
            Check(action.PendingDamagePopups is { Length: 26 } && !battle.DamagePopups().Any(), $"Knights released damage before the first strike at {age}.");
        }
        if (strike >= expected.Length || age != expected[strike])
        {
            return 0;
        }
        Ff7BattleDamagePopup[] popups = battle.DamagePopups().ToArray();
        Check(popups.Length == 2 && popups[0].Hit.Target < popups[1].Hit.Target && popups.All(popup => popup.Hit.Tick == battle.Tick && popup.Sequence == 0 && !popup.Staggered), $"Knights strike {strike + 1} must publish both targets at {age}, got {popups.Length}.");
        Check(action.PendingDamagePopups.HasValue == (strike != 12), $"Knights changed the lifetime of the resolved contacts after strike {strike + 1}.");
        return 1;
    }

    private static void CheckKnightCamera(Ff7BattleSession battle, Ff7BattleSummonPresentation summon, int age)
    {
        Ff7BattleSummonModelDraw model = summon.Model ?? throw new InvalidOperationException($"Missing camera target at {age}.");
        Ff7BattleSummonAnimation animation = battle.RenderSummonAnimation!;
        int bank = age switch
        {
            581 => 8,
            680 => 9,
            814 => 11,
            _ => 12
        };
        int bone = age == 944 ? -1 : 3;
        int height = age == 581 ? 700 : age == 944 ? -2200 : 0;
        var anchor = bone < 0 ? model.Position.ToVector() : BattleRigidPose.BonePoint(animation.Model, animation.Frame(model.Clip, model.Frame), model.WorldTransform(), bone, default);
        Ff7BattleCameraPoint expected = new((short)anchor.X, (short)((int)anchor.Y + height), (short)anchor.Z);
        Check(summon.NativeModel!.BankIndex == bank && summon.Camera!.Focus.Actor == (bank & 1) && summon.Camera.Focus.Bone == bone && summon.CameraView?.Focus == expected, $"Knights failed to follow actor {bank + 1} bone {bone} at {age}. Expected {expected}, got {summon.CameraView?.Focus}.");
    }
}
