using Vega.Contracts.Players;
using Vega.Contracts.Worlds;

namespace EssentialsPlus;

internal sealed class SessionState(Guid authenticationId = default)
{
    internal Guid AuthenticationId { get; } = authenticationId;

    // A player can sign out and back in before the host delivers the previous logout notification.
    internal SessionState ForAuthentication(Guid current) => AuthenticationId == current ? this : new(current);

    private readonly Lock gate = new();
    private readonly List<(long Id, PlayerPosition Position)> history = [];
    private long sequence;
    private WorldTilePosition? first, second;
    private (string Command, PlayerPosition Position)? pending;
    private int navigating;

    internal bool BeginNavigation() => Interlocked.Exchange(ref navigating, 1) == 0;
    internal void EndNavigation() => Volatile.Write(ref navigating, 0);

    internal void Observe(string command, PlayerPosition position)
    {
        lock (gate) pending = (command, position);
    }

    internal void Complete(string command, bool succeeded, int limit)
    {
        lock (gate)
        {
            if (pending is not { } origin || origin.Command != command) return;
            pending = null;
            if (succeeded) Remember(origin.Position, limit);
        }
    }

    internal void Remember(PlayerPosition position, int limit)
    {
        lock (gate)
        {
            if (limit > 0 && (history.Count == 0 || history[^1].Position != position))
                history.Add((++sequence, position));
            if (history.Count > limit) history.RemoveRange(0, history.Count - limit);
        }
    }

    internal (long Id, PlayerPosition Position, int Steps)? Back(int steps, int limit)
    {
        lock (gate)
        {
            if (history.Count > limit) history.RemoveRange(0, history.Count - limit);
            if (history.Count == 0) return null;
            steps = Math.Min(steps, history.Count);
            return (history[^steps].Id, history[^steps].Position, steps);
        }
    }

    internal void CommitBack(long id, int steps)
    {
        // Keep newer entries recorded while the host was applying the teleport.
        lock (gate)
        {
            int index = history.FindIndex(candidate => candidate.Id == id);
            if (index >= 0) history.RemoveRange(index, steps);
        }
    }

    internal void Select(int number, WorldTilePosition point)
    {
        lock (gate)
        {
            if (number == 1) first = point;
            else second = point;
        }
    }

    internal (int Width, int Height, double Distance)? Measure()
    {
        lock (gate)
        {
            if (first is not { } a || second is not { } b) return null;
            int width = Math.Abs(a.X - b.X) + 1, height = Math.Abs(a.Y - b.Y) + 1;
            return (width, height, Math.Sqrt((double)width * width + (double)height * height));
        }
    }
}
