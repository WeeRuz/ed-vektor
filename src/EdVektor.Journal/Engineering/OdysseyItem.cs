namespace EdVektor.Journal.Engineering;

/// <summary>A suit or hand weapon that can be upgraded at Pioneer Supplies and modified by on-foot engineers.</summary>
/// <param name="Symbol">The journal's name without "_classN", e.g. "utilitysuit", "wpn_m_sniper_plasma_charged".</param>
/// <param name="Family">The maker, which decides the upgrade recipe.</param>
/// <param name="BasePrice">What grade 1 costs at Pioneer Supplies.</param>
public sealed record OdysseyItem(string Symbol, string Name, bool IsSuit, string Family, long BasePrice)
{
    /// <summary>
    /// Credits to upgrade to a grade (2 to 5): the base price times 4, 15, 30 or 50. The journal's UpgradeSuit and
    /// UpgradeWeapon events give the real cost.
    /// </summary>
    public long? UpgradeCredits(int grade) => grade switch
    {
        2 => BasePrice * 4,
        3 => BasePrice * 15,
        4 => BasePrice * 30,
        5 => BasePrice * 50,
        _ => null,
    };

    public static readonly IReadOnlyList<OdysseyItem> All =
    [
        new("utilitysuit", "Maverick Suit", true, "Remlok", 150_000),
        new("explorationsuit", "Artemis Suit", true, "Supratech", 150_000),
        new("tacticalsuit", "Dominator Suit", true, "Manticore", 150_000),
        new("wpn_m_assaultrifle_kinetic_fauto", "Karma AR-50", false, "Kinematic Armaments", 125_000),
        new("wpn_m_submachinegun_kinetic_fauto", "Karma C-44", false, "Kinematic Armaments", 75_000),
        new("wpn_m_launcher_rocket_sauto", "Karma L-6", false, "Kinematic Armaments", 175_000),
        new("wpn_s_pistol_kinetic_sauto", "Karma P-15", false, "Kinematic Armaments", 50_000),
        new("wpn_m_sniper_plasma_charged", "Manticore Executioner", false, "Manticore", 175_000),
        new("wpn_m_shotgun_plasma_doublebarrel", "Manticore Intimidator", false, "Manticore", 100_000),
        new("wpn_m_assaultrifle_plasma_fauto", "Manticore Oppressor", false, "Manticore", 125_000),
        new("wpn_s_pistol_plasma_charged", "Manticore Tormentor", false, "Manticore", 50_000),
        new("wpn_m_assaultrifle_laser_fauto", "TK Aphelion", false, "Takada", 125_000),
        new("wpn_m_submachinegun_laser_fauto", "TK Eclipse", false, "Takada", 75_000),
        new("wpn_s_pistol_laser_sauto", "TK Zenith", false, "Takada", 50_000),
    ];

    /// <summary>The item a journal name is ("utilitysuit_class3", "Wpn_M_AssaultRifle_Laser_FAuto"); null for others.</summary>
    public static OdysseyItem? Find(string? journalName)
    {
        if (string.IsNullOrWhiteSpace(journalName)) return null;
        var s = journalName.Trim().ToLowerInvariant();
        var i = s.IndexOf("_class", StringComparison.Ordinal);
        if (i > 0) s = s[..i];
        return All.FirstOrDefault(x => x.Symbol == s);
    }

    /// <summary>The grade in a name such as "utilitysuit_class3"; null when there is none.</summary>
    public static int? ClassOf(string? journalName)
    {
        if (journalName is null) return null;
        var i = journalName.LastIndexOf("_class", StringComparison.OrdinalIgnoreCase);
        return i >= 0 && int.TryParse(journalName.AsSpan(i + 6), out var n) ? n : null;
    }
}
