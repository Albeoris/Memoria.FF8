using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private Ff9Battle? result;
    private int resultTicks;
    private int resultPage;
    private int resultPageTicks;

    internal enum RewardPage
    {
        Experience,
        AddingExperience,
        ExperienceComplete,
        LeavingExperience,
        RevealingItems,
        Items,
        ItemOverflow,
        ClosingOverflow,
        AddingGil,
        Complete,
        Closing
    }

    internal RewardPage CurrentRewardPage { get; private set; }
    private readonly record struct ResultDrop(int Item, string Label, int Count);
    private readonly record struct ResultNotice(int Position, int Ability, int SoundTick, int ShowTick, int HideTick);
    private readonly List<ResultNotice> rewardNotices = [];
    private Action<FieldSound>? resultSound;
    private int? rewardLoop;
    private int experienceStep;
    private int experienceTicks;
    private int experienceElapsed;
    private int gilAdded;
    private ResultDrop[] drops = [];
    private bool canContinue;
    private double gameOverAlpha;
    private bool leavingGameOver;

    public bool AdvanceGameOver(TimeSpan elapsed, bool confirm)
    {
        if (gameOverAlpha == 1 && confirm)
        {
            leavingGameOver = true;
        }
        double delta = elapsed.TotalSeconds;
        gameOverAlpha = Math.Clamp(gameOverAlpha + (leavingGameOver ? -delta : delta), 0, 1);
        return leavingGameOver && gameOverAlpha == 0;
    }

    private void DrawGameOver(Rectangle bounds)
    {
        HudImage image = resources.GameOverImage;
        Rectangle area = new HudViewport(bounds).Area(image.Bounds);
        batch.Draw(UiTexture(image.Texture), area, Color.White * (float)gameOverAlpha);
    }

    public bool ShowingResult => result != null;
    private int ResultDelay => result == null ? 0 : combat.ResultDelay(result);

    private BattleRewardTransitions RewardTransitions => resources.BattleRewardTransitions;
    private static int RewardTicks(float seconds) => (int)MathF.Ceiling(seconds * Ff9Session.FieldTicksPerSecond);
    private static float RewardSeconds(int ticks) => (float)ticks / Ff9Session.FieldTicksPerSecond;

    public void ShowResult(Ff9Battle battle, GameProgress progress, Action<FieldSound>? sound = null)
    {
        if (!battle.Finished)
        {
            return;
        }

        StopRewardLoop();
        resultSound = battle.Rewards.Paid ? sound : null;
        result = battle;
        resultTicks = 0;
        resultPage = 0;
        resultPageTicks = 0;
        canContinue = false;
        renderedTick = -1;
        drops = [];
        rewardNotices.Clear();
        if (!battle.Rewards.Paid)
        {
            return;
        }
        drops = battle.Rewards.Items.GroupBy(id => id).Select(group => new ResultDrop(group.Key, progress.ItemName(resources, group.Key), group.Count())).ToArray();
        gilAdded = 0;
        int share = battle.Rewards.ExperienceShare;
        experienceStep = share < 512 ? Math.Max(1, (share + 15) / 16) : share / 32 > 192 ? (share + 191) / 192 : 32;
        experienceTicks = 0;
        experienceElapsed = 0;
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member is not { } member || !battle.Rewards.Members.TryGetValue(member.Slot, out BattleMemberReward? gain))
            {
                continue;
            }
            int points = member.UsesAbilityPoints ? battle.Rewards.AbilityPoints * (member.HasSupport(SupportAbility.AbilityUp) ? 2 : 1) : 0;
            int ticks = (gain.Experience + experienceStep - 1) / experienceStep;
            experienceTicks = Math.Max(experienceTicks, Math.Max(ticks, points));
            int position = unit.Position;
            int next = 0;
            for (int level = Math.Max(1, member.Level - gain.Levels); level < member.Level && level < resources.Party.Experience.Length; level++)
            {
                int missing = resources.Party.Experience[level] - (member.Experience - gain.Experience);
                int earned = Math.Max(1, (missing + experienceStep - 1) / experienceStep);
                int display = Math.Max(next, earned);
                int hide = display + RewardTicks(RewardTransitions.Promotions[position].Duration);
                rewardNotices.Add(new ResultNotice(position, -1, earned, display, hide));
                next = hide + RewardTicks(0.1f);
            }
            next = 0;
            foreach (int i in Enumerable.Range(0, gain.Mastered.Length).OrderBy(MasteryTick))
            {
                int learned = MasteryTick(i);
                int display = Math.Max(next, learned);
                next = display + Ff9Session.FieldTicksPerSecond + RewardTicks(RewardTransitions.Abilities[position].Duration);
                rewardNotices.Add(new ResultNotice(position, gain.Mastered[i], learned, display, next));
                // The queue is empty as soon as the last panel begins opening.
                experienceTicks = Math.Max(experienceTicks, display - 1);
            }

            int MasteryTick(int i) => i < gain.MasteryTicks.Length ? gain.MasteryTicks[i] : Math.Max(1, points);
        }
        CurrentRewardPage = experienceTicks > 0 ? RewardPage.Experience : RewardPage.ExperienceComplete;
    }

    public void AdvanceResult(FieldInput input, bool automatic)
    {
        if (result == null)
        {
            return;
        }
        resultTicks++;
        renderedTick = -1;
        bool pressed = (input.Buttons & Ff9Session.ConfirmButton) != 0;
        bool trigger = canContinue && pressed;
        canContinue = !pressed;
        if (resultTicks < ResultDelay)
        {
            return;
        }
        if (!result.Rewards.Paid)
        {
            result = null;
            return;
        }

        // Rewards were committed when the encounter ended. Only presentation counters advance here.
        resultPageTicks++;
        if (resultTicks - ResultDelay < RewardTicks(RewardTransitions.FromBlack.Duration))
        {
            return;
        }
        if (automatic && resultPageTicks >= Ff9Session.FieldTicksPerSecond)
        {
            if (CurrentRewardPage <= RewardPage.ExperienceComplete)
            {
                SwitchRewardPage(RewardPage.Items);
            }
            else
            {
                NextRewardPage(true);
            }
            return;
        }
        switch (CurrentRewardPage)
        {
            case RewardPage.Experience when trigger:
                SwitchRewardPage(RewardPage.AddingExperience);
                break;
            case RewardPage.AddingExperience:
                if (trigger)
                {
                    StopRewardLoop();
                }
                int elapsed = trigger ? experienceTicks + 1 : experienceElapsed + 1;
                foreach (ResultNotice notice in rewardNotices)
                {
                    if (notice.SoundTick > experienceElapsed && notice.SoundTick <= elapsed)
                    {
                        PlayRewardSound(notice.Ability < 0 ? 683 : 1043);
                    }
                }
                experienceElapsed = elapsed;
                if (trigger)
                {
                    SwitchRewardPage(RewardPage.LeavingExperience);
                }
                else if (elapsed > experienceTicks)
                {
                    SwitchRewardPage(RewardPage.ExperienceComplete);
                    PlayRewardSound(103);
                }
                break;
            case RewardPage.ExperienceComplete when trigger:
                SwitchRewardPage(RewardPage.LeavingExperience);
                break;
            case RewardPage.ExperienceComplete:
                experienceElapsed++;
                break;
            case RewardPage.LeavingExperience:
                experienceElapsed++;
                if (resultPageTicks >= RewardTicks(RewardTransitions.ToBlack.Duration))
                {
                    SwitchRewardPage(RewardPage.RevealingItems);
                }
                break;
            case RewardPage.RevealingItems when resultPageTicks >= RewardTicks(0.01f) + RewardTicks(RewardTransitions.FromBlack.Duration):
                SwitchRewardPage(RewardPage.Items);
                break;
            case RewardPage.Items when trigger:
                if (result.Rewards.ItemOverflow)
                {
                    for (int i = 0; i < result.Rewards.OverflowGroups; i++)
                    {
                        PlayRewardSound(1046);
                    }
                    PlayRewardSound(108);
                    SwitchRewardPage(RewardPage.ItemOverflow);
                }
                else
                {
                    SwitchRewardPage(GilPage());
                }
                break;
            case RewardPage.ItemOverflow when trigger && resultPageTicks >= RewardTicks(RewardTransitions.Overflow.Duration):
                SwitchRewardPage(RewardPage.ClosingOverflow);
                break;
            case RewardPage.ClosingOverflow when resultPageTicks >= RewardTicks(RewardTransitions.Overflow.Duration):
                SwitchRewardPage(GilPage());
                break;
            case RewardPage.AddingGil:
                if (trigger || gilAdded == result.Rewards.CreditedGil)
                {
                    gilAdded = result.Rewards.CreditedGil;
                    SwitchRewardPage(RewardPage.Complete);
                }
                else
                {
                    gilAdded++;
                }
                break;
            case RewardPage.Complete when trigger:
                NextRewardPage(false);
                break;
            case RewardPage.Closing when resultPageTicks >= RewardTicks(RewardTransitions.ToBlack.Duration):
                FinishResult();
                break;
        }

        RewardPage GilPage() => result.Rewards.Gil == 0 ? RewardPage.Complete : RewardPage.AddingGil;
    }

    private void PlayRewardSound(int id)
    {
        resultSound?.Invoke(new FieldSound(0xd000, id, 0x800000, 128, 127));
    }

    private void StopRewardLoop()
    {
        if (rewardLoop is int id)
        {
            resultSound?.Invoke(new FieldSound(0x5100, id, 0, 0, 0));
            rewardLoop = null;
        }
    }

    private void SwitchRewardPage(RewardPage page)
    {
        StopRewardLoop();
        resultPageTicks = 0;
        CurrentRewardPage = page;
        if (page is RewardPage.AddingExperience or RewardPage.AddingGil)
        {
            rewardLoop = page == RewardPage.AddingExperience ? 105 : 109;
            resultSound?.Invoke(new FieldSound(0xd000, rewardLoop.Value, 0, 128, 127));
        }
    }

    private void NextRewardPage(bool automatic)
    {
        if ((resultPage + 1) * DropsPerPage < drops.Length)
        {
            resultPage++;
            SwitchRewardPage(RewardPage.Complete);
        }
        else if (automatic)
        {
            FinishResult();
        }
        else
        {
            SwitchRewardPage(RewardPage.Closing);
        }
    }

    private void FinishResult()
    {
        StopRewardLoop();
        resultSound = null;
        result = null;
        drops = [];
        rewardNotices.Clear();
    }

    private const int DropsPerPage = 6;

    private void DrawResult(Ff9Battle battle, GameProgress progress, KeyboardInput keyboard, Rectangle bounds)
    {
        if (resultTicks < ResultDelay)
        {
            return;
        }
        HudViewport view = new(bounds);
        DrawBackdrop(bounds, "Battle Result Container");
        PartyWidget main = resources.PartyHud("Battle Result Container")["All"];
        PartyWidget help = main["Help Panel"];
        PartyWidget info = main["Info Panel"];
        float opening = RewardSeconds(resultTicks - ResultDelay);
        HudViewport infoView = MoveResult(view, RewardTransitions.Info.Offset(info.Origin - main.Origin, opening));
        HudViewport helpView = MoveResult(view, RewardTransitions.Help.Offset(help.Origin - main.Origin, opening));
        DrawPartyFrame(infoView, info["Caption Background"]);
        DrawPartyFrame(helpView, help["Caption Background"]);
        bool experience = CurrentRewardPage <= RewardPage.LeavingExperience;
        HudLabel hint = help["Label"].Label;
        string heading = resources.InterfaceText[experience ? "BattleResultInfoEXPAP" : "BattleResultInfoGilItem"];
        DrawHudLabel(infoView, hint, info.Origin - help.Origin, heading);
        DrawPartyMessage(helpView, progress, keyboard, hint.Bounds, hint.FontSize, hint.Caption!);
        if (experience)
        {
            DrawResultExperience(view, main["EXP & AP"], battle, progress, keyboard);
        }
        else
        {
            DrawResultLoot(view, main["Gil & Items"], battle.Rewards, progress, keyboard);
        }
        float opacity = CurrentRewardPage switch
        {
            RewardPage.LeavingExperience or RewardPage.Closing => RewardTransitions.ToBlack.Opacity(RewardSeconds(resultPageTicks)),
            RewardPage.RevealingItems => RewardTransitions.FromBlack.Opacity(RewardSeconds(resultPageTicks - RewardTicks(0.01f))),
            _ => RewardTransitions.FromBlack.Opacity(opening)
        };
        if (opacity > 0)
        {
            batch.Draw(UiPixel, bounds, Color.Black * opacity);
        }
    }

    private static HudViewport MoveResult(HudViewport view, Point2 offset)
    {
        Rectangle bounds = view.Bounds;
        bounds.Offset((int)MathF.Round(offset.X * view.Scale), -(int)MathF.Round(offset.Y * view.Scale));
        return new HudViewport(bounds);
    }

    private bool DrawRewardFrame(HudViewport view, PartyWidget frame, RewardClip clip, float elapsed)
    {
        if (elapsed >= clip.Duration)
        {
            DrawPartyFrame(view, frame);
            return true;
        }
        float fraction = Math.Clamp(elapsed / clip.Duration, 0, 1);
        HudSprite shadow = frame["Shadow"].Sprite;
        HudSprite body = frame["Body"].Sprite;
        HudSprite border = frame["Border"].Sprite;
        Point2 size = border.Bounds.Size;
        Point2 minimum = clip.FromTop ? new Point2(size.X, clip.Minimum.Y) : clip.Minimum;
        Point2 shrink = size - Point2.Max(minimum, size * fraction);
        if (fraction > 0)
        {
            if (shadow.Sprite == "dialog_frame_info_shadow")
            {
                general.DrawSliced(batch, shadow.Sprite, Clip(shadow.Bounds), view.Scale);
            }
            else
            {
                windows.DrawTiled(batch, shadow.Sprite, Clip(shadow.Bounds), view.Scale, SurfaceColor(new HudSurface(shadow, frame["Shadow"].Color)));
            }
            windows.DrawTiled(batch, body.Sprite, Clip(body.Bounds), view.Scale);
            windows.DrawSliced(batch, border.Sprite, Clip(border.Bounds), view.Scale);
        }
        return false;

        Rectangle Clip(HudBox box)
        {
            Point2 center = clip.FromTop ? box.Center + shrink / 2 : box.Center;
            return view.Area(new HudBox(center, Point2.Max(Point2.One, box.Size - shrink)));
        }
    }

    private void DrawResultValue(HudViewport view, PartyWidget box, string value)
    {
        DrawPartyFrame(view, box["Frame Background"]);
        DrawPartyLabel(view, box["Label"]);
        DrawPartyLabel(view, box["Value"], value, Color.White);
    }

    private void DrawResultExperience(HudViewport stationary, PartyWidget page, Ff9Battle battle, GameProgress progress, KeyboardInput keyboard)
    {
        BattleRewards rewards = battle.Rewards;
        bool exiting = CurrentRewardPage == RewardPage.LeavingExperience;
        float seconds = RewardSeconds(exiting ? resultPageTicks : resultTicks - ResultDelay);
        PartyWidget expBox = page["EXP Receive Panel"];
        PartyWidget apBox = page["AP Receive Panel"];
        DrawResultValue(MoveResult(stationary, RewardTransitions.Left.Offset(expBox.Origin - page.Origin, seconds, exiting: exiting)), expBox, rewards.ExperienceShare.ToString());
        DrawResultValue(MoveResult(stationary, RewardTransitions.Right.Offset(apBox.Origin - page.Origin, seconds, exiting: exiting)), apBox, rewards.AbilityPoints.ToString());
        PartyWidget table = page["Characters Panel"]["Table"];
        IReadOnlyList<PartyWidget> cards = table.Children;
        Span<HudViewport> views = stackalloc HudViewport[cards.Count];
        for (int i = 0; i < cards.Count; i++)
        {
            RewardMovement movement = i % 2 == 0 ? RewardTransitions.Left : RewardTransitions.Right;
            views[i] = MoveResult(stationary, movement.Offset(cards[i].Origin - table.Origin, seconds, 1 + i / 2, exiting));
            DrawPartyFrame(views[i], cards[i]["Thin Background"]);
        }
        int elapsed = Math.Min(experienceElapsed, experienceTicks);
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member is not { } member)
            {
                continue;
            }
            HudViewport view = views[unit.Position];
            PartyWidget content = cards[unit.Position]["Content"];
            PartyWidget name = content["Name and LV Panel"];
            PartyWidget exp = content["EXP Panel"];
            PartyWidget next = content["Next LV Panel"];
            rewards.Members.TryGetValue(member.Slot, out BattleMemberReward? gain);
            int total = gain?.Experience ?? 0;
            int current = Math.Max(0, member.Experience - total + Math.Min(total, elapsed * experienceStep));
            int initial = Math.Max(1, member.Level - (gain?.Levels ?? 0));
            int level = initial;
            while (level < member.Level && level < resources.Party.Experience.Length && current >= resources.Party.Experience[level])
            {
                level++;
            }
            int needed = level >= resources.Party.Experience.Length ? 0 : Math.Max(0, resources.Party.Experience[level] - current);
            Color tint = gain == null ? Color.Gray : Color.White;
            DrawPartyAvatar(member, view.Area(content["Avatar"].Sprite.Bounds), gain == null ? 0.5f : 1f);
            DrawPartyLabel(view, name["Name Text"], battle.CharacterName(member), tint);
            DrawPartyIcon(view, name["LV Icon"]);
            DrawPartyLabel(view, name["LV Text"], level.ToString(), level > initial ? Accent : tint);
            DrawPartyLabel(view, exp["Label"], resources.InterfaceText["EXP"]);
            DrawPartyLabel(view, exp["Value"], current.ToString(), tint);
            HudLabel caption = next["Label"].Label;
            DrawPartyMessage(view, progress, keyboard, caption.Bounds, caption.FontSize, caption.Caption!);
            DrawPartyLabel(view, next["Value"], needed.ToString(), tint);
            int displayed = 0;
            IReadOnlyList<int> statuses = resources.Catalog.PartyStatusIcons;
            for (int bit = 0; bit < statuses.Count; bit++)
            {
                if ((member.Status & (1 << bit)) != 0)
                {
                    DrawPartyIcon(view, content["Statuses Panel"]["Table"].Children[displayed++], resources.Catalog.Icons[statuses[bit]]);
                }
            }
            foreach (ResultNotice notice in rewardNotices)
            {
                if (notice.Position != unit.Position || experienceElapsed < notice.ShowTick || experienceElapsed >= notice.HideTick)
                {
                    continue;
                }
                float age = RewardSeconds(experienceElapsed - notice.ShowTick);
                int ability = notice.Ability;
                if (ability < 0)
                {
                    PartyWidget promotion = content["Level Up Sprite"];
                    Point2 offset = RewardTransitions.Promotions[unit.Position].Offset(promotion.Origin - content.Origin, age);
                    general.Draw(batch, promotion.Sprite.Sprite, view.Area(promotion.Sprite.Bounds, offset));
                    continue;
                }
                string text = ability < resources.AbilityNames.Count ? resources.AbilityNames[ability] : resources.SupportNames[ability - resources.AbilityNames.Count];
                PartyWidget notification = content["Ability Learned Panel"];
                float remaining = RewardSeconds(notice.HideTick - experienceElapsed);
                if (!DrawRewardFrame(view, notification["Frame Background"], RewardTransitions.Abilities[unit.Position], Math.Min(age, remaining)))
                {
                    continue;
                }
                string icon = ability < resources.AbilityNames.Count ? "ability_stone" : member.HasSupport((SupportAbility)ability) ? "skill_stone_on" : "skill_stone_off";
                DrawPartyIcon(view, notification["Content Panel"]["Ability Sprite"], icon);
                DrawPartyLabel(view, notification["Content Panel"]["Ability Text"], FieldMessages.PlainText(text));
            }
        }
    }

    private void DrawResultLoot(HudViewport view, PartyWidget page, BattleRewards rewards, GameProgress progress, KeyboardInput keyboard)
    {
        int remaining = CurrentRewardPage is RewardPage.Complete or RewardPage.Closing ? 0 : rewards.Gil - gilAdded;
        DrawResultValue(view, page["Gil Receive Panel"], $"{remaining} G");
        DrawResultValue(view, page["Current Gil Panel"], $"{rewards.StartingGil + gilAdded} G");
        PartyWidget items = page["Item Panel"];
        PartyWidget list = items["Text Panel"]["Table"];
        float opening = CurrentRewardPage == RewardPage.RevealingItems ? RewardSeconds(resultPageTicks) : float.PositiveInfinity;
        if (!DrawRewardFrame(view, items["Caption Background"], RewardTransitions.Items, opening))
        {
            return;
        }
        if (drops.Length == 0)
        {
            DrawPartyLabel(view, items["Text Panel"]["No Item Text"]);
        }
        int start = resultPage * DropsPerPage;
        for (int i = start; i < Math.Min(drops.Length, start + DropsPerPage); i++)
        {
            ResultDrop drop = drops[i];
            PartyWidget row = list.Children[i - start];
            DrawItemIcon(drop.Item, view.Area(row["Icon"].Sprite.Bounds));
            DrawPartyLabel(view, row["Name"], drop.Label);
            DrawPartyLabel(view, row["Amount"], drop.Count.ToString());
        }
        DrawPartyBorder(view, list["Spliter"]);
        if (rewards.AwardedCard is int id)
        {
            PartyWidget card = list["Card Panel"];
            DrawPartyIcon(view, card["Icon"]);
            DrawPartyLabel(view, card["Name"], FieldMessages.PlainText(resources.CardNames[id]));
        }
        if (CurrentRewardPage is RewardPage.ItemOverflow or RewardPage.ClosingOverflow)
        {
            PartyWidget warning = page["Item Full Dialog"];
            float age = RewardSeconds(resultPageTicks);
            float clip = CurrentRewardPage == RewardPage.ItemOverflow ? age : RewardTransitions.Overflow.Duration - age;
            if (!DrawRewardFrame(view, warning["Frame Background"], RewardTransitions.Overflow, clip))
            {
                return;
            }
            HudLabel message = warning["Text Panel"]["Label"].Label;
            DrawPartyMessage(view, progress, keyboard, message.Bounds, message.FontSize, message.Caption!);
        }
    }
}
