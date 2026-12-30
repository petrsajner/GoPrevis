using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GoPrevis;

/// <summary>A folder of the scene tree. It only keeps things in order: what is in it does not move with it.</summary>
public sealed class SceneFolderData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Folder";
    /// <summary>The folder this one is in. Empty: right in its section.</summary>
    public string ParentId { get; set; } = "";
    /// <summary>Section of the tree the folder is listed in, whatever is inside.</summary>
    public string Section { get; set; } = SceneFolders.Props;
    /// <summary>Hides everything inside without touching the settings of the single objects.</summary>
    public bool Hidden { get; set; }
    public bool Locked { get; set; }
    /// <summary>How the tree was left. Not a change of the scene.</summary>
    public bool Collapsed { get; set; }
    public SceneFolderData Copy() => (SceneFolderData)MemberwiseClone();
}

public static class SceneFolders
{
    public const string Cameras = "cameras", Characters = "characters", Props = "set", Lights = "lights";
    public static readonly (string Id, string Label)[] Sections = { (Cameras, "Cameras"), (Characters, "Characters"), (Props, "Set & props"), (Lights, "Lights") };
    public static readonly StringComparer NaturalOrder = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);
    static readonly Regex Separator = new(@"\s*\|\s*|\s+[·•–—-]\s+", RegexOptions.Compiled);
    static readonly Regex TrailingNumber = new(@"^(.*\S)\s+\d+$", RegexOptions.Compiled);

    public static bool Inside(IReadOnlyList<SceneFolderData> folders, string id, string ancestorId)
    {
        for (int step = 0; id != "" && step <= folders.Count; step++)
        {
            if (id == ancestorId) return true;
            id = folders.FirstOrDefault(f => f.Id == id)?.ParentId ?? "";
        }
        return false;
    }

    /// <summary>
    /// Groups things by how their names begin: "02 | Throne room | window" and its neighbours go into 02, a numbered row
    /// "Lane divider 1, 2, 3" into Lane divider. A folder needs three things that belong together.
    /// </summary>
    public static List<(string Id, string[] Path)> SortByName(IEnumerable<(string Id, string Name)> items)
    {
        var result = new List<(string, string[])>();
        void Sort(List<(string Id, string[] Parts)> group, string[] path)
        {
            foreach (var same in group.GroupBy(i => i.Parts.Length > 0 ? i.Parts[0] : "", StringComparer.OrdinalIgnoreCase))
            {
                var members = same.ToList();
                // A folder with a single folder in it would only add a click.
                if (same.Key == "" || members.Count < 3 || path.Length > 0 && members.Count == group.Count) { foreach (var item in members) Series(item, path); continue; }
                Sort(members.Select(i => (i.Id, i.Parts[1..])).ToList(), path.Append(members[0].Parts[0]).ToArray());
            }
        }
        var rows = new List<(string Id, string Name, string[] Path)>();
        void Series((string Id, string[] Parts) item, string[] path) => rows.Add((item.Id, string.Join(" ", item.Parts), path));
        Sort(items.Select(i => (i.Id, Separator.Split(i.Name.Trim()).Where(p => p != "").ToArray())).ToList(), Array.Empty<string>());
        foreach (var place in rows.GroupBy(r => string.Join("\u0001", r.Path)))
            foreach (var series in place.GroupBy(r => TrailingNumber.Match(r.Name) is { Success: true } match ? match.Groups[1].Value : "", StringComparer.OrdinalIgnoreCase))
            {
                bool row = series.Key != "" && series.Count() >= 3 && series.Count() < (series.First().Path.Length == 0 ? int.MaxValue : place.Count());
                foreach (var item in series)
                {
                    var path = row ? item.Path.Append(series.Key).ToArray() : item.Path;
                    if (path.Length > 0) result.Add((item.Id, path));
                }
            }
        return result;
    }

    /// <summary>The name without what the folders above it already say.</summary>
    public static string ShortName(string name, IEnumerable<string> path)
    {
        string rest = name;
        foreach (string folder in path)
        {
            if (!rest.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
            var gap = Separator.Match(rest, folder.Length);
            if (gap.Success && gap.Index == folder.Length && gap.Index + gap.Length < rest.Length) rest = rest[(gap.Index + gap.Length)..];
        }
        return rest;
    }
}
