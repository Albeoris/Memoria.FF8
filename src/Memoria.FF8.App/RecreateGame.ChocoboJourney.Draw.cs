using System.Globalization;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private static readonly Color ChocoboJourneyBackground = new(18, 30, 32);
    private static readonly Color ChocoboJourneyPanel = new(31, 48, 48);
    private static readonly Color ChocoboJourneyButton = new(52, 73, 71);
    private static readonly Color ChocoboJourneySelection = new(83, 106, 92);
    private static readonly Color ChocoboJourneyText = new(235, 244, 224);
    private static readonly Color ChocoboJourneyLcdPaper = new(185, 204, 158);
    private static readonly Color ChocoboJourneyLcdInk = new(36, 57, 48);
    private readonly ChocoboJourneyLcd chocoboJourneyLcd = new();
    private readonly Color[] chocoboJourneyPixels = new Color[32 * 32];
    private Texture2D? chocoboJourneyTexture;
    private ChocoboWorldPresentationAssets? chocoboJourneyResources;

    private void LoadChocoboJourneyResources()
    {
        try
        {
            using GameAssets assets = new(options.GameDirectory, resources: resourceHost?.Resources);
            chocoboJourneyResources = assets.ReadChocoboWorldPresentationAssets();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
        }
    }

    private bool DrawChocoboJourney(GameTime gameTime)
    {
        if (!chocoboJourneyActive || session.ChocoboWorldPlay is not { } play)
        {
            return false;
        }
        InvalidateTexturePresentation();
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        BeginMeasuredFrame();
        GraphicsDevice.Clear(ChocoboJourneyBackground);
        uiCanvas?.BeginFrame(gameTime.TotalGameTime);
        text.BeginFrame();
        if (IsChocoboJourneyMenu)
        {
            batch.Begin(samplerState: SamplerState.LinearClamp);
            DrawGameUi(bounds);
        }
        else
        {
            UploadChocoboJourney(play);
            ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(bounds);
            batch.Begin(samplerState: SamplerState.PointClamp);
            DrawChocoboJourneyActivity(play, layout);
            if (chocoboJourneyOverlay != ChocoboJourneyOverlay.None)
            {
                DrawChocoboJourneyOverlay(bounds, layout);
            }
        }
        DrawFps(bounds);
        DrawGameConfirmation(bounds);
        DrawWindowCloseConfirmation(bounds);
        batch.End();
        CapturePresentedFrame(gameTime);
        base.Draw(gameTime);
        metrics.Draw();
        return true;
    }

    private void UploadChocoboJourney(ChocoboWorldPlayState play)
    {
        ReadOnlySpan<uint> rows = chocoboJourneyLcd.Compose(play, chocoboJourneyResources);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                chocoboJourneyPixels[y * 32 + x] = (rows[y] & (1u << x)) == 0 ? ChocoboJourneyLcdPaper : ChocoboJourneyLcdInk;
            }
        }
        chocoboJourneyTexture ??= new Texture2D(GraphicsDevice, 32, 32);
        chocoboJourneyTexture.SetData(chocoboJourneyPixels);
    }

    private void DrawChocoboJourneyActivity(ChocoboWorldPlayState play, ChocoboJourneyLayout layout)
    {
        Rectangle body = layout.Body;
        int unit = layout.Unit;
        batch.Draw(pixel, body, ChocoboJourneyPanel);
        DrawChocoboJourneyText(LocalizeAuthored("chocobo.journey.title", "Chocobo World"), new(body.X, body.Y + unit / 4, body.Width, unit), 0.73f * unit);
        DrawChocoboJourneyText(ChocoboJourneyPhaseText(play), new(body.X, body.Y + 5 * unit / 4, body.Width, unit / 2), 0.39f * unit);
        Rectangle bezel = layout.Display;
        bezel.Inflate(4, 4);
        batch.Draw(pixel, bezel, ChocoboJourneyButton);
        batch.Draw(chocoboJourneyTexture!, layout.Display, Color.White);
        if (play.Phase == ChocoboWorldPhase.Battle)
        {
            DrawChocoboJourneyBattle(play, layout);
        }
        else
        {
            DrawChocoboJourneyStatus(play, layout);
        }
        string controls = FormatAuthored("chocobo.journey.controls", "{0} Actions   ·   {1} Confirm", keyboard.BindingHint(ControlAction.Menu), keyboard.BindingHint(ControlAction.Confirm));
        DrawChocoboJourneyText(controls, layout.Controls, 0.41f * unit);
        DrawChocoboJourneyButton(LocalizeAuthored("chocobo.journey.home", "Bring Boko home"), layout.Home);
        DrawChocoboJourneyButton(LocalizeAuthored("chocobo.journey.exit", "Return to FFVIII"), layout.Exit);
    }

    private void DrawChocoboJourneyBattle(ChocoboWorldPlayState play, ChocoboJourneyLayout layout)
    {
        int unit = layout.Unit;
        string enemyHp = LocalizeAuthored("chocobo.journey.enemy-hp", "Enemy HP");
        string enemyTimer = LocalizeAuthored("chocobo.journey.enemy-timer", "Enemy timer");
        string bokoTimer = LocalizeAuthored("chocobo.journey.boko-timer", "Boko's timer");
        string bokoHp = LocalizeAuthored("chocobo.journey.boko-hp", "Boko's HP");
        (string Label, int Value)[] readouts = [(enemyHp, play.EnemyHp), (enemyTimer, play.EnemyTimer), (bokoTimer, play.BokoTimer), (bokoHp, play.Hp)];
        int cellWidth = layout.Body.Width / readouts.Length;
        int top = layout.Details.Top;
        for (int index = 0; index < readouts.Length; index++)
        {
            int x = layout.Body.X + index * cellWidth;
            DrawChocoboJourneyText(readouts[index].Label, new(x, top, cellWidth, unit / 2), 0.37f * unit);
            DrawChocoboJourneyText(readouts[index].Value.ToString(CultureInfo.CurrentCulture), new(x, top + unit / 2, cellWidth, unit), 0.78f * unit);
        }
        string? instruction = ChocoboJourneyBattleText(play);
        if (instruction is not null)
        {
            DrawChocoboJourneyText(instruction, new(layout.Details.X, layout.Details.Bottom - unit, layout.Details.Width, unit), 0.52f * unit);
        }
    }

    private string? ChocoboJourneyBattleText(ChocoboWorldPlayState play)
    {
        return ChocoboJourneyCues.Battle(play) switch
        {
            ChocoboJourneyBattleCue.BokoAttack => LocalizeAuthored("chocobo.journey.move.boko", "Boko attacks"),
            ChocoboJourneyBattleCue.EnemyAttack => LocalizeAuthored("chocobo.journey.move.enemy", "The opponent attacks"),
            ChocoboJourneyBattleCue.EnemyHit or ChocoboJourneyBattleCue.BokoHit => ChocoboJourneyDamageText(ChocoboJourneyCues.Damage(play)),
            ChocoboJourneyBattleCue.MogAssists => LocalizeAuthored("chocobo.journey.move.mog", "MiniMog helps Boko"),
            ChocoboJourneyBattleCue.Win => LocalizeAuthored("chocobo.journey.move.win", "Boko wins"),
            ChocoboJourneyBattleCue.Loss => LocalizeAuthored("chocobo.journey.move.loss", "Boko needs to recover"),
            _ when play.AcceptsBattleInput => FormatAuthored("chocobo.journey.battle-input", "Release {0} to speed up Boko's attack.", keyboard.BindingHint(play.ExpectedDirection == ChocoboWorldButtons.Left ? ControlAction.MoveLeft : ControlAction.MoveRight)),
            _ => null
        };
    }

    private string ChocoboJourneyDamageText(int damage)
    {
        return damage == 0 ? LocalizeAuthored("chocobo.journey.move.miss", "Miss") : FormatAuthored("chocobo.journey.move.damage", "{0} HP lost", damage);
    }

    private void DrawChocoboJourneyStatus(ChocoboWorldPlayState play, ChocoboJourneyLayout layout)
    {
        int unit = layout.Unit;
        int y = layout.Details.Top;
        string status = play.Phase == ChocoboWorldPhase.WeaponChoice
            ? FormatAuthored("chocobo.journey.weapon", "{0} Offered {1}   ·   {2} Current {3}", keyboard.BindingHint(ControlAction.MoveUp), play.OfferedWeapon.ToString("X4", CultureInfo.InvariantCulture), keyboard.BindingHint(ControlAction.MoveDown), play.Weapon.ToString("X4", CultureInfo.InvariantCulture))
            : FormatAuthored("chocobo.journey.status", "Level {0}   ·   HP {1}/{2}", play.Level, play.Hp, play.MaxHp);
        DrawChocoboJourneyText(status, new(layout.Body.X, y, layout.Body.Width, unit), 0.64f * unit);
        DrawChocoboJourneyText(ChocoboJourneyInstruction(play), new(layout.Body.X, y + unit, layout.Body.Width, unit), 0.45f * unit);
    }

    private string ChocoboJourneyInstruction(ChocoboWorldPlayState play)
    {
        return play.Phase switch
        {
            ChocoboWorldPhase.Travel => LocalizeAuthored("chocobo.journey.travel.help", "Choose a direction or let Boko walk on his own."),
            ChocoboWorldPhase.WeaponChoice => FormatAuthored("chocobo.journey.weapon.selected", "Selected weapon {0}", (play.OfferedWeaponSelected ? play.OfferedWeapon : play.Weapon).ToString("X4", CultureInfo.InvariantCulture)),
            ChocoboWorldPhase.OpponentChoice => play.OpponentChoice switch
            {
                ChocoboWorldOpponentChoice.Accept => FormatAuthored("chocobo.journey.opponent-id.accept", "Taking ID {0:D4}", play.OpponentBokoId),
                ChocoboWorldOpponentChoice.Decline => LocalizeAuthored("chocobo.journey.opponent-id.decline", "Keeping Boko's ID"),
                _ => FormatAuthored("chocobo.journey.opponent-id.help", "{0} Take ID {1:D4}   ·   {2} Keep Boko's ID", keyboard.BindingHint(ControlAction.MoveUp), play.OpponentBokoId, keyboard.BindingHint(ControlAction.MoveDown))
            },
            ChocoboWorldPhase.Medal => ChocoboJourneyCues.MedalStage(play) switch
            {
                <= 1 => LocalizeAuthored("chocobo.journey.medal.help", "Confirm to stop on a free cell. A complete line raises Boko's level."),
                6 => LocalizeAuthored("chocobo.journey.medal.placed", "Medal placed"),
                _ => LocalizeAuthored("chocobo.journey.medal.placing", "Choosing a medal cell…")
            },
            ChocoboWorldPhase.Event when ChocoboJourneyCues.WaitingForEncounter(play) => LocalizeAuthored("chocobo.journey.event.accept", "Confirm to investigate."),
            ChocoboWorldPhase.Event => ChocoboJourneyEventText(play),
            ChocoboWorldPhase.Status => play.StatusPage switch
            {
                1 => FormatAuthored("chocobo.journey.weapon.current", "Weapon {0}", play.Weapon.ToString("X4", CultureInfo.InvariantCulture)),
                2 => FormatAuthored("chocobo.journey.home.finds", "Finds · A {0}   B {1}   C {2}   D {3}", play.ClassCounts[0], play.ClassCounts[1], play.ClassCounts[2], play.ClassCounts[3]),
                4 => FormatAuthored("chocobo.journey.event-wait", "Wait for events · {0}", ChocoboJourneyOnOff(play.EventWait)),
                5 => FormatAuthored("chocobo.journey.mog-standby", "MiniMog standby · {0}", ChocoboJourneyOnOff(play.MogStandby)),
                6 => FormatAuthored("chocobo.journey.range", "Movement range · {0}", play.MoveRange),
                _ => LocalizeAuthored("chocobo.journey.status.help", "Use the direction buttons to browse.")
            },
            ChocoboWorldPhase.Rest => LocalizeAuthored("chocobo.journey.rest.help", "Boko is recovering."),
            _ => LocalizeAuthored("chocobo.journey.confirm.help", "Confirm to continue.")
        };
    }

    private string ChocoboJourneyEventText(ChocoboWorldPlayState play)
    {
        return play.EventKind switch
        {
            1 => LocalizeAuthored("chocobo.journey.event.mog", "Boko meets MiniMog."),
            2 => LocalizeAuthored("chocobo.journey.event.mog-standby", "MiniMog offers help."),
            3 => LocalizeAuthored("chocobo.journey.event.mog-medal", "MiniMog has a medal for Boko."),
            4 or 11 => LocalizeAuthored("chocobo.journey.event.upgrade", "Boko's special attack grows stronger."),
            5 or 8 => LocalizeAuthored("chocobo.journey.event.weapon", "Boko finds a weapon."),
            6 => FormatAuthored("chocobo.journey.event.find", "Boko finds a class {0} item.", (char)('A' + play.World[62])),
            7 or 9 => LocalizeAuthored("chocobo.journey.event.opponent", "An opponent approaches."),
            12 => LocalizeAuthored("chocobo.journey.event.recover", "Boko needs to recover after the encounter."),
            _ => FormatAuthored("chocobo.journey.event.milestone", "Level {0} milestone", play.Level)
        };
    }

    private string ChocoboJourneyPhaseText(ChocoboWorldPlayState play)
    {
        return play.Phase switch
        {
            ChocoboWorldPhase.Travel => LocalizeAuthored("chocobo.journey.travel", "Travel"),
            ChocoboWorldPhase.Battle => LocalizeAuthored("chocobo.journey.battle", "Battle"),
            ChocoboWorldPhase.Event => LocalizeAuthored("chocobo.journey.event", "Encounter"),
            ChocoboWorldPhase.WeaponChoice => LocalizeAuthored("chocobo.journey.weapon.choose", "Choose a weapon"),
            ChocoboWorldPhase.OpponentChoice => LocalizeAuthored("chocobo.journey.opponent-id.title", "Take the opponent's ID?"),
            ChocoboWorldPhase.Medal => LocalizeAuthored("chocobo.journey.medal", "Medal board"),
            ChocoboWorldPhase.Rest => LocalizeAuthored("chocobo.journey.rest", "Rest"),
            ChocoboWorldPhase.Status => LocalizeAuthored("chocobo.journey.status.title", "Boko's status"),
            ChocoboWorldPhase.Victory => LocalizeAuthored("chocobo.journey.victory", "Victory"),
            _ => throw new ArgumentOutOfRangeException(nameof(play))
        };
    }

    private string ChocoboJourneyOnOff(bool enabled)
    {
        return enabled ? LocalizeAuthored("chocobo.journey.on", "On") : LocalizeAuthored("chocobo.journey.off", "Off");
    }

    private void DrawChocoboJourneyOverlay(Rectangle bounds, ChocoboJourneyLayout layout)
    {
        batch.Draw(pixel, bounds, Color.Black * 0.68f);
        batch.Draw(pixel, layout.Overlay, ChocoboJourneyPanel);
        int unit = layout.Unit;
        bool debug = chocoboJourneyOverlay == ChocoboJourneyOverlay.Debug;
        string title = debug ? LocalizeAuthored("debug.room.title", "Debug Room") : LocalizeAuthored("chocobo.journey.paused", "Journey paused");
        DrawChocoboJourneyText(title, new(layout.Overlay.X, layout.Overlay.Y + unit / 2, layout.Overlay.Width, unit), 0.78f * unit);
        string resume = LocalizeAuthored("chocobo.journey.continue", "Continue");
        string[] labels = debug
            ? [FormatAuthored("chocobo.journey.auto", "Auto-battle · {0}", ChocoboJourneyOnOff(session.State.ChocoboWorldAutoBattle)), LocalizeAuthored("chocobo.journey.cheat.label", "Cheat · Claim exclusive items…"), resume]
            : [resume, LocalizeAuthored("chocobo.journey.home", "Bring Boko home"), LocalizeAuthored("chocobo.journey.exit", "Return to FFVIII")];
        for (int index = 0; index < labels.Length; index++)
        {
            DrawChocoboJourneyButton(labels[index], layout.OverlayRow(index), chocoboJourneySelection == index);
        }
    }

    private void DrawChocoboJourneyButton(string label, Rectangle bounds, bool selected = false)
    {
        batch.Draw(pixel, bounds, selected ? ChocoboJourneySelection : ChocoboJourneyButton);
        DrawChocoboJourneyText(label, bounds, Math.Max(9, bounds.Height * 0.55f));
    }

    private void DrawChocoboJourneyText(string label, Rectangle bounds, float size)
    {
        float desired = Math.Max(7, size * WindowTextScale);
        Vector2 measured = text.MeasureWrapped(label, desired, float.PositiveInfinity);
        float widthScale = Math.Max(1, bounds.Width - 8) / Math.Max(1, measured.X);
        float heightScale = bounds.Height / Math.Max(1, measured.Y);
        float fitted = Math.Max(7, desired * Math.Min(1, Math.Min(widthScale, heightScale)));
        text.DrawCentered(batch, label, fitted, new Vector2(bounds.Center.X, bounds.Center.Y - fitted * 0.64f), ChocoboJourneyText);
    }
}
