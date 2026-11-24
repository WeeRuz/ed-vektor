using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Voice;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Alerts: how the app tells you things. For now one tab, Voice (moved here from Settings, WeeRuz 2026-11-24);
/// toasts and spoken alerts get their own tabs here when they are built.
/// </summary>
public sealed class AlertsViewModel : ObservableObject, IPageTabs
{
    public const string VoiceTab = "voice";
    private readonly SettingsStore _store;
    private PageTabViewModel _tab;

    public AlertsViewModel(VoiceService voice, SettingsStore store)
    {
        _store = store;
        Voice = new VoiceSettingsViewModel(voice, store);
        Tabs =
        [
            new(VoiceTab, "Voice", "The voice the app speaks with: KittenTTS, your own mixes or a Windows voice.", Select),
        ];
        var saved = store.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Alerts));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
        if (IsVoiceTab) Voice.WarmUp();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public VoiceSettingsViewModel Voice { get; }
    public bool IsVoiceTab => _tab.Key == VoiceTab;

    public void ShowVoiceTab() => Select(Tabs.First(t => t.Key == VoiceTab));

    private void Select(PageTabViewModel tab)
    {
        if (tab != _tab)
        {
            _tab.IsSelected = false;
            _tab = tab;
            tab.IsSelected = true;
            OnPropertyChanged(nameof(IsVoiceTab));
            _store.Current.SectionPages[nameof(SectionId.Alerts)] = tab.Key;
            _store.Save();
        }
        if (IsVoiceTab) Voice.WarmUp();
    }
}
