using EdVektor.Journal;

namespace EdVektor.Services.Contextuals;

/// <summary>A page change the switcher asks for.</summary>
/// <param name="To">The page to open.</param>
/// <param name="Mode">The game view it is for; null: the game closed.</param>
/// <param name="IsBack">Back to the page you had before the last switch (<see cref="ContextualSettings.GoBack"/>).</param>
public sealed record PageSwitch(PageRef To, GameMode? Mode, bool IsBack);

/// <summary>
/// Decides when the app opens another page by itself as the game's view changes (System › App Contextuals). Only a
/// change of view can switch, never the view staying the same, so a page you open yourself stays open. The view must
/// last <see cref="ContextualSettings.WaitSeconds"/> first; a page you open while it waits wins; and while you use the
/// app the switch waits until you stop (<see cref="ContextualSettings.HoldWhileUsing"/>). No clock or UI of its own:
/// the caller hands it the time, the open page and whether you are using the app.
/// </summary>
public sealed class PageSwitcher(ContextualSettings settings)
{
    private sealed record Pending(GameMode? Mode, DateTime Since, PageRef StartPage);

    private Pending? _pending;
    private PageRef? _switchedTo, _before;

    /// <summary>A view change is waiting to be acted on.</summary>
    public bool IsPending => _pending is not null;

    /// <summary>
    /// The game's view changed; null: the game closed (the journal's Shutdown), which is a view of its own here.
    /// <paramref name="current"/> is the open page.
    /// </summary>
    public void OnMode(GameMode? mode, PageRef current, DateTime now) =>
        _pending = settings.SwitchPages ? new Pending(mode, now, current) : null;

    /// <summary>The page to open now, if any. Call it often while <see cref="IsPending"/>.</summary>
    public PageSwitch? Tick(PageRef current, DateTime now, bool usingApp)
    {
        if (_pending is not { } p) return null;
        if (!settings.SwitchPages || p.StartPage != current)
        {
            // Switched off, or you opened a page yourself while the view settled: yours wins.
            _pending = null;
            return null;
        }
        if ((now - p.Since).TotalSeconds < WaitFor(p.Mode)) return null;
        if (usingApp && settings.HoldWhileUsing) return null;
        _pending = null;

        if (settings.Rule(p.Mode).Target is not { } target)
        {
            if (!settings.GoBack || _before is not { } back || _switchedTo?.Covers(current) != true) return null;
            Forget();
            return back.Covers(current) ? null : new PageSwitch(back, p.Mode, IsBack: true);
        }
        if (target.Covers(current)) return null;
        // The page before the first of a run of switches is the one to go back to.
        if (_switchedTo?.Covers(current) != true) _before = current;
        _switchedTo = target;
        return new PageSwitch(target, p.Mode, IsBack: false);
    }

    /// <summary>
    /// A map, scanner or station menu is opened on purpose and is there to be used, so its page comes at once, as the
    /// overlays do. Where you are (docked, supercruise...) and the cockpit panels, which are often open for a moment
    /// only, wait <see cref="ContextualSettings.WaitSeconds"/>.
    /// </summary>
    public double WaitFor(GameMode? mode) =>
        mode is GameMode.StationMenu or GameMode.GalaxyMap or GameMode.SystemMap or GameMode.Fss or GameMode.Dss or GameMode.Codex
            ? 0 : settings.WaitSeconds;

    /// <summary>Drops a waiting switch and the page to go back to.</summary>
    public void Forget()
    {
        _switchedTo = null;
        _before = null;
    }

    public void Cancel() => _pending = null;
}
