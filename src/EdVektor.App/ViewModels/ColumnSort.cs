using System.Globalization;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>What a <c>SortHeader</c> needs from a list's sorting, whatever the row type.</summary>
public interface ISortState
{
    string? Column { get; }
    event Action? Changed;
    void Click(string key);
    string Glyph(string key);
}

/// <summary>One sortable column: its key, what it sorts by and which way its first click goes.</summary>
public sealed record SortColumn<T>(string Key, Func<T, object?> By, bool DescendingFirst = false);

/// <summary>
/// Click-to-sort column headings for a list (see <c>Controls/SortHeader</c>). A click on a heading sorts by that column,
/// another click turns the order round. The choice is saved per list, so the list is sorted the same way after a restart.
/// While no column is chosen the list keeps its own order.
/// </summary>
public sealed class ColumnSort<T> : ISortState
{
    private const string StateFile = "column-sorts.json";
    private static readonly object FileLock = new();

    private readonly string _list;
    private readonly Dictionary<string, SortColumn<T>> _columns;
    private readonly Action _changed;

    /// <param name="list">The list's name in the saved file.</param>
    /// <param name="changed">Called after a click so the list can be ordered again.</param>
    public ColumnSort(string list, Action changed, params SortColumn<T>[] columns)
    {
        _list = list;
        _changed = changed;
        _columns = columns.ToDictionary(c => c.Key);
        var saved = Load();
        if (saved is not null && _columns.ContainsKey(saved.Column))
        {
            Column = saved.Column;
            Descending = saved.Descending;
        }
    }

    /// <summary>The order the list starts in until a heading has been clicked (nothing is saved for it).</summary>
    public ColumnSort<T> Start(string key, bool descending)
    {
        if (Column is null && _columns.ContainsKey(key))
        {
            Column = key;
            Descending = descending;
        }
        return this;
    }

    public string? Column { get; private set; }
    public bool Descending { get; private set; }

    /// <summary>Raised when the chosen column or direction changes, so the headings can redraw their arrows.</summary>
    public event Action? Changed;

    public void Click(string key)
    {
        if (!_columns.TryGetValue(key, out var col)) return;
        if (Column == key) Descending = !Descending;
        else
        {
            Column = key;
            Descending = col.DescendingFirst;
        }
        Save();
        Changed?.Invoke();
        _changed();
    }

    public string Glyph(string key) => Column != key ? "" : Descending ? " ▼" : " ▲";

    /// <summary>The rows in the chosen order, or as they came when no column is chosen.</summary>
    public IEnumerable<T> Apply(IEnumerable<T> rows)
    {
        if (Column is null || !_columns.TryGetValue(Column, out var col)) return rows;
        return Descending
            ? rows.OrderByDescending(col.By, KeyComparer.Instance)
            : rows.OrderBy(col.By, KeyComparer.Instance);
    }

    private sealed record Saved(string Column, bool Descending);

    private Saved? Load()
    {
        lock (FileLock)
            return SavedState.Load<Dictionary<string, Saved>>(StateFile)?.GetValueOrDefault(_list);
    }

    private void Save()
    {
        lock (FileLock)
        {
            var all = SavedState.Load<Dictionary<string, Saved>>(StateFile) ?? [];
            all[_list] = new Saved(Column!, Descending);
            SavedState.Save(StateFile, all);
        }
    }

    /// <summary>Text without regard to case, numbers and dates by value, empty cells last whichever way it sorts.</summary>
    private sealed class KeyComparer : IComparer<object?>
    {
        public static readonly KeyComparer Instance = new();

        public int Compare(object? a, object? b)
        {
            if (a is null) return b is null ? 0 : -1;
            if (b is null) return 1;
            if (a is string x && b is string y) return string.Compare(x, y, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);
            return a is IComparable c ? c.CompareTo(b) : 0;
        }
    }
}
