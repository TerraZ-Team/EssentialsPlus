using Vega.Contracts.Accounts;
using Vega.Contracts.Authorization;

namespace EssentialsPlus;

internal static class KickPolicy
{
    // Registration requires the unsuffixed permission, the maximum level in EssentialsPlus.
    private static readonly string[] Protected =
    [
        Permissions.KickAll, Permissions.KickAll + ".2147483647", "vega.admin.nokick",
        "vega.admin.kick", "vega.admin.mute", "vega.admin.ban", "vega.su",
        "vega.accounts.manage", "vega.groups.manage", "vega.server.stop"
    ];

    public static HashSet<string> EligibleGroups(IReadOnlyList<GroupSnapshot> groups)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? parent = null;
        foreach (var name in new[] { "guest", "default", "vip" })
        {
            var group = groups.FirstOrDefault(g => name.Equals(g.Name, StringComparison.OrdinalIgnoreCase));
            if (group is null || !string.Equals(group.ParentName, parent, StringComparison.OrdinalIgnoreCase) ||
                group.Permissions.Any(p => p.Contains('*') || p.StartsWith("vega.admin.", StringComparison.OrdinalIgnoreCase)
                    || Protected.Contains(p, StringComparer.OrdinalIgnoreCase))) break;
            if (parent is not null) result.Add(name);
            parent = name;
        }
        return result;
    }

    public static bool IsOtherAccount(PlayerAccountBinding? caller, PlayerAccountBinding target) =>
        target.AccountId.Value != 0 && target.AuthenticationId != Guid.Empty && target.SessionId.Value != Guid.Empty &&
        (caller is null || caller.Value.AccountId != target.AccountId && caller.Value.PlayerId != target.PlayerId &&
            caller.Value.SessionId != target.SessionId);

    // Authentication can become unavailable during a lookup. Require a positive read as well.
    public static bool CanRemove(Func<string, bool?> permission) =>
        permission("vega.commands.help") is true && Protected.All(key => permission(key) is false);

    public static bool TryReason(IReadOnlyList<string> arguments, out string reason)
    {
        var text = string.Join(" ", arguments).Trim();
        reason = text.Length == 0 ? "Kicked: No reason." : "Kicked: " + text;
        return !text.StartsWith('-') && text.Length <= 240 && !text.Any(char.IsControl);
    }
}
