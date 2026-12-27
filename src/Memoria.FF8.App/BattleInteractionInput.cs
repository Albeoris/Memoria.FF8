namespace Memoria.FF8;

/// <summary>Source-specific prompts use the player's current control bindings.</summary>
internal interface IBattleInteractionHints
{
    IReadOnlyList<string> Hints(KeyboardInput keyboard);
}

/// <summary>Capture chords before the host translates button presses to menu directions.</summary>
internal interface IBattleButtonSequence : IBattleInteractionHints
{
    void SampleButtons(KeyboardInput keyboard);
}
