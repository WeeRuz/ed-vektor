using EdVektor.App.Services;
using EdVektor.Journal.Crime;
using EdVektor.Journal.Factions;
using EdVektor.Services.Systems;

namespace EdVektor.App.ViewModels;

/// <summary>How a faction on the route stands with you: the colour of its frame in the route list.</summary>
public enum FactionTone
{
    /// <summary>White: neutral, or never met.</summary>
    Neutral,
    /// <summary>Blue: cordial.</summary>
    Cordial,
    /// <summary>Green: friendly or allied.</summary>
    Friendly,
    /// <summary>Red: unfriendly, hostile, or it has a bounty on you.</summary>
    Enemy,
    /// <summary>Orange: pirates (an anarchy faction) you are neutral with.</summary>
    Pirate,
}

/// <summary>A faction (or a power that wants you) of a system on the route, with its colour.</summary>
public sealed class FactionChip(string name, FactionTone tone, string tip, bool controls)
{
    public string Name { get; } = name;
    public FactionTone Tone { get; } = tone;
    public string Tip { get; } = tip;
    /// <summary>It controls the system (listed first).</summary>
    public bool Controls { get; } = controls;
    public bool IsNeutral => Tone == FactionTone.Neutral;
    public bool IsCordial => Tone == FactionTone.Cordial;
    public bool IsFriendly => Tone == FactionTone.Friendly;
    public bool IsEnemy => Tone == FactionTone.Enemy;
    public bool IsPirate => Tone == FactionTone.Pirate;
}

/// <summary>
/// Colours the factions of the route's systems (WeeRuz 2026-12-15): white neutral, blue cordial, green friendly and
/// allied, red unfriendly, hostile or wanted, orange pirates. The factions come from the Spansh answer the route
/// already asks for; your reputation from the journal (Commander › Factions), bounties from Commander › Crime.
/// </summary>
public sealed class RouteFactions(FactionsService? factions, CrimeService? crime)
{
    /// <summary>Something that colours the chips changed (reputation or bounties).</summary>
    public event Action? Changed
    {
        add { if (factions is not null) factions.Changed += value; if (crime is not null) crime.Changed += value; }
        remove { if (factions is not null) factions.Changed -= value; if (crime is not null) crime.Changed -= value; }
    }

    /// <summary>The chips for a system Spansh told about; empty when it named no factions.</summary>
    public IReadOnlyList<FactionChip> For(SpanshSystem? system)
    {
        if (system?.Factions is not { Count: > 0 } list && system?.ControllingPower is null) return [];
        var known = factions is { IsReady: true } f
            ? f.Tracker.KnownFactions.GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : null;
        var wanted = crime is { IsReady: true } c
            ? c.Tracker.OutstandingByJurisdiction(confirmedOnly: true).Where(j => j.Bounty > 0)
                .ToDictionary(j => (j.Name.ToLowerInvariant(), j.Kind), j => j.Bounty)
            : null;

        var chips = new List<FactionChip>();
        foreach (var sf in (system!.Factions ?? [])
                     .OrderByDescending(x => string.Equals(x.Name, system.ControllingFaction, StringComparison.OrdinalIgnoreCase)))
        {
            var met = known?.GetValueOrDefault(sf.Name);
            var rep = met?.Reputation;
            var bounty = wanted?.GetValueOrDefault((sf.Name.ToLowerInvariant(), JurisdictionKind.Faction)) ?? 0;
            var government = sf.Government ?? met?.Government;
            var pirate = government is { } g && g.Contains("anarchy", StringComparison.OrdinalIgnoreCase)
                         || sf.Name.Contains("pirate", StringComparison.OrdinalIgnoreCase);
            // Pirates are orange only while you are neutral with them: befriended they are blue or green like anyone.
            var tone = bounty > 0 || rep <= -35 ? FactionTone.Enemy
                : rep >= 35 ? FactionTone.Friendly
                : rep >= 4 ? FactionTone.Cordial
                : pirate ? FactionTone.Pirate
                : FactionTone.Neutral;
            var controls = string.Equals(sf.Name, system.ControllingFaction, StringComparison.OrdinalIgnoreCase);
            var tip = string.Join(" · ", new[]
            {
                sf.Name,
                controls ? "controls the system" : null,
                rep is { } r ? $"{BgsTime.Standing(r)} ({r:+0.0;-0.0;0})" : "Not met",
                bounty > 0 ? "Bounty on you: " + Format.Credits(bounty) : null,
                pirate ? "Pirates (anarchy)" : null,
            }.Where(x => x is not null));
            chips.Add(new FactionChip(sf.Name, tone, tip, controls));
        }

        // The power that controls the system, when it holds a bounty on you (Law and Disorder).
        if (system.ControllingPower is { } power && wanted?.GetValueOrDefault((power.ToLowerInvariant(), JurisdictionKind.Power)) is long pb and > 0)
            chips.Insert(0, new FactionChip(power, FactionTone.Enemy, $"{power} · controls the system · Bounty on you: {Format.Credits(pb)}", true));
        return chips;
    }
}
