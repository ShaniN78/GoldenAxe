namespace GoldenAxe;

/// <summary>Per-tick commands for both local players. Player 2 is ignored until they join.</summary>
internal readonly record struct CoopInput(GameInput Player1, GameInput Player2 = default, bool JoinPlayer2 = false, bool ContinuePlayer1 = false, bool ContinuePlayer2 = false);
