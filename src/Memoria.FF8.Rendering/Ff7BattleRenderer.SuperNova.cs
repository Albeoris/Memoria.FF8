using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string SuperNovaDirectory = "ff7/data/battle/weapon/s_nova/";
    private Ff7BattleEffectModel?[]? superNovaModels;
    private Ff7BattleBillboardRenderer?[]? superNovaSprites;

    private Ff7BattleEffectModel SuperNovaModel(int resource)
    {
        superNovaModels ??= new Ff7BattleEffectModel?[49];
        // The large sun appears twice with the same geometry and different draw states.
        int index = resource == 38 ? 20 : resource;
        if (superNovaModels[index] is { } model)
        {
            return model;
        }
        string name = index switch
        {
            1 => "pluto_1",
            2 => "saturn_1",
            3 => "saturn_2",
            4 => "s_ring1",
            5 => "ice_1",
            6 => "ice_2",
            7 => "ice_3",
            8 => "bomb_1",
            9 => "jupiter1",
            10 => "line_1",
            11 => "flash_1",
            12 => "inseki_1",
            13 => "earth_1",
            14 => "mars_1",
            18 => "sun_1",
            19 => "corona_1",
            20 => "sun_x",
            21 => "corona_2",
            22 => "corona_3",
            23 => "exp_1",
            24 => "exp_2",
            25 => "exp_3",
            26 => "exp_4",
            27 => "ring_1",
            28 => "mercury2",
            29 => "venus_1",
            30 => "earth_2",
            31 => "rock_1",
            32 => "rock_2",
            33 => "rock_3",
            36 => "nova_3",
            45 => "cosmo_1",
            47 => "galaxy_1",
            48 => "comet_1",
            _ => throw new InvalidDataException($"Unknown FFVII Super Nova mesh {resource}.")
        };
        int scale = index switch
        {
            10 or 47 => 50,
            11 or 48 => 100,
            20 or 21 or 22 => 200,
            45 => 1500,
            _ => 25
        };
        return superNovaModels[index] = Ff7BattleEffectModel.Read(MagicArchive(), SuperNovaDirectory, name + ".rsd", scale);
    }

    private Ff7BattleBillboardRenderer SuperNovaSprite(int resource)
    {
        superNovaSprites ??= new Ff7BattleBillboardRenderer?[54];
        if (superNovaSprites[resource] is { } sprite)
        {
            return sprite;
        }
        (string name, string texture, int frames) = resource switch
        {
            15 => ("sun_1.s", "tim.tex", 1),
            16 => ("mercury1.s", "mercury1.tex", 1),
            17 => (SuperNovaDirectory + "lens_1.s", "lens_1.tex", 4),
            34 => ("nova_1.s", "nova_1.tex", 1),
            35 => ("nova_2.s", "nova_2.tex", 1),
            37 => ("star_1.s", "sta_neb.tex", 5),
            46 => ("name_1.s", "name_1.tex", 5),
            49 => ("tendou_1.s", "tendou_1.tex", 1),
            50 => ("formula1.s", "formula1.tex", 5),
            51 => ("formula2.s", "formula1.tex", 1),
            52 => ("formula3.s", "formula1.tex", 4),
            53 => ("formula4.s", "formula1.tex", 1),
            _ => throw new InvalidDataException($"Unknown FFVII Super Nova sprite {resource}.")
        };
        return superNovaSprites[resource] = LoadBillboard(name, [texture], frames, _ => 0, resource == 16 ? TriangleBlend.Replace : TriangleBlend.Add, nativePageOrigin: true);
    }
}
