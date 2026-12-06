using System.Runtime.CompilerServices;
using DirHealth.Desktop.Components;
using DirHealth.Desktop.Core.AD.Models;
using DirHealth.Desktop.Core.Export;

namespace DirHealth.Desktop.ViewModels.Tables;

/// <summary>Text and colour role of a status chip in a table cell (R5, design review M5).</summary>
public readonly record struct CellChip(string Text, Tone Kind);

/// <summary>
/// Marks a column of <see cref="ViewColumns"/>/<see cref="UserColumns"/> as a status column (R5): the
/// grid shows a <see cref="StatusChip"/> instead of plain text where the mapping returns a chip, and
/// the plain cell text where it returns null. Grid only — the column itself (header, value, export
/// text) is unchanged, so CSV/XLSX exports stay byte-for-byte the same.
/// </summary>
public static class ChipColumns
{
    // Keyed by the column instance: the column definitions are static, so this never grows.
    private static readonly ConditionalWeakTable<ITableColumn, Func<object, CellChip?>> Map = new();

    /// <summary>Registers <paramref name="chip"/> for <paramref name="column"/> and returns the column.</summary>
    public static TableColumn<T> Chip<T>(TableColumn<T> column, Func<T, CellChip?> chip) where T : class
    {
        Map.AddOrUpdate(column, row => row is T t ? chip(t) : null);
        return column;
    }

    public static bool IsChipColumn(ITableColumn column) => Map.TryGetValue(column, out _);

    /// <summary>The chip for a row in this column; null = show the plain cell text.</summary>
    public static CellChip? For(ITableColumn column, object? row) =>
        row is not null && Map.TryGetValue(column, out var f) ? f(row) : null;
}

/// <summary>
/// The chip mappings of the list views (R5). Pure functions, tested in RedesignR5Tests. Colour only
/// says how notable a value is; the text always says what it is (never colour alone).
/// Chips only for deviations (polish P2, re-review NM1): the normal state of a column (enabled account,
/// active GPO) returns null and shows as plain text, so colour in a table always means "look here".
/// </summary>
public static class CellChips
{
    /// <summary>Disabled account: notable (warn). Enabled is the normal state — plain "Yes", no chip.</summary>
    public static CellChip? Enabled(bool enabled) => enabled ? null : new("Disabled", Tone.Warn);

    /// <summary>End-of-life OS: no more security updates (the scan rates it High); otherwise plain "No".</summary>
    public static CellChip? EndOfLife(bool eol) => eol ? new("End of life", Tone.High) : null;

    /// <summary>Domain controller flag of a computer account; otherwise plain "No".</summary>
    public static CellChip? DomainController(bool dc) => dc ? new("Domain controller", Tone.Info) : null;

    /// <summary>
    /// Days until the password expires, in the password report (design review M6): an expired password
    /// is not "expiring". Thresholds mirror DaysToExpiryColorConverter (14 / 30 / 60 days).
    /// </summary>
    public static CellChip? PasswordExpiry(int? days) => days switch
    {
        null     => null,
        < 0      => new($"Expired {-days.Value} d ago", Tone.Critical),
        0        => new("Expires today", Tone.High),
        < 14     => new(Days(days.Value), Tone.High),
        < 30     => new(Days(days.Value), Tone.Warn),
        < 60     => new(Days(days.Value), Tone.Neutral),
        _        => new(Days(days.Value), Tone.Ok),
    };

    /// <summary>User list: only an already expired password gets a chip; the day count stays plain.</summary>
    public static CellChip? ExpiredOnly(int? days) => days is < 0 ? PasswordExpiry(days) : null;

    /// <summary>"Password Expiry" status column of the user list: no expiry date (warn), unreadable (failed).</summary>
    public static CellChip? ExpiryStatus(AdUser u) => u.PasswordExpiryStatus switch
    {
        AdUser.NoExpiryText         => new(AdUser.NoExpiryText, Tone.Warn),
        AdUser.UnreadableExpiryText => new(AdUser.UnreadableExpiryText, Tone.Failed),
        _                           => null,
    };

    /// <summary>GPO status: orphaned = linked nowhere (warn), disabled = neutral; active is the normal
    /// state and stays plain text (polish P2).</summary>
    public static CellChip? GpoStatus(string status) => status switch
    {
        "Orphaned" => new("Orphaned", Tone.Warn),
        "Disabled" => new("Disabled", Tone.Neutral),
        _          => null,
    };

    /// <summary>Trust type: a downlevel (NT4) trust has no Kerberos and no SID filtering by default (warn).</summary>
    public static CellChip? TrustType(string type) =>
        type.StartsWith("Downlevel", StringComparison.OrdinalIgnoreCase) ? new(type, Tone.Warn) : null;

    /// <summary>Forest trust flag; otherwise plain "No".</summary>
    public static CellChip? ForestTrust(bool forest) => forest ? new("Forest trust", Tone.Info) : null;

    /// <summary>Member type: a nested group widens the membership beyond what the list shows (info).</summary>
    public static CellChip? MemberType(string type) =>
        string.Equals(type, "Group", StringComparison.OrdinalIgnoreCase) ? new("Group", Tone.Info) : null;

    /// <summary>Privileged-groups row status: group not resolved = the query failed for it, empty = neutral.</summary>
    public static CellChip? PrivilegedStatus(string status) =>
        status.StartsWith("Not found", StringComparison.OrdinalIgnoreCase) ? new(status, Tone.Failed)
        : status == "No members" ? new(status, Tone.Neutral)
        : null;

    /// <summary>Timeline action: a newly created account is the notable event (info).</summary>
    public static CellChip? ChangeAction(string action) =>
        action == "Created" ? new("Created", Tone.Info) : null;

    private static string Days(int d) => d == 1 ? "in 1 day" : $"in {d} days";
}
