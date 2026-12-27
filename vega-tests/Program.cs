using EssentialsPlus;
using Vega.Contracts.Commands;
using Vega.Contracts.Accounts;
using Vega.Contracts.Authorization;
using Vega.Contracts.Messaging;
using Vega.Contracts.Players;
using Vega.Contracts.Scenes;
using Vega.Contracts.Worlds;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    checks++;
}

Check(TimedCommands.Parse(["-repeat", "1d2h3m4s", "/say", "hello world"], out var start, out var delay, out var repeat) &&
    start == 2 && delay == 93_784_000 && repeat, "mixed units and long repeat flag");
Check(TimedCommands.Parse(["-R", "1s", ".help"], out start, out delay, out repeat) &&
    start == 2 && delay == 1000 && repeat, "silent command with repeat alias");
Check(TimedCommands.Parse(["1m", "help"], out start, out delay, out repeat) &&
    start == 1 && delay == 60000 && !repeat, "single command");
foreach (var invalid in new[] { "0s", "1", "1m10", "s", "-1s", "2147484s", "1d1z", "999999999999999999999s" })
    Check(!TimedCommands.Parse([invalid, "help"], out _, out _, out _), $"invalid interval {invalid}");
Check(!TimedCommands.Parse(["-unknown", "1s", "help"], out _, out _, out _), "unknown switch");
Check(!TimedCommands.Parse(["-repeat", "1s"], out _, out _, out _), "missing command");
var timers = new TimedCommands();
var actor = PlayerSessionId.New();
var login = Guid.NewGuid();
int fired = 0;
ValueTask<CommandExecutionStatus> Execute(CancellationToken token)
{
    fired++;
    return ValueTask.FromResult(CommandExecutionStatus.Success);
}
for (int i = 0; i < 4; i++) Check(timers.Add(actor, login, 0, 1000, false, Execute), "admitted");
Check(!timers.Add(actor, login, 0, 1000, false, Execute), "session quota");
timers.Tick(999);
Check(fired == 0, "no early execution");
timers.Tick(1000);
Check(fired == 2, "per-tick budget");
timers.Cancel(actor, Guid.NewGuid());
timers.Tick(1250);
timers.Tick(3000);
Check(fired == 4, "old logout ignores new session jobs, one shot fires once");
var completion = new TaskCompletionSource<CommandExecutionStatus>();
int failures = 0;
timers.Add(actor, login, 0, 1000, true, _ => { fired++; return new(completion.Task); }, () => failures++);
timers.Tick(1000);
timers.Tick(9000);
Check(fired == 5, "no overlapping dispatch");
completion.SetResult(CommandExecutionStatus.Forbidden);
timers.Tick(9250);
timers.Tick(12000);
Check(fired == 5 && failures == 1, "stop repeating after access denied");
timers.Add(actor, login, 0, 1000, true, Execute);
timers.Tick(1000);
timers.Tick(2000);
timers.Tick(300000);
Check(fired == 8, "repeat once without catch-up after a stall");
timers.Cancel(actor, login);
timers.Tick(700000);
Check(fired == 8, "logout cancels repeat");
for (int i = 0; i < 64; i++) Check(timers.Add(PlayerSessionId.New(), login, 0, 1000, false, Execute), "global admission");
Check(!timers.Add(actor, login, 0, 1000, false, Execute), "global quota");
var session = new SessionState();
Check(session.Measure() is null, "no initial points");
session.Select(1, new(12, 22));
Check(session.Measure() is null, "one point");
session.Select(2, new(10, 19));
Check(session.Measure() == (3, 4, 5d), "inclusive ruler");
session.Select(1, new(10, 19));
Check(session.Measure() is { Width: 1, Height: 1 }, "coincident points");
Check(session.BeginNavigation() && !session.BeginNavigation(), "prevent duplicate moves");
session.EndNavigation();
session.Observe("tp", new(1000, 2000));
session.Complete("tp", false, 2);
Check(session.Back(1, 2) is null, "failed teleports leave no history");
session.Observe("rtp", new(1000, 2000));
session.Complete("rtp", true, 2);
session.Remember(new(1100, 2000), 2);
session.Remember(new(1200, 2000), 2);
var target = session.Back(10, 2)!.Value;
Check(target.Steps == 2 && target.Position == new PlayerPosition(1100, 2000), "bounded history");
session.Remember(new(1300, 2000), 3);
session.CommitBack(target.Id, target.Steps);
Check(session.Back(2, 3) is { Steps: 1, Position.X: 1300 }, "in-flight edit preserved");
session.Remember(new(1400, 2000), 3);
Check(session.Back(2, 1) is { Steps: 1, Position.X: 1400 }, "smaller history limit");
Check(session.Back(1, 0) is null && session.Back(1, 2) is null, "disabled history discarded");
Check(new SessionState().Back(1, 2) is null, "no cross-session history");
session.Remember(new(1400, 2000), 3);
var authId = Guid.NewGuid();
var signedIn = session.ForAuthentication(authId);
Check(signedIn.Back(1, 2) is null && signedIn.Measure() is null, "clear guest state on login");
signedIn.Remember(new(1500, 2000), 3);
signedIn.Select(1, new(1, 2));
signedIn.Select(2, new(3, 4));
Check(ReferenceEquals(signedIn.ForAuthentication(authId), signedIn), "retain current account state");
var anotherAccount = signedIn.ForAuthentication(Guid.NewGuid());
Check(anotherAccount.Measure() is null && anotherAccount.Back(1, 3) is null, "no account crossover on same connection");
Check(signedIn.ForAuthentication(Guid.Empty).Back(1, 2) is null, "logout clears history before delayed notification");
Check(EssentialsPlugin.TryColor("0,127,255", out var rgb) && rgb == new ChatColor(0,127,255), "RGB");
Check(!EssentialsPlugin.TryColor("1,2,256", out _) && !EssentialsPlugin.TryColor("1,2", out _), "invalid RGB");

Check(EssentialsPlugin.TryMore([], out var all) && !all, "refill selected slot by default");
Check(EssentialsPlugin.TryMore(["aLL"], out all) && all, "refill all");
Check(!EssentialsPlugin.TryMore(["all", "someone"], out _) && !EssentialsPlugin.TryMore(["someone"], out _),
    "never refill another player's inventory");
string Reply(InventoryMutationStatus status, string? code = null, bool all = false) =>
    EssentialsPlugin.RefillMessage(new(status, ErrorCode: code), all);
var refillMessages = new[]
{
    Reply(InventoryMutationStatus.Applied),
    Reply(InventoryMutationStatus.Applied, all: true),
    Reply(InventoryMutationStatus.Applied, "inventory.sync_failed"),
    Reply(InventoryMutationStatus.RevisionConflict),
    Reply(InventoryMutationStatus.InvalidItem, "inventory.item_banned"),
    Reply(InventoryMutationStatus.InvalidItem, "inventory.pickup_disabled"),
    Reply(InventoryMutationStatus.InvalidItem, "inventory.no_refill"),
    Reply(InventoryMutationStatus.InvalidItem, "inventory.no_refill", all: true),
    Reply(InventoryMutationStatus.DispatcherUnavailable)
};
Check(refillMessages.Distinct().Count() == refillMessages.Length, "distinct refill outcomes");
Check(refillMessages[2].Contains("out of sync"), "committed inventory with sync warning");
Check(refillMessages[3].Contains("Nothing was refilled"), "no retry after conflict");
Check(refillMessages[4] == Reply(InventoryMutationStatus.InvalidItem, "restriction.item_give"), "late item ban");

PlayerAccountBinding caller = new(new(2), PlayerSessionId.New(), new(100), Guid.NewGuid());
PlayerAccountBinding other = new(new(3), PlayerSessionId.New(), new(101), Guid.NewGuid());
Check(KickPolicy.IsOtherAccount(caller, other) && KickPolicy.IsOtherAccount(null, other), "other account");
Check(!KickPolicy.IsOtherAccount(caller, caller), "self");
Check(!KickPolicy.IsOtherAccount(caller, other with { PlayerId = caller.PlayerId }), "reused slot");
Check(!KickPolicy.IsOtherAccount(caller, other with { AccountId = caller.AccountId }), "same account");
Check(!KickPolicy.IsOtherAccount(caller, other with { SessionId = default }), "missing session");
Check(!KickPolicy.IsOtherAccount(null, default), "console cannot disconnect guest");
GroupSnapshot guest = new("guest", null, new HashSet<string> { "vega.commands.help" });
GroupSnapshot basic = new("default", "guest", new HashSet<string>());
GroupSnapshot vip = new("vip", "default", new HashSet<string>());
GroupSnapshot admin = new("newadmin", "vip", new HashSet<string> { "vega.admin.kick" });
Check(KickPolicy.EligibleGroups([guest, basic, vip, admin]).SetEquals(["DEFAULT", "vip"]), "exclude guest and admins");
Check(KickPolicy.EligibleGroups([guest, basic with { ParentName = "newadmin" }, vip, admin]).Count == 0, "admin parent");
Check(KickPolicy.EligibleGroups([guest, basic, vip with { Permissions = admin.Permissions }]).SetEquals(["default"]),
    "admin without explicit immunity");
Check(KickPolicy.EligibleGroups([guest, basic with { Permissions = new HashSet<string> { "*" } }, vip]).Count == 0,
    "inherited wildcard");
Check(KickPolicy.EligibleGroups([basic, vip]).Count == 0, "missing parent");
Check(KickPolicy.CanRemove(p => p == "vega.commands.help"), "ordinary user");
Check(KickPolicy.CanRemove(p => p is "vega.commands.help" or "essentials.kickall.1"), "lower kick level");
foreach (var protectedKey in new[] { "vega.admin.nokick", "vega.admin.kick", "vega.su", "essentials.kickall", "essentials.kickall.2147483647" })
    Check(!KickPolicy.CanRemove(p => p == "vega.commands.help" || p == protectedKey), "protected: " + protectedKey);
Check(!KickPolicy.CanRemove(p => p == "vega.admin.nokick" ? null : p == "vega.commands.help"), "unknown immunity");
Check(!KickPolicy.CanRemove(_ => false), "permission snapshot unavailable");
Check(KickPolicy.TryReason([], out var none) && none == "Kicked: No reason.", "default kick reason");
Check(KickPolicy.TryReason(["test", "server"], out var reason) && reason == "Kicked: test server", "custom kick reason");
Check(!KickPolicy.TryReason(["-nosave", "test"], out _) && !KickPolicy.TryReason(["-anything"], out _), "reject flags");
Check(!KickPolicy.TryReason(["text\nmessage"], out _) && !KickPolicy.TryReason([new string('x', 241)], out _), "unsafe reason");

WorldTileMaterial[] types = [new(0, "Dirt", true, false), new(1, "Stone", true, false)];
var solid = new SceneTile(1, Flags: SceneTileFlags.Active);
var water = new SceneTile(0, LiquidAmount: 1);
SceneTileArea Line(int n, bool horizontal, SceneTile block, params int[] barriers) =>
    SceneTileArea.Create(horizontal ? n : 2, horizontal ? 3 : n, barriers, (tiles, indices) =>
    {
        foreach (int i in indices) tiles[horizontal ? n + i : i * 2] = block;
    });
var row = Line(12, true, solid, 3, 7);
var col = Line(14, false, solid, 3, 9);
Check(Navigation.Find(row, new(80, 80, 12, 3), types, Direction.Right, 2) is { Destination.X: 1408, Levels: 2 }, "two walls right");
Check(Navigation.Find(row, new(80, 80, 12, 3), types, Direction.Left, 1) is { Destination.X: 1372 }, "left offset");
Check(Navigation.Find(col, new(80, 80, 2, 14), types, Direction.Up, 1) is { Destination.Y: 1382 }, "up offset");
Check(Navigation.Find(col, new(80, 80, 2, 14), types, Direction.Down, 9) is { Destination.Y: 1382, Levels: 1 }, "down above floor");
Check(Navigation.Find(Line(8, true, water, 4, 5, 6, 7), new(80, 80, 8, 3), types, Direction.Right, 1) is null, "no liquid landing");
Check(Navigation.Find(Line(14, false, solid), new(80, 80, 2, 14), types, Direction.Down, 1) is null, "no floor");
Check(Navigation.Strip(39, 80, 6400, 1600, Direction.Left) is null, "edge guard");
Check(Navigation.Strip(80, 80, 6400, 1600, Direction.Up) == new SceneBounds(80, 40, 2, 43), "bounded capture");

var catalog = new WorldMaterialCatalog(1, 31, types, [], []);
Check(Search.Parse(["!-pa", "Deep", "Blue", "2"], out var mode, out var term, out var page) &&
      mode == "pa" && term == "Deep Blue" && page == 2, "paint aliases and pagination");
Check(!Search.Parse(["t", "Dirt", "0"], out _, out _, out _), "invalid page");
Check(Search.Parse(["-NPC", "King", "Slime", "3"], out mode, out term, out page) &&
    mode == "n" && term == "King Slime" && page == 3, "NPC multiword search");
Check(Search.Parse(["n", "50"], out mode, out term, out page) &&
    mode == "n" && term == "50" && page == 1, "NPC numeric ID");
var npcs = Enumerable.Range(1, 7).Select(i => new NpcTypeDefinition(i, "NPC " + i)).ToArray();
Check(Search.NpcPage(npcs, 1) is { Pages: 2, Lines.Count: 6 } &&
    Search.NpcPage(npcs, 2).Lines.Single() == "NPC 7 (7)", "NPC pagination");
Check(Search.NpcPage([], 1).Pages == 0 && Search.NpcPage(npcs, int.MaxValue).Lines.Count == 0, "invalid NPC page");
Check(Search.Page("pa","deep",2,catalog,[]).Lines.Count == 6, "second page");
Check(Search.Page("t","one",1,catalog,[]).Lines.Single() == "Stone (1)", "tile IDs");
Check(Search.Page("c", "ruler", 1, catalog, [new("measure", ["ruler"], ["essentials.ruler"])])
    .Lines.Single().Contains("essentials.ruler"), "command aliases and permissions");
var assembly = typeof(EssentialsPlugin).Assembly;
var translations = assembly.GetManifestResourceNames().Where(n => n.EndsWith(".po")).ToArray();
Check(translations.Length == 4, "localizations");
foreach (var name in translations)
{
    using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
    string po = reader.ReadToEnd();
    Check(po.Contains("Time frozen.") && po.Contains("PvP toggled for {0}.") &&
        po.Contains("Scheduled command stopped."), $"timer, clock and PvP translations in {name}");
    Check(refillMessages.All(source => po.Contains($"msgid \"{source}\"")) &&
        po.Contains("Next page: /find {0} {1} {2}"), $"translated replies in {name}");
}
Console.WriteLine($"{checks} EssentialsPlus checks passed.");
