using EdVektor.Journal;

namespace EdVektor.Services.Contextuals;

public enum JumpPhase
{
    None,
    /// <summary>The frame shift drive charging for a jump to another system (Status.json FsdHyperdriveCharging).</summary>
    Charging,
    /// <summary>From the journal's StartJump (Hyperspace) to FSDJump: the countdown and the witchspace tunnel.</summary>
    Jumping,
    /// <summary>FSDJump: there. Shown full for a moment, then <see cref="None"/>.</summary>
    Arrived,
}

/// <summary>
/// Follows a hyperspace jump to another system for the jump screen (System › App Contextuals › Jump screen): charging,
/// jumping, there, with how far along it is. Only a jump to another system counts, never charging for or entering
/// supercruise. Status.json is read once a second, so progress is an estimate from how long jumps take: the charge
/// fills the first quarter, the jump the rest, and the bar stops just short of full until FSDJump says you are there.
/// How long a jump takes is learnt from your own jumps (StartJump to FSDJump). No clock of its own: the caller hands it
/// the time.
/// </summary>
public sealed class JumpTracker
{
    // Status.json Flags / Flags2
    private const uint FsdCharging = 1u << 17;
    private const uint FsdHyperdriveCharging = 1u << 19;

    /// <summary>The part of the bar the charge fills; the jump fills the rest.</summary>
    public const double ChargeShare = 0.25;
    /// <summary>How long FSDJump is waited for after StartJump before the screen gives up (a crash, a lost line).</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(75);
    /// <summary>How long the full bar stays after arriving.</summary>
    public static readonly TimeSpan ArrivedFor = TimeSpan.FromMilliseconds(600);

    private DateTime _chargeStart, _jumpStart, _arrived;
    private double _jumpFrom;

    /// <summary>Seconds a charge takes (about 5 s in the game; learnt from yours).</summary>
    public double ChargeSeconds { get; private set; } = 5;
    /// <summary>Seconds from StartJump to FSDJump (countdown and tunnel; learnt from yours).</summary>
    public double JumpSeconds { get; private set; } = 20;

    public JumpPhase Phase { get; private set; }
    /// <summary>The system you are jumping to (StartJump's StarSystem); null until the jump starts.</summary>
    public string? System { get; private set; }
    /// <summary>Its main star's class (StartJump's StarClass), e.g. "K".</summary>
    public string? StarClass { get; private set; }

    /// <summary>Status.json changed (read once a second).</summary>
    public void Status(StatusFlags? flags, DateTime now)
    {
        var charging = flags is { } f && (f.Flags & FsdCharging) != 0 && (f.Flags2 & FsdHyperdriveCharging) != 0;
        switch (Phase)
        {
            case JumpPhase.None or JumpPhase.Arrived when charging:
                Phase = JumpPhase.Charging;
                _chargeStart = now;
                System = StarClass = null;
                break;
            case JumpPhase.Charging when !charging:
                // Cancelled: the charge ended without a jump.
                Phase = JumpPhase.None;
                break;
        }
    }

    /// <summary>The journal's StartJump.</summary>
    public void StartJump(string? jumpType, string? system, string? starClass, DateTime now)
    {
        if (jumpType != "Hyperspace")
        {
            // Into supercruise: not a jump to another system.
            if (Phase == JumpPhase.Charging) Phase = JumpPhase.None;
            return;
        }
        if (Phase == JumpPhase.Charging)
        {
            var took = (now - _chargeStart).TotalSeconds;
            if (took is > 1 and < 30) ChargeSeconds = Blend(ChargeSeconds, took);
            _jumpFrom = ChargeShare;
        }
        else _jumpFrom = 0;
        Phase = JumpPhase.Jumping;
        _jumpStart = now;
        System = system;
        StarClass = starClass;
    }

    /// <summary>The journal's FSDJump: arrived in the new system.</summary>
    public void Arrived(DateTime now)
    {
        if (Phase != JumpPhase.Jumping) return;
        var took = (now - _jumpStart).TotalSeconds;
        if (took is > 5 and < 75) JumpSeconds = Blend(JumpSeconds, took);
        Phase = JumpPhase.Arrived;
        _arrived = now;
    }

    /// <summary>The game closed or the commander died: no jump.</summary>
    public void Reset() => Phase = JumpPhase.None;

    /// <summary>How long jumps take, from your history (StartJump to FSDJump, in seconds; the last ones count most).</summary>
    public void Learn(IEnumerable<double> jumpSeconds)
    {
        foreach (var s in jumpSeconds)
            if (s is > 5 and < 75) JumpSeconds = Blend(JumpSeconds, s);
    }

    /// <summary>Moves on with time: gives up on a jump that never ends and lets the full bar go. True while showing.</summary>
    public bool Update(DateTime now)
    {
        if (Phase == JumpPhase.Jumping && now - _jumpStart > GiveUpAfter) Phase = JumpPhase.None;
        if (Phase == JumpPhase.Arrived && now - _arrived > ArrivedFor) Phase = JumpPhase.None;
        return Phase != JumpPhase.None;
    }

    /// <summary>How far along, 0 to 1. Stops just short of full until the jump ends.</summary>
    public double Progress(DateTime now) => Phase switch
    {
        JumpPhase.Charging => ChargeShare * Ease((now - _chargeStart).TotalSeconds / ChargeSeconds),
        JumpPhase.Jumping => _jumpFrom + (1 - _jumpFrom) * Ease((now - _jumpStart).TotalSeconds / JumpSeconds),
        JumpPhase.Arrived => 1,
        _ => 0,
    };

    // On time up to 90 %, then creeps towards 98 % so a slow jump never looks finished or stuck.
    private static double Ease(double t)
    {
        if (t <= 0) return 0;
        if (t <= 0.9) return t;
        return 0.98 - 0.08 * Math.Exp(-(t - 0.9) * 2.5);
    }

    private static double Blend(double old, double seen) => old * 0.7 + seen * 0.3;
}
