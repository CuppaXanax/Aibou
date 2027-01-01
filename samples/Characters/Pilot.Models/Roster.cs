using Aibou.Rendering.Anime;

namespace Pilot;

public static class Roster
{
    [CharacterModel("Pilot", Glb = true, Vrm = true, Author = "Aibou sample contributors",
        License = "https://github.com/CuppaXanax/Aibou/blob/main/LICENSE")]
    public static AnimeCharacter BuildPilot() => PilotModel.Build();
}
