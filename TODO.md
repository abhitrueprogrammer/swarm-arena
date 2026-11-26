  Group _entities by PlayerId in GetWinner() and rank by total Kills descending → total Deaths ascending → PlayerId
  ascending, then emit PlayerId in MatchEnded (and update src/Arena.Bot.Worker/Worker.cs:25 to log Winner player: ...).
