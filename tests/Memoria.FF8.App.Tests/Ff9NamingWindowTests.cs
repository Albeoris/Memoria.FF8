using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9NamingWindowTests
{
    [Fact]
    public void NameIllustrationsFollowCharacterIdentityAndUseTheLocalizedHeader()
    {
        using Ff9Resources resources = Installed("FR");
        int[] art = [0, 1, 2, 3, 6, 4, 5, 7];
        for (int character = 0; character < art.Length; character++)
        {
            NameHud hud = resources.ReadNameHud(character);
            Assert.Equal($"name{art[character]:D2}", hud.Background!.Texture.Name);
            Assert.Equal(resources.InterfaceText["NameSprite"], hud.Header.Sprite);
            Assert.Equal(resources.InterfaceText["CharacterProfile" + character].Replace("\\n", "\n"), hud.Profile.Caption);
            Assert.True(hud.Input.Bounds.Center.X > hud.Input.Bounds.Size.X / 2);
        }
        Assert.Null(resources.ReadNameHud(9).Background);
    }

    [Theory]
    [InlineData(1720, 720, false)]
    [InlineData(960, 672, true)]
    public void NamingPreservesTheIllustrationAndDraftAcrossKeyboardAndControllerInput(int width, int height, bool controller)
    {
        using Ff9Resources resources = Installed("US");
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(width, height);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        Ff9Session session = Ff9Session.NewGame(resources);
        KeyboardInput keyboard = new();
        List<MenuSound> cues = [];
        scene.MenuSoundRequested += cues.Add;
        session.OpenNamePrompt(0);
        string original = session.State.NameDraft!;
        Step(default);
        Assert.Equal(!controller, scene.IsTypingName);
        Color[] first = Draw();
        if (controller)
        {
            Step(new InputFrame { MenuHorizontal = -1 });
            Step(new InputFrame { Confirm = true });
        }
        Assert.True(scene.IsTypingName);
        Color[] typing = Draw();
        cues.Clear();
        scene.EnterNameCharacter(session, '\b');
        scene.EnterNameCharacter(session, 'X');
        Assert.Equal([MenuSound.Cancel, MenuSound.Confirm], cues);
        string edited = original[..^1] + "X";
        Assert.Equal(edited, session.State.NameDraft);
        Step(new InputFrame { MenuHorizontal = -1 });
        Step(new InputFrame { MenuVertical = 1 });
        Step(new InputFrame { Confirm = true });
        Assert.False(scene.IsTypingName);
        Color[] pad = Draw();
        cues.Clear();
        Step(new InputFrame { MenuHorizontal = 1 });
        Assert.Equal([MenuSound.Move], cues);
        Color[] moved = Draw();
        Assert.False(pad.AsSpan().SequenceEqual(moved));
        Assert.False(typing.AsSpan().SequenceEqual(pad));
        int left = width / 2 - (int)MathF.Round(height * 1572f / 2160);
        if (left > 0)
        {
            Assert.Equal(Color.Black, first[height / 2 * width + left / 2]);
            Assert.Equal(Color.Black, pad[height / 2 * width + width - 1 - left / 2]);
        }
        for (int y = 0; y < height; y++)
        {
            Assert.True(typing.AsSpan(y * width, width / 2).SequenceEqual(pad.AsSpan(y * width, width / 2)));
        }
        Step(new InputFrame { Confirm = true });
        Assert.Equal(edited + "B", session.State.NameDraft);
        Step(new InputFrame { Cancel = true });
        Assert.Equal(MenuSound.Cancel, cues[^1]);
        Assert.Equal(edited, session.State.NameDraft);
        Step(new InputFrame { MenuHorizontal = -1 });
        Step(new InputFrame { MenuHorizontal = -1 });
        for (int i = 0; i < 5; i++)
        {
            Step(new InputFrame { MenuVertical = 1 });
        }
        Step(new InputFrame { Confirm = true });
        Assert.Null(session.State.Naming);
        Assert.Equal(MenuSound.Confirm, cues[^1]);
        Assert.Equal(edited, session.Progress.Names[0]);

        void Step(InputFrame input)
        {
            Assert.True(scene.UpdateNaming(session, input, keyboard, controller));
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    private static Ff9Resources Installed(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, language);
    }
}
