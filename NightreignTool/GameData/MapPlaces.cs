using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using NightreignTool.Services;

namespace NightreignTool.GameData;

/// <summary>A place of one run: where it is, what it is, who waits there.</summary>
public sealed record MapPlace(int Spot, string Kind, string Name, int Icon, Vector2 At, SpotInfo Where)
{
    /// <summary>What the list and the tooltip say.</summary>
    public string Title => Name == "" ? Kind : $"{Kind}: {Name}";
}

/// <summary>A night's circle: where its boss waits, and who it is.</summary>
public sealed record NightCircle(int Night, string Boss, Vector2 At, SpotInfo Where, string Place);

/// <summary>Turns the numbers of a map pattern into names. A night boss is called by the authors' or the community's name of its map; who stands at a boss's place in the open or in a castle's
/// basement depends on the place's variation (<see cref="MapData.PlaceBosses"/>); all other places have the community's names of the game's maps.</summary>
public static partial class MapPlaces
{
    private static readonly Dictionary<int, string> ByIcon = new()
    {
        [42000] = "Church", [42001] = "Church", [42002] = "Ruins", [42003] = "Township", [42004] = "Evergaol", [42005] = "Sorcerer's Rise", [42006] = "Fort", [42009] = "Camp", [42015] = "Field boss",
        [42021] = "Sorcerer's Rise", [42023] = "Great Church", [42024] = "Merchant", [42027] = "Strong field boss", [42047] = "Marsh", [42048] = "Blacksmith Village", [42049] = "Merchant", [42050] = "Incantation Rise", [42052] = "Incantation Rise"
    };

    private static readonly string[] Order =
        ["Night circle", "Strong field boss", "Field boss", "Evergaol", "Church", "Great Church", "Fort", "Ruins", "Camp", "Small Camp", "Blacksmith Village", "Township", "Marsh", "Sorcerer's Rise", "Incantation Rise", "Castle", "Merchant", "Event", "Night Horde"];

    public static int Rank(string kind) => Array.IndexOf(Order, kind) is var at and >= 0 ? at : Order.Length;

    /// <summary>The name of a night boss or Nightlord arena by its map number.</summary>
    public static string BossName(ModData d, int map)
    {
        var name = Own(d, map);
        if (name == "") name = d.Map.PlaceNames.GetValueOrDefault(map, "");
        return Phase().Replace(After(name), "") is var boss && boss != "" ? boss : $"Map {map}";
    }

    [GeneratedRegex(@"\s+phase \d$")] private static partial Regex Phase(); // the arena is named after the boss it starts with

    private static string Own(ModData d, int map) => d.Rows.TryGetValue("SmallBaseMapVariationParam", out var rows) ? rows.GetValueOrDefault(map, "") : "";

    private static string After(string name) => name.IndexOf(" - ", StringComparison.Ordinal) is var at and >= 0 ? name[(at + 3)..].Trim() : "";
    private static string Before(string name) => name.IndexOf(" - ", StringComparison.Ordinal) is var at and >= 0 ? name[..at].Trim() : name.Trim();

    public static IReadOnlyList<MapPlace> Of(ModData d, PatternInfo pattern)
    {
        var places = new List<MapPlace>();
        foreach (var p in pattern.Places)
        {
            int spot = p[0], map = p[1], variation = p[2];
            if (!d.Map.Spots.TryGetValue(spot, out var where)) continue;
            var icon = d.Map.PlaceIcons.GetValueOrDefault(map);
            string known = d.Map.PlaceNames.GetValueOrDefault(map, ""), own = Own(d, map);
            var kind = ByIcon.GetValueOrDefault(icon) ?? Tidy(Before(known != "" ? known : own));
            var who = After(known).Split("; ") is { Length: > 1 } all ? variation < all.Length ? all[variation] : "" : After(known != "" ? known : own);
            if (who.StartsWith("Unused", StringComparison.Ordinal) || who is "Normal" or "DLC") who = "";
            if (d.Map.PlaceBosses.TryGetValue(map, out var ways) && ways.TryGetValue(variation, out var boss)) who = boss.Name;
            if (kind == "" && icon == 0) continue;
            places.Add(new MapPlace(spot, kind, who, icon, RunService.OnMap(where.Gx, where.Gz, where.X, where.Z), where));
        }

        return places.OrderBy(p => Rank(p.Kind)).ThenBy(p => p.Kind).ThenBy(p => p.Name).ToList();

        static string Tidy(string kind) => kind.StartsWith("DLC", StringComparison.Ordinal) ? "Great Hollow" : kind switch { "Map Event" => "Event", "Arena Boss" => "Field boss", "Night Boss" => "Night circle", _ => kind };
    }

    public static IReadOnlyList<NightCircle> Nights(ModData d, PatternInfo pattern)
    {
        var nights = new List<NightCircle>();
        for (var i = 0; i < pattern.Circles.Length; i++)
        {
            if (!d.Map.Circles.TryGetValue(pattern.Circles[i], out var where)) continue;
            var place = d.Rows.TryGetValue("PlayAreaCreateParam", out var rows) ? rows.GetValueOrDefault(pattern.Circles[i], "") : "";
            nights.Add(new NightCircle(i + 1, i < pattern.Bosses.Length && pattern.Bosses[i] > 0 ? BossName(d, pattern.Bosses[i]) : "", RunService.OnMap(where.Gx, where.Gz, where.X, where.Z), where, place[(place.IndexOf(']') + 1)..].Trim()));
        }

        return nights;
    }

    public static readonly IReadOnlyDictionary<int, string> Earths = new Dictionary<int, string>
        { [0] = "No shifting earth", [1] = "Mountaintop", [2] = "Crater", [3] = "Rotted Woods", [5] = "Noklateo", [4] = "Great Hollow" };

    public static string Nightlord(ModData d, PatternInfo p) =>
        d.Nightlords.FirstOrDefault(n => n.Id == p.Boss) is { } n ? $"{n.Name} ({n.Boss}){(n.Everdark ? ", Everdark" : "")}" : $"Nightlord {p.Boss}";
}
