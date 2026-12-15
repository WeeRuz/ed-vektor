using Avalonia.Threading;
using EdVektor.App.ViewModels;

namespace EdVektor.App.Services;

/// <summary>
/// A short note at the bottom right of the app window ("Route added to trade route planner") that goes by itself
/// after a few seconds. Not the in-game toasts (System › Alerts): this one is for something done in the app.
/// </summary>
public sealed class AppToast : ObservableObject
{
    /// <summary>How long a note stays.</summary>
    public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(3);

    private readonly DispatcherTimer _timer = new() { Interval = ShowFor };
    private string _text = "";
    private bool _isShown;

    private AppToast() => _timer.Tick += (_, _) => { _timer.Stop(); IsShown = false; };

    /// <summary>The one note the main window shows.</summary>
    public static AppToast Current { get; } = new();

    public string Text { get => _text; private set => Set(ref _text, value); }
    public bool IsShown
    {
        get => _isShown;
        private set { if (Set(ref _isShown, value)) OnPropertyChanged(nameof(Opacity)); }
    }

    /// <summary>Fades the note in and out.</summary>
    public double Opacity => _isShown ? 1 : 0;

    /// <summary>Shows <paramref name="text"/>, in place of a note already up. Any thread.</summary>
    public static void Show(string text)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(text));
            return;
        }
        var t = Current;
        t.Text = text;
        t.IsShown = true;
        t._timer.Stop();
        t._timer.Start();
    }
}
