using Vega.Contracts.Players;
using Vega.Contracts.Scenes;
using Vega.Contracts.Worlds;

namespace EssentialsPlus;

internal enum Direction { Down, Left, Right, Up }

internal static class Navigation
{
    // Match Vega's 40-tile world guard. Only the narrow strip along the requested axis is read.
    internal static SceneBounds? Strip(int x, int y, int width, int height, Direction direction)
    {
        if (x < 40 || x > width - 42 || y < 40 || y > height - 43) return null;
        return direction switch
        {
            Direction.Left => new(40, y, x - 40 + 2, 3),
            Direction.Right => new(x, y, width - 40 - x, 3),
            Direction.Up => new(x, 40, 2, y - 40 + 3),
            _ => new(x, y, 2, height - 40 - y)
        };
    }

    internal static (PlayerPosition Destination, int Levels)? Find(SceneTileArea strip, SceneBounds bounds,
        IReadOnlyList<WorldTileMaterial> types, Direction direction, int levels)
    {
        bool horizontal = direction is Direction.Left or Direction.Right;
        int end = horizontal ? strip.Width - 2 : strip.Height - 3;
        int increment = direction is Direction.Left or Direction.Up ? -1 : 1;
        int start = increment < 0 ? end : direction == Direction.Down ? 3 : 1;
        bool crossed = false;
        int found = 0, destination = -1;
        for (int i = start; i >= 0 && i <= end && found < levels; i += increment)
        {
            bool clear = Empty(strip, types, horizontal ? i : 0, horizontal ? 0 : i);
            // Going down, land in the last open space just above the next floor.
            if (direction == Direction.Down ? clear : !clear) crossed = true;
            else if (crossed)
            {
                destination = direction == Direction.Down ? i - 1 : i;
                crossed = false;
                found++;
            }
        }
        if (found == 0) return null;
        int x = bounds.X + (horizontal ? destination : 0);
        int y = bounds.Y + (horizontal ? 0 : destination);
        return (new PlayerPosition(x * 16 + (direction == Direction.Left ? 12 : 0), y * 16 + (horizontal ? 0 : 6)), found);
    }

    private static bool Empty(SceneTileArea area, IReadOnlyList<WorldTileMaterial> types, int x, int y)
    {
        for (int dy = 0; dy < 3; dy++)
        for (int dx = 0; dx < 2; dx++)
        {
            var tile = area[x + dx, y + dy];
            if (tile.LiquidAmount != 0 || (tile.Flags & SceneTileFlags.Active) != 0 &&
                (tile.TileType >= types.Count || types[tile.TileType].Solid)) return false;
        }
        return true;
    }
}
