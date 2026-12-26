using System.Collections.Concurrent;
using Vega.Contracts.Accounts;
using Vega.Contracts.Commands;
using Vega.Contracts.Messaging;
using Vega.Contracts.Modules;
using Vega.Contracts.Players;
using Vega.PluginSdk;

namespace EssentialsPlus;

public sealed record Settings
{
    public int BackPositionHistory { get; init; } = 10;
}

[ApiVersion(1, 0)]
public sealed class EssentialsPlugin : VegaPlugin
{
    public override VegaModuleDescriptor Descriptor { get; } = new("EssentialsPlus", "3.0.0", ["Vega.PluginSdk"]);
    private readonly ConcurrentDictionary<PlayerSessionId, SessionState> sessions = new();
    private IPluginConfig<Settings> settings = null!;
    private int kickInProgress;

    protected override void Configure()
    {
        settings = Configuration.Use<Settings>("Essentials.json", value =>
            value.BackPositionHistory is >= 0 and <= 1000 ? null : "BackPositionHistory must be between 0 and 1000.");
        Commands.Register("find", Permissions.Find, Find, ["f"], syntax: "find <c|i|t|w|pa> <name> [page]");
        Commands.Register("send", Permissions.Send, SendAsync, syntax: "send [r,g,b] <text...>");
        Commands.Register("kickall", Permissions.KickAll, KickAllAsync, syntax: "kickall [reason]");
        Commands.Register("ruler", Permissions.Ruler, Ruler, allowServer: false, syntax: "ruler [1|2]");
        Commands.Register("back", Permissions.TpBack, BackAsync, ["b"], false, "back [steps]");
        RegisterMove("up", Permissions.TpUp, Direction.Up);
        RegisterMove("down", Permissions.TpDown, Direction.Down);
        RegisterMove("left", Permissions.TpLeft, Direction.Left);
        RegisterMove("right", Permissions.TpRight, Direction.Right);
        Players.OnLeft(e => sessions.TryRemove(e.SessionId, out _));
        Authentication.OnAuthenticationEnded(e => sessions.TryRemove(e.Binding.SessionId, out _));
        Players.Events.OnPlayerDeathObserved(e =>
        {
            if (Players.TryGetSession(e.After.PlayerId, e.After.SessionId, e.After.WorldId, out var player) &&
                player.HasPermission(Permissions.TpBack))
                State(player).Remember(player.Position, settings.Current.BackPositionHistory);
        });
        Commands.Events.BeforePlayerCommand(ctx =>
        {
            if (TracksPosition(ctx.CommandName) && ctx.Player.HasPermission(Permissions.TpBack))
                State(ctx.Player).Observe(ctx.CommandName, ctx.Player.Position);
            return CommandPolicyDecision.Allow;
        });
        Commands.Events.OnCommandCompleted(e =>
        {
            if (TracksPosition(e.CommandName) && e.SessionId is { } session && sessions.TryGetValue(session, out var state))
                state.Complete(e.CommandName, e.Status == CommandExecutionStatus.Success, settings.Current.BackPositionHistory);
        });
    }

    private static bool TracksPosition(string command) =>
        command is "tp" or "tppos" or "tphere" or "tpnpc" or "tpall" or "warp" or "home" or "spawn" or "return" or "rtp";

    private SessionState State(PluginPlayer player) => sessions.GetOrAdd(player.SessionId!.Value, static _ => new());

    private void RegisterMove(string name, string permission, Direction direction) =>
        Commands.Register(name, permission, (cmd, token) => MoveAsync(cmd, direction, permission, token),
            allowServer: false, syntax: name + " [levels]");

    private async ValueTask<CommandExecutionResult> MoveAsync(PluginCommandContext cmd, Direction direction,
        string permission, CancellationToken token)
    {
        int levels = 1;
        if (cmd.Player is not { SessionId: not null, IsDead: false } player || cmd.Arguments.Count > 1 ||
            cmd.Arguments.Count == 1 && (!int.TryParse(cmd.Arguments[0], out levels) || levels < 1)) return cmd.Usage();
        var state = State(player);
        if (!state.BeginNavigation()) return cmd.Error(GetString("A teleport is already in progress."));
        try
        {
            var world = await World.Environment.CaptureAsync(token);
            var materials = World.Materials;
            int x = (int)(player.Position.X / 16), y = (int)(player.Position.Y / 16);
            if (world is null || !materials.IsAvailable ||
                Navigation.Strip(x, y, world.WidthTiles, world.HeightTiles, direction) is not { } bounds ||
                await World.Tiles.CaptureAsync(bounds, token) is not { } strip ||
                Navigation.Find(strip.Tiles, bounds, materials.Tiles, direction, levels) is not { } target)
                return cmd.Error(GetString("No clear landing spot found."));

            if (player.Refresh() is not { IsDead: false } live || !cmd.Principal.HasPermission(permission) ||
                Math.Abs(live.Position.X - player.Position.X) > 32 || Math.Abs(live.Position.Y - player.Position.Y) > 32 ||
                !(await live.TeleportAsync(target.Destination, token)).IsSuccess)
                return cmd.Error(GetString("Teleport failed."));
            if (live.HasPermission(Permissions.TpBack)) state.Remember(live.Position, settings.Current.BackPositionHistory);
            return cmd.Success(GetString("Levels crossed: {0}.", target.Levels));
        }
        finally { state.EndNavigation(); }
    }

    private async ValueTask<CommandExecutionResult> BackAsync(PluginCommandContext cmd, CancellationToken token)
    {
        int steps = 1;
        if (cmd.Player is not { SessionId: not null, IsDead: false } player || cmd.Arguments.Count > 1 ||
            cmd.Arguments.Count == 1 && (!int.TryParse(cmd.Arguments[0], out steps) || steps < 1)) return cmd.Usage();
        var state = State(player);
        if (!state.BeginNavigation()) return cmd.Error(GetString("A teleport is already in progress."));
        try
        {
            if (state.Back(steps) is not { } back) return cmd.Error(GetString("No previous location recorded."));
            if (!(await player.TeleportAsync(back.Position, token)).IsSuccess)
                return cmd.Error(GetString("Teleport failed."));
            state.CommitBack(back.Id, back.Steps);
            return cmd.Success(GetString("Steps back: {0}.", back.Steps));
        }
        finally { state.EndNavigation(); }
    }

    private CommandExecutionResult Ruler(PluginCommandContext cmd)
    {
        if (cmd.Player is not { SessionId: not null } player) return cmd.Usage();
        var state = State(player);
        if (cmd.Arguments.Count == 0)
            return state.Measure() is { } m
                ? cmd.Reply(GetString("Width: {0}, height: {1}, diagonal: {2:F3}.", m.Width, m.Height, m.Distance))
                : cmd.Error(GetString("Set both ruler points first."));
        if (cmd.Arguments.Count != 1 || cmd.Arguments[0] is not ("1" or "2")) return cmd.Usage();
        int number = cmd.Arguments[0] == "1" ? 1 : 2;
        if (!World.Tiles.Events.SelectNextTile(player, point =>
        {
            if (!player.HasPermission(Permissions.Ruler)) return;
            state.Select(number, point);
            player.SendMessage(GetString("Point {0} set at ({1}, {2}).", number, point.X, point.Y));
        })) return cmd.Error(GetString("Tile selection is unavailable."));
        return cmd.Reply(GetString("Hit a block or place wire to mark point {0}.", number));
    }

    private async ValueTask<CommandExecutionResult> SendAsync(PluginCommandContext cmd, CancellationToken token)
    {
        if (cmd.Arguments.Count == 0) return cmd.Usage();
        bool explicitColor = cmd.Arguments[0].Contains(',');
        ChatColor color = new(255, 255, 255);
        if (explicitColor)
        {
            if (!TryColor(cmd.Arguments[0], out color)) return cmd.Error(GetString("Invalid RGB color."));
        }
        else if (cmd.Player?.Account is { } account)
        {
            var group = await Identity.FindGroupAsync(account.GroupName, token);
            if (group?.Presentation.Color is { } hex && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out int rgb))
                color = new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        string message = string.Join(" ", cmd.Arguments.Skip(explicitColor ? 1 : 0));
        if (string.IsNullOrWhiteSpace(message) || message.Any(char.IsControl)) return cmd.Usage();
        if (!cmd.Principal.IsServer && (cmd.Player?.Refresh() is null || !cmd.Principal.HasPermission(Permissions.Send)))
            return cmd.Error(GetString("Permission denied."));
        foreach (var player in Players.Online)
            if (player.WorldId == World.Current) player.SendMessage(message, color);
        return CommandExecutionResult.Success;
    }

    private async ValueTask<CommandExecutionResult> KickAllAsync(PluginCommandContext cmd, CancellationToken token)
    {
        if (!KickPolicy.TryReason(cmd.Arguments, out var reason)) return cmd.Usage();
        PlayerAccountBinding? caller = null;
        if (!cmd.Principal.IsServer)
        {
            if (cmd.Player is not { } sender || !Authentication.TryGetAuthentication(sender.Snapshot, out var binding) ||
                !sender.HasPermission(Permissions.KickAll)) return cmd.Error(GetString("Permission denied."));
            caller = binding;
        }
        if (!Identity.GroupsAvailable || !Identity.AccountsAvailable || !Identity.AuthenticatedPermissionsAvailable ||
            !Identity.TemporaryGroupChangesAvailable || Interlocked.Exchange(ref kickInProgress, 1) != 0)
            return cmd.Error(GetString("Kickall is currently unavailable."));
        try
        {
            var eligible = KickPolicy.EligibleGroups(await Identity.SnapshotGroupsAsync(token));
            int kicked = 0, skipped = 0, failed = 0;
            foreach (var player in Players.Online)
            {
                token.ThrowIfCancellationRequested();
                if (player.WorldId != World.Current) continue;
                if (!Authentication.TryGetAuthentication(player.Snapshot, out var target) ||
                    !KickPolicy.IsOtherAccount(caller, target) ||
                    await Identity.FindTemporaryGroupAsync(target.AccountId, token) is not null ||
                    player.Account is not { } account || account.Id != target.AccountId || !eligible.Contains(account.GroupName) ||
                    !KickPolicy.CanRemove(key => Identity.TryHasAuthenticatedPermission(player.Snapshot, key, out var granted)
                        ? granted : null) ||
                    !Authentication.TryGetAuthentication(player.Snapshot, out var current) || current != target)
                {
                    skipped++;
                    continue;
                }
                if (caller is { } issuer && (cmd.Player is not { } sender ||
                    !Authentication.TryGetAuthentication(sender.Snapshot, out var live) || live != issuer ||
                    !sender.HasPermission(Permissions.KickAll))) return cmd.Error(GetString("Permission denied."));
                if ((await player.KickAsync(reason, token)).IsSuccess) kicked++;
                else failed++;
            }
            return cmd.Reply(GetString("Kicked: {0}. Skipped: {1}. Failed: {2}.", kicked, skipped, failed));
        }
        finally { Volatile.Write(ref kickInProgress, 0); }
    }

    internal static bool TryColor(string rgb, out ChatColor color)
    {
        color = default;
        var parts = rgb.Split(',');
        if (parts.Length != 3 || !byte.TryParse(parts[0], out byte r) ||
            !byte.TryParse(parts[1], out byte g) || !byte.TryParse(parts[2], out byte b)) return false;
        color = new(r, g, b);
        return true;
    }

    private CommandExecutionResult Find(PluginCommandContext cmd)
    {
        if (!Search.Parse(cmd.Arguments, out var mode, out var term, out var page)) return cmd.Usage();
        var results = Search.Page(mode, term, page, World.Materials, mode == "c" ? Commands.Snapshot() : []);
        if (results.Pages == 0) return cmd.Reply(GetString("No matches found."));
        if (page > results.Pages) return cmd.Usage();
        var header = GetString("Search results ({0}/{1})", page, results.Pages);
        return CommandExecutionResult.WithMessages([header, .. results.Lines.Select(line => GetString("{0}", line))]);
    }
}
