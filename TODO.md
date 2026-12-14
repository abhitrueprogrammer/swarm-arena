  Incomplete / Needs Fixes

  [x]. ArenaAuthService (src/Arena.Client/Services/ArenaAuthService.cs)
      • Blocker: GetAccessTokenAsync (line 55) still throws NotImplementedException(), so ConnectAsync's AccessTokenProvider will throw when connecting.
      • Blocker: serverUrl is ignored in PingAsync, RegisterAsync, and LoginAsync, and no _serverUrl is saved for GetMeAsync — they all send relative paths ("/ping",
      "/register", "/login", "/me"), which will fail unless HttpClient.BaseAddress is configured beforehand.
      • Logout() clears _session, and should also clear _serverUrl once stored.
  2. ArenaConnectionService (src/Arena.Client/Services/ArenaConnectionService.cs)
      • Constructor (line 6): Takes concrete ArenaAuthService instead of IArenaAuthService and has an unused HttpClient httpClient.
      • ConnectAsync (lines 18–42):
          • Passes ct into AccessTokenProvider (line 21) instead of CancellationToken.None (risks failing automatic reconnects if ct is cancelled).
          • Takes hubUrl directly rather than building {serverUrl.TrimEnd('/')}/ArenaHub, and uses .WithAutomaticReconnect() without the planned [0, 2s, 5s, 10s] delays.
          • catch disposes _connection without setting _connection = null;.
      • DisconnectAsync (lines 112–117): Doesn't null-check _connection, doesn't DisposeAsync() / set _connection = null, and calls authService.Logout() (which forces a
      re-login even on a plain disconnect/reconnect).
      • DisposeAsync (lines 119–127): Should clear _connection = null; so repeated disposal is safe.
      • Hub invoke methods (lines 81–108): No null guard if _connection is null, and SpawnAsync is named SpawnEntityAsync in the plan (though it correctly invokes
      "SpawnEntity" on ArenaHub).


  Not Started Yet

  3. TickStateCoalescer: src/Arena.Desktop/Services/TickStateCoalescer.cs does not exist yet.
  4. DI Wiring in Arena.Desktop: src/Arena.Desktop/App.xaml.cs:21-24 only registers MainWindow — it doesn't register ArenaAuthService, IArenaConnectionService, or
  TickStateCoalescer yet.
  5. Unit Tests: Neither tests/Arena.Client.Tests/ArenaAuthServiceTests.cs nor tests/Arena.Desktop.Tests/TickStateCoalescerTests.cs exists yet.
