using CommunityToolkit.Mvvm.ComponentModel;
using DirHealth.Desktop.Core.AD.Models;

namespace DirHealth.Desktop.ViewModels;

/// <summary>One OU in the OU tree (R5, design review M8).</summary>
public partial class OuNode : ObservableObject
{
    public OuNode(AdOU ou, int depth) { Ou = ou; Depth = depth; }

    public AdOU   Ou    { get; }
    public int    Depth { get; }
    public string Name  => Ou.Name;
    public OuNode? Parent { get; internal set; }
    public List<OuNode> Children { get; } = [];

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Builds the OU tree from the flat OU list (R5): the parent of an OU is the DN after its first RDN;
/// an OU whose parent is not in the list (domain root, container) is a root. Pure, tested in
/// RedesignR5Tests. Counts are not part of it — they are loaded on selection (performance invariant).
/// </summary>
public static class OuTree
{
    /// <param name="all">Every loaded OU.</param>
    /// <param name="visible">OUs that match the filter; null = no filter. Their ancestors stay in the tree
    /// so a match is always shown where it lives, and a filtered tree is expanded.</param>
    public static List<OuNode> Build(IReadOnlyList<AdOU> all, IReadOnlyCollection<AdOU>? visible = null)
    {
        var byDn = new Dictionary<string, AdOU>(StringComparer.OrdinalIgnoreCase);
        foreach (var ou in all) byDn.TryAdd(ou.DistinguishedName, ou);

        HashSet<string>? keep = null;
        if (visible is not null)
        {
            keep = new(StringComparer.OrdinalIgnoreCase);
            foreach (var ou in visible)
                for (var dn = ou.DistinguishedName; dn is not null && byDn.ContainsKey(dn) && keep.Add(dn); dn = ParentDn(dn)) { }
        }

        var nodes = new Dictionary<string, OuNode>(StringComparer.OrdinalIgnoreCase);
        OuNode NodeFor(AdOU ou)
        {
            if (nodes.TryGetValue(ou.DistinguishedName, out var n)) return n;
            var parentDn = ParentDn(ou.DistinguishedName);
            var parent   = parentDn is not null && byDn.TryGetValue(parentDn, out var p) ? NodeFor(p) : null;
            n = new OuNode(ou, parent is null ? 0 : parent.Depth + 1) { Parent = parent };
            parent?.Children.Add(n);
            nodes[ou.DistinguishedName] = n;
            return n;
        }

        var roots = new List<OuNode>();
        foreach (var ou in byDn.Values)
        {
            if (keep is not null && !keep.Contains(ou.DistinguishedName)) continue;
            var n = NodeFor(ou);
            if (n.Parent is null) roots.Add(n);
        }
        Sort(roots);
        foreach (var r in roots)
            foreach (var n in Walk(r)) n.IsExpanded = keep is not null ? n.Children.Count > 0 : n.Depth == 0;
        return roots;
    }

    /// <summary>The node and everything below it, depth first.</summary>
    public static IEnumerable<OuNode> Walk(OuNode node)
    {
        yield return node;
        foreach (var c in node.Children)
            foreach (var n in Walk(c)) yield return n;
    }

    /// <summary>Deepest nesting level: 1 = only top-level OUs.</summary>
    public static int Levels(IEnumerable<OuNode> roots) =>
        roots.SelectMany(Walk).Select(n => n.Depth + 1).DefaultIfEmpty(0).Max();

    /// <summary>DN without its first RDN (escaped commas "\," stay in the RDN); null for a single RDN.</summary>
    public static string? ParentDn(string dn)
    {
        for (var i = 0; i < dn.Length; i++)
        {
            if (dn[i] == '\\') { i++; continue; }
            if (dn[i] == ',') return i + 1 < dn.Length ? dn[(i + 1)..].TrimStart() : null;
        }
        return null;
    }

    private static void Sort(List<OuNode> list)
    {
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var n in list) Sort(n.Children);
    }
}
