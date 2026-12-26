using EssentialsPlus;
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
Check(session.Back(1) is null, "failed teleports leave no history");
session.Observe("rtp", new(1000, 2000));
session.Complete("rtp", true, 2);
session.Remember(new(1100, 2000), 2);
session.Remember(new(1200, 2000), 2);
var target = session.Back(10)!.Value;
Check(target.Steps == 2 && target.Position == new PlayerPosition(1100, 2000), "bounded history");
session.Remember(new(1300, 2000), 3);
session.CommitBack(target.Id, target.Steps);
Check(session.Back(2) is { Steps: 1, Position.X: 1300 }, "in-flight edit preserved");
Check(new SessionState().Back(1) is null, "no cross-session history");
Check(EssentialsPlugin.TryColor("0,127,255", out var rgb) && rgb == new ChatColor(0,127,255), "RGB");
Check(!EssentialsPlugin.TryColor("1,2,256", out _) && !EssentialsPlugin.TryColor("1,2", out _), "invalid RGB");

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
Check(Search.Page("pa","deep",2,catalog,[]).Lines.Count == 6, "second page");
Check(Search.Page("t","one",1,catalog,[]).Lines.Single() == "Stone (1)", "tile IDs");
Check(Search.Page("c", "ruler", 1, catalog, [new("measure", ["ruler"], ["essentials.ruler"])])
    .Lines.Single().Contains("essentials.ruler"), "command aliases and permissions");
Check(typeof(EssentialsPlugin).Assembly.GetManifestResourceNames().Count(n => n.EndsWith(".po")) == 4, "localizations");
Console.WriteLine($"{checks} EssentialsPlus checks passed.");
