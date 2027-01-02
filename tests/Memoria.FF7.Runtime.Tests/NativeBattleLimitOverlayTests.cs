using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleLimitOverlayTests
{
    public static void Run()
    {
        TimedMotion();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Limit animations. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleActorModelResources actors = Ff7PcExecutableData.LoadBattleActorModelResources(installation);
        Ff7BattleAnimationResources animations = new(battle, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, [], [], actors);
        Check(animations.Placement.Facing(default, new(2, 0, 1)) == 2048 + 721 && animations.Placement.Facing(default, new(-2, 0, 1)) == 2048 - 721, "Native target yaw must truncate the signed angle before turning the actor.");
        Ff7BattleLimitAnimationResources directory = actors.LimitAnimations!;
        Check(directory.Member(0x80) == "blaver.a00" && directory.Member(0x88) == "limbr5.a00" && directory.Member(0x89) == "limbr2.a00", "Limit overlay selection must use the effect byte independently of the learned action order.");
        Check(directory.Member(0x95) == "limfast.a00" && directory.Member(0x9B) == directory.Member(0x95) && directory.Member(0xA3) == directory.Member(0xA5), "Repeated Limit selectors must retain their shared banks.");
        Check(!animations.HasLimitAnimation(0x7F) && !animations.HasLimitAnimation(0xAB) && !animations.HasLimitAnimation(0xB8), "Unavailable Limit banks must not appear as animation resources.");
        HashSet<string> banks = new(StringComparer.Ordinal);
        int applied = 0;
        int completed = 0;
        for (int identity = 0; identity < 9; identity++)
        {
            string prefix = Ff7BattleAnimationResources.ModelPrefix(identity, enemy: false);
            int script = 0x3C;
            foreach (byte attack in kernel[2].Data.Span.Slice(12 + identity * 56, 12))
            {
                if (attack == byte.MaxValue)
                {
                    continue;
                }
                int action = script++;
                if (attack is >= 0xAC and <= 0xB0)
                {
                    Check(!animations.HasLimitAnimation(attack, identity), $"Limit {attack:X2} must not inherit another actor's skeleton.");
                    continue;
                }
                Check(animations.HasLimitAnimation(attack, identity), $"Limit {attack:X2} must bind to {prefix}.");
                BattleLimitAnimation overlay = animations.GetLimit(attack);
                Check(overlay.Body.Count == 8 && overlay.Weapon.Count == 8, $"Limit {attack:X2} needs both original clip banks.");
                banks.Add(directory.Member(attack)!);
                applied++;
                BattleActionSequence sequence = animations.Get(prefix, action, attack);
                BattleActionPoseState pose = new();
                for (int frame = 0; frame < 1000 && !pose.Completed; frame++)
                {
                    pose = sequence.Advance(pose, effectReady: true).State;
                    if (pose.ClipIndex >= BattleLimitAnimation.FirstClip && pose.ClipFrame == 0)
                    {
                        BattlePackedClip clip = overlay.Body[pose.ClipIndex - BattleLimitAnimation.FirstClip];
                        Check(BattleClipDecoder.Decode(clip).Count == clip.FrameCount, $"Limit {attack:X2} must decode its active body clip.");
                    }
                }
                Check(pose.Completed, $"Limit {attack:X2} did not finish its native animation.");
                completed++;
            }
        }
        Check(applied == 50 && banks.Count == 43 && completed == 50, $"Unexpected Limit coverage. Applied={applied}, banks={banks.Count}, completed={completed}.");
    }

    private static void TimedMotion()
    {
        byte[] script = [0xDF, 0x99, 38, 0xAC, 0x0D, 0, 0, 12, 0x2C, 0xA8, 6, 8, 0x2E, 0xFA, 0xEE];
        IReadOnlyList<BattleActionInstruction> instructions = BattleActionInstructions.ReadUntilIdle(script, 52);
        Check(instructions.Select(instruction => instruction.Offset).SequenceEqual(new[] { 0, 1, 8, 9, 12, 13, 14 }), "The shared turn and delayed motion instructions must preserve the next clip cursor.");
        Ff7BattleMotion motion = new(new(16, 8, 0), new(-2, -1, 3), 8) { Delay = 6 };
        for (int callback = 0; callback < 5; callback++)
        {
            motion = motion.Advance();
            Check(motion.Position == new Ff7BattlePosition(16, 8, 0) && motion.Remaining == 8, "The return motion moved before its delay elapsed.");
        }
        Ff7BattleMotion cold = JsonSerializer.Deserialize<Ff7BattleMotion>(JsonSerializer.Serialize(motion))!;
        motion = motion.Advance();
        cold = cold.Advance();
        Check(cold == motion && cold.Position == new Ff7BattlePosition(16, 8, 0) && cold.Delay == 0, "Restoring the last delayed callback must not advance the actor.");
        Check(cold.Advance() == motion.Advance() && cold.Advance().Position == new Ff7BattlePosition(14, 7, 3), "The first delayed motion step changed after restoration.");
        for (int step = 0; step < 8; step++)
        {
            motion = motion.Advance();
        }
        Check(motion.Position == new Ff7BattlePosition(0, 0, 24) && motion.Advance() == motion, "The delayed return must retire after its last signed step.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
