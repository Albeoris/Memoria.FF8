using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private NativeBattleUiRandomState? uiRandom;

    private NativeBattleUiRandomState ReadUiRandom()
    {
        return uiRandom ??= (document!.Progression?.Clocks.Playtime ?? NativePlaytimeState.FromColdProcess()).CreateBattleUiRandom();
    }

    private GuardianBoost CreateBoost(BattleNativeAction action)
    {
        GameAssets game = appearance!.Ff8!;
        (byte delay, byte duration) = GuardianEffectRules.BoostTiming(action);
        NativeGuardianBoostProfile? profile = NativeGuardianBoostResources.Read(game.Resources);
        uint publication = game.ReadNativeBattleGraphicsRules().UiPublicationDuration ?? throw new InvalidDataException("Guardian Force Boost requires the original UI publication period.");
        return new GuardianBoost(action.ActionId, publication, Begin, random => uiRandom = random);

        CrossoverGuestGuardianBoost Begin()
        {
            return new CrossoverGuestGuardianBoost(delay, duration, true, ReadUiRandom(), NativeBattleUiServices.Initialize()) { Profile = profile };
        }
    }

    internal sealed class GuardianBoost(ushort action, uint publication, Func<CrossoverGuestGuardianBoost> create, Action<NativeBattleUiRandomState> commit) : IBattleGuestInteraction
    {
        private CrossoverGuestGuardianBoost? state;
        private int elapsed;

        public int Percent => state?.CommittedPercent ?? 100;
        public string Name => "Boost";
        public bool RequiresMenu => true;
        public string Value => state?.Widget is { } widget ? $"{(widget.DisplayPercent == 0 ? 100 : widget.DisplayPercent)}%" : $"{Percent}%";
        public bool AcceptsInput => state?.Widget is { Enabled: true, Phase: 4, Window: > 0 };
        public bool Warning => state?.Widget is { Phase: 4 } widget && (widget.Window == 0 || widget.CrossOpacity != 0);

        public IBattleGuestInteraction Start()
        {
            elapsed = 0;
            state = create().Register(action);
            return this;
        }

        public bool Advance(int held, int pressed)
        {
            if (state?.Widget is not { } widget)
            {
                return true;
            }
            bool show = (held & Ff9Session.MenuButton) != 0;
            bool press = show && widget.Phase == 4 && (pressed & Ff9Session.SpecialButton) != 0;
            state = state with { HeldButtons = show ? (ushort)0x100 : (ushort)0, Widget = widget with { PendingPress = widget.PendingPress || press } };
            int polls = checked((int)(Polls(elapsed + 1) - Polls(elapsed)));
            elapsed++;
            for (int i = 1; i <= polls && state.Widget != null; i++)
            {
                state = state.Advance(i % BattlePresentationTiming.NativeUiServicePollsPerCallback == 0 ? publication : null);
            }
            if (state.Widget != null)
            {
                return false;
            }
            commit(state.Random);
            return true;
        }
    }

    private static long Polls(int frames)
    {
        TimeSpan time = TimeSpan.FromTicks((long)frames * TimeSpan.TicksPerSecond / Ff9Session.BattleTicksPerSecond);
        return BattlePresentationTiming.Advance(0, false, time).Callbacks * BattlePresentationTiming.NativeUiServicePollsPerCallback;
    }
}
