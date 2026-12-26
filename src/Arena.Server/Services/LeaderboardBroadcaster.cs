   using Microsoft.AspNetCore.SignalR;
   using StackExchange.Redis;

   public sealed class LeaderboardBroadcaster(
       IConnectionMultiplexer redis,
       IHubContext<ArenaHub, IArenaClient> hubContext
   ) : BackgroundService
   {
       protected override async Task ExecuteAsync(CancellationToken stoppingToken)
       {
           using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
           while (await timer.WaitForNextTickAsync(stoppingToken))
           {
               var entries = await redis.GetDatabase()
                   .SortedSetRangeByRankWithScoresAsync("leaderboard:global", 0, 4, Order.Descending);

               var top5 = entries
                   .Select(e => new LeaderboardEntry(int.Parse(e.Element.ToString()), (int)e.Score))
                   .ToArray();

               await hubContext.Clients.All.OnLeaderboard(top5);
           }
       }
   }
