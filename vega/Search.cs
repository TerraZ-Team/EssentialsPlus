using EssentialsPlus.Utils;
using Vega.Contracts.Commands;
using Vega.Contracts.Worlds;

namespace EssentialsPlus;

internal static class Search
{
    internal static bool Parse(IReadOnlyList<string> args, out string mode, out string term, out int page)
    {
        mode = term = "";
        page = 1;
        if (args.Count < 2) return false;
        mode = args[0].TrimStart('!', '-').ToLowerInvariant() switch
        {
            "c" or "command" => "c",
            "i" or "item" => "i",
            "t" or "tile" => "t",
            "w" or "wall" => "w",
            "pa" or "paint" => "pa",
            _ => ""
        };
        int terms = args.Count - 1;
        if (terms > 1 && int.TryParse(args[^1], out int number))
        {
            page = number;
            terms--;
        }
        term = string.Join(" ", args.Skip(1).Take(terms));
        return mode != "" && page >= 1 && !string.IsNullOrWhiteSpace(term);
    }

    internal static (int Pages, List<string> Lines) Page(string mode, string term, int page,
        WorldMaterialCatalog catalog, IReadOnlyList<CommandDescriptor> commands)
    {
        const int size = 6;
        int count = 0;
        long start = (long)(page - 1) * size;
        var lines = new List<string>(size);
        bool Match(string name) => name.Contains(term, StringComparison.OrdinalIgnoreCase);
        bool Visible() => count++ >= start && lines.Count < size;
        switch (mode)
        {
            case "c":
                foreach (var c in commands)
                    if ((Match(c.Name) || c.Aliases.Any(Match)) && Visible())
                        lines.Add($"/{c.Name} ({string.Join(", ", c.Permissions)})");
                break;
            case "t":
                foreach (var t in catalog.Tiles)
                    if (Match(t.Name) && Visible()) lines.Add($"{t.Name} ({t.Id})");
                break;
            case "w":
                foreach (var w in catalog.Walls)
                    if (Match(w.Name) && Visible()) lines.Add($"{w.Name} ({w.Id})");
                break;
            case "i":
                foreach (var i in catalog.Items)
                    if ((Match(i.DisplayName) || Match(i.Name)) && Visible()) lines.Add($"{i.DisplayName} ({i.Id})");
                break;
            case "pa":
                for (int i = 0; i < PaintCatalog.Names.Count; i++)
                    if (Match(PaintCatalog.Names[i]) && Visible()) lines.Add($"{PaintCatalog.Names[i]} ({i + 1})");
                break;
        }
        return ((count + size - 1) / size, lines);
    }
}
