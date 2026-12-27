namespace GoldenAxe;

/// <summary>Independent lives, potions, score and hero identity for one local player.</summary>
internal sealed class PlayerSlot
{
    public int Index { get; }
    public HeroDefinition Character { get; set; }
    public Fighter Hero { get; set; }
    public int Lives { get; set; } = Game.StartingLives;
    public int Potions { get; set; } = 1;
    public int Score { get; set; }
    public bool Joined { get; set; }
    public bool OutOfContinues { get; set; }

    public PlayerSlot(int index, HeroDefinition character, Fighter hero)
    {
        Index = index;
        Character = character;
        Hero = hero;
        Joined = index == 0;
    }
}
