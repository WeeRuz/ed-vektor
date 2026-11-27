using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>One companion file as the Logbook shows it. Changed only on the UI thread.</summary>
public sealed class CompanionFileState(CompanionFileInfo info) : ObservableObject
{
    private bool _exists;
    private DateTime? _written;
    private long _size;
    private CompanionContent _content = CompanionContent.Empty;
    private string[] _jsonLines = [];

    public CompanionFileInfo Info { get; } = info;
    public string Name => Info.Name;
    public string About => Info.About;

    public bool Exists { get => _exists; private set => Set(ref _exists, value); }
    public CompanionContent Content { get => _content; private set => Set(ref _content, value); }

    /// <summary>The indented JSON, one entry per line (shown in a virtualised list).</summary>
    public string[] JsonLines { get => _jsonLines; private set => Set(ref _jsonLines, value); }

    public string Summary => Exists ? Content.Summary : "Not written yet";

    public string WrittenText => _written is { } t
        ? (t.Date == DateTime.Today ? t.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
        : "—";

    public string SizeText => _size < 1024 ? $"{_size} B" : $"{_size / 1024.0:0.#} KB";

    public string ListTitle => Content.ListName is { } n ? $"{n} ({Content.Items.Count:#,0})" : "";
    public bool HasList => Content.Items.Count > 0;

    internal void Update(bool exists, DateTime? written, long size, CompanionContent content)
    {
        Exists = exists;
        _written = written;
        _size = size;
        Content = content;
        JsonLines = content.Json.Length == 0 ? [] : content.Json.Split('\n');
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(WrittenText));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(HasList));
    }
}

/// <summary>
/// Follows the companion files next to the journal (Status.json, Market.json …). Checks once a second, in the
/// background, which files the game has rewritten; reads and parses only those, then updates
/// <see cref="Files"/> on the UI thread. Follows the journal folder when it changes in Settings.
/// </summary>
public sealed class CompanionFileService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private CancellationTokenSource? _run;

    public CompanionFileService(JournalService journal)
    {
        Files = CompanionFiles.All.Select(i => new CompanionFileState(i)).ToList();
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JournalService.Folder)) Start(journal.Folder);
        };
        if (journal.Folder.Length > 0) Start(journal.Folder);
    }

    public IReadOnlyList<CompanionFileState> Files { get; }

    /// <summary>A file's content changed (on the UI thread).</summary>
    public event Action? Changed;

    private void Start(string folder)
    {
        _run?.Cancel();
        _run = new CancellationTokenSource();
        var token = _run.Token;
        Task.Run(() => RunAsync(folder, token), token);
    }

    private async Task RunAsync(string folder, CancellationToken token)
    {
        // What each file looked like when last read: (exists, last write, length).
        var seen = new (bool, DateTime, long)?[Files.Count];
        try
        {
            using var timer = new PeriodicTimer(PollInterval);
            do
            {
                var updates = new List<(int Index, bool Exists, DateTime? Written, long Size, CompanionContent Content)>();
                for (var i = 0; i < Files.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var path = Path.Combine(folder, Files[i].Name);
                    var info = new FileInfo(path);
                    var key = info.Exists ? (true, info.LastWriteTimeUtc, info.Length) : (false, DateTime.MinValue, 0L);
                    if (seen[i] == key) continue;
                    if (!info.Exists)
                    {
                        seen[i] = key;
                        updates.Add((i, false, null, 0, CompanionContent.Empty));
                        continue;
                    }
                    // Locked or half-written: leave it unseen so the next check reads it again.
                    if (ReadShared(path) is not { } text) continue;
                    var content = CompanionFiles.Parse(Files[i].Name, text);
                    seen[i] = content.IsReadable ? key : null;
                    updates.Add((i, true, info.LastWriteTime, info.Length, content));
                }
                if (updates.Count > 0)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        foreach (var u in updates) Files[u.Index].Update(u.Exists, u.Written, u.Size, u.Content);
                        Perf.Raise(Changed, "Companion files");
                    });
                }
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
            // Folder changed, or the app is closing.
        }
    }

    /// <summary>The file's text while the game may be writing it; null if it can't be read right now.</summary>
    private static string? ReadShared(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose() => _run?.Cancel();
}
