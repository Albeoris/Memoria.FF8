using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Platform.Tests;

public sealed class RecompLauncherProfileTests
{
    [Theory]
    [InlineData("ff7", "ff7", false)]
    [InlineData("ff7", "ff7", true)]
    [InlineData("ff72013", "ff7-steam-2013", false)]
    [InlineData("ff72013", "ff7-steam-2013", true)]
    [InlineData("ff8", "game", false)]
    public void EasySetupRequiresOnlyTheSelectedGame(string game, string requiredInput, bool includeOptional)
    {
        using Stream stream = typeof(RecompLauncherProfileTests).Assembly.GetManifestResourceStream("recomplauncher.json")!;
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement profile = document.RootElement;
        JsonElement[] games = profile.GetProperty("games").EnumerateArray().ToArray();
        JsonElement tile = games.Single(entry => entry.GetProperty("id").GetString() == game);
        string[] listed = games.SelectMany(Inputs).ToArray();
        string[] selected = Inputs(tile).ToArray();
        JsonElement[] inputs = profile.GetProperty("inputs").EnumerateArray()
            .Where(input => !listed.Contains(Id(input)) || selected.Contains(Id(input))).ToArray();
        Assert.Equal(requiredInput, Id(Assert.Single(inputs, input => !Optional(input))));
        Assert.Equal(game == "ff8" ? 0 : 1, inputs.Count(Optional));
        Dictionary<string, string> paths = inputs.Where(input => includeOptional || !Optional(input))
            .ToDictionary(Id, input => Path.GetFullPath("installed games/" + Id(input)));
        List<string> args = [];
        foreach (JsonElement entry in new[] { profile.GetProperty("start"), tile })
        {
            if (!entry.TryGetProperty("args", out JsonElement arguments))
            {
                continue;
            }
            foreach (JsonElement argument in arguments.EnumerateArray())
            {
                string text = argument.GetString()!;
                foreach ((string id, string path) in paths)
                {
                    text = text.Replace("{input:" + id + "}", path, StringComparison.Ordinal);
                }
                if (!text.Contains("{input:", StringComparison.Ordinal))
                {
                    args.Add(text);
                }
            }
        }
        LaunchOptions options = LaunchOptions.Parse(args.ToArray());
        Assert.Equal(game != "ff8", options.Ff7Debug);
        if (game != "ff8")
        {
            Assert.Equal(paths[requiredInput], options.Ff7GameDirectory);
            Assert.Equal(includeOptional ? paths["ff8-crossover"] : LaunchOptions.ConfiguredGameDirectory, options.GameDirectory);
            if (game == "ff72013")
            {
                Assert.Equal("en", options.Ff7ResourceLanguage);
            }
        }
        else
        {
            Assert.Equal(paths[requiredInput], options.GameDirectory);
        }

        static string Id(JsonElement element) => element.GetProperty("id").GetString()!;
        static bool Optional(JsonElement input) => input.TryGetProperty("optional", out JsonElement optional) && optional.GetBoolean();
        static IEnumerable<string> Inputs(JsonElement game) => game.GetProperty("inputs").EnumerateArray().Select(value => value.GetString()!);
    }
}
