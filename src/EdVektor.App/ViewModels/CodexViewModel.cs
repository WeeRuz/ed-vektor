using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>The kinds of codex entry the Codex tab can show.</summary>
public enum CodexKind { All, Biology, Geology, Stars, Planets, Other }

/// <summary>
/// Commander › Discoveries › Codex: everything you have logged in the codex, newest first, with what was new to your codex for the
/// region. Kind, "new only" and the search are saved between runs.
/// </summary>
public sealed class CodexViewModel : ObservableObject
{
    private const string StateFile = "exobiology-codex.json";

    private readonly ExobiologyService _service;
    private CodexKind _kind;
    private bool _newOnly;
    private string _search;

    public CodexViewModel(ExobiologyService service)
    {
        _service = service;
        var saved = SavedState.Load<Saved>(StateFile);
        _kind = saved?.Kind ?? CodexKind.All;
        _newOnly = saved?.NewOnly ?? false;
        _search = saved?.Search ?? "";
        Kinds =
        [
            new(CodexKind.All, "All", this),
            new(CodexKind.Biology, "Biology", this),
            new(CodexKind.Geology, "Geology", this),
            new(CodexKind.Stars, "Stars", this),
            new(CodexKind.Planets, "Planets", this),
            new(CodexKind.Other, "Other", this),
        ];
        ToggleNewCommand = new RelayCommand(() => NewOnly = !NewOnly);
        ClearSearchCommand = new RelayCommand(() => Search = "");
        Sort = new ColumnSort<CodexRow>("codex", Rebuild,
            new("When", r => r.Record.Timestamp, DescendingFirst: true),
            new("Entry", r => r.Name),
            new("Type", r => r.KindText),
            new("System", r => r.System),
            new("Body", r => r.BodyText),
            new("Region", r => r.Region)).Start("When", descending: true);
        service.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(CodexKind Kind, bool NewOnly, string? Search);

    public ObservableCollection<CodexRow> Entries { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); newest first until one is chosen.</summary>
    public ColumnSort<CodexRow> Sort { get; }
    public IReadOnlyList<CodexKindChoice> Kinds { get; }
    public RelayCommand ToggleNewCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    public CodexKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            Save();
            Rebuild();
        }
    }

    public bool NewOnly
    {
        get => _newOnly;
        set
        {
            if (!Set(ref _newOnly, value)) return;
            Save();
            Rebuild();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            Save();
            Rebuild();
        }
    }

    public bool IsLoading => !_service.IsReady;
    public bool HasEntries => Entries.Count > 0;
    public bool HasNone => _service.IsReady && Entries.Count == 0;
    public bool HasSearch => _search.Length > 0;
    public string NewOnlyLabel { get; private set; } = "";
    public string SummaryText { get; private set; } = "";
    public string NewText { get; private set; } = "";
    public string VoucherText { get; private set; } = "";
    public string RegionsText { get; private set; } = "";
    public string RegionsTip { get; private set; } = "";

    public string NoneText => _service.Tracker.Codex.Count == 0
        ? "Nothing in the codex yet. Scan a star, a planet or a plant and the codex entry shows up here."
        : "No entries match.";

    private void Save() => SavedState.Save(StateFile, new Saved(_kind, _newOnly, _search.Length > 0 ? _search : null));

    private void Rebuild()
    {
        var all = _service.Tracker.Codex;
        var news = all.Where(c => c.IsNew).ToList();
        var regions = all.Where(c => c.Region.Length > 0).GroupBy(c => c.Region).OrderByDescending(g => g.Count()).ToList();
        var vouchers = all.Sum(c => c.Voucher);
        SummaryText = all.Count == 0 ? "" : $"{all.Count:#,0} logged";
        NewText = news.Count == 0 ? "" : $"{news.Count:#,0} new to your codex";
        VoucherText = vouchers == 0 ? "" : $"{Format.CreditsShort(vouchers)} in vouchers";
        RegionsText = regions.Count == 0 ? "" : $"{regions.Count} {(regions.Count == 1 ? "region" : "regions")}";
        RegionsTip = string.Join("\n", regions.Select(g => $"{g.Key} · {g.Count()} logged, {g.Count(c => c.IsNew)} new"));

        var shown = all.Where(c => !_newOnly || c.IsNew).ToList();
        foreach (var k in Kinds) k.Count = k.Kind == CodexKind.All ? shown.Count : shown.Count(c => KindOf(c) == k.Kind);
        NewOnlyLabel = $"New only {news.Count:#,0}";

        var q = _search.Trim();
        Entries.Clear();
        var rows = shown.Where(c => (_kind == CodexKind.All || KindOf(c) == _kind) && Matches(c, q)).Reverse().Select(c => new CodexRow(c));
        foreach (var r in Sort.Apply(rows)) Entries.Add(r);
        foreach (var k in Kinds) k.Refresh();
        OnPropertyChanged(string.Empty);
    }

    private static bool Matches(CodexRecord c, string q) => q.Length == 0
        || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
        || c.System.Contains(q, StringComparison.OrdinalIgnoreCase)
        || c.Region.Contains(q, StringComparison.OrdinalIgnoreCase)
        || c.SubCategory.Contains(q, StringComparison.OrdinalIgnoreCase);

    /// <summary>Sorted by the codex's sub-category (its symbol, so it does not depend on the game's language).</summary>
    public static CodexKind KindOf(CodexRecord c)
    {
        var key = c.SubCategoryKey;
        if (key.Contains("Organic_Structures", StringComparison.OrdinalIgnoreCase)) return CodexKind.Biology;
        if (key.Contains("Geology", StringComparison.OrdinalIgnoreCase)) return CodexKind.Geology;
        if (key.Contains("_Stars", StringComparison.OrdinalIgnoreCase)) return CodexKind.Stars;
        if (key.Contains("Terrestrials", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Gas_Giants", StringComparison.OrdinalIgnoreCase)) return CodexKind.Planets;
        return CodexKind.Other;
    }
}

/// <summary>One of the Codex tab's kinds, with how many entries it holds.</summary>
public sealed class CodexKindChoice(CodexKind kind, string label, CodexViewModel owner) : ObservableObject
{
    public CodexKind Kind { get; } = kind;
    public int Count { get; set; }
    public string Label => $"{label} {Count:#,0}";
    public bool IsActive => owner.Kind == Kind;
    public RelayCommand SelectCommand { get; } = new(() => owner.Kind = kind);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(IsActive));
    }
}

/// <summary>A line of the codex.</summary>
public sealed class CodexRow(CodexRecord record)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public CodexRecord Record { get; } = record;
    public string Name => Record.Name;
    public string KindText => Record.SubCategory;
    public string System => Record.System;
    public string BodyText => Record.Body is { } b && b.StartsWith(Record.System + " ", StringComparison.OrdinalIgnoreCase)
        ? b[(Record.System.Length + 1)..] : Record.Body ?? "";
    public string Region => Record.Region;
    public string WhenText => Record.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public bool IsNew => Record.IsNew;
    public bool IsBiology => CodexViewModel.KindOf(Record) == CodexKind.Biology;
    public string NewTip => "New to your codex for " + (Record.Region.Length > 0 ? Record.Region : "the region")
        + (Record.Voucher > 0 ? $" · voucher {Format.Credits(Record.Voucher)}" : "");
}
