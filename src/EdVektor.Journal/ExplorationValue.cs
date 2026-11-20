namespace EdVektor.Journal;

/// <summary>
/// Estimated sale value of cartographic data for one body, from what its Scan event says.
/// The game does not write values to the journal, so this is the formula the player community
/// worked out from sale prices. It is an estimate: expect it within a few percent of the real price.
/// </summary>
public static class ExplorationValue
{
    private const double PlanetQ = 0.56591828;

    /// <summary>Value of a scanned star.</summary>
    /// <param name="starType">The Scan event's StarType, e.g. "K", "N", "DA", "H".</param>
    /// <param name="solarMasses">StellarMass.</param>
    /// <param name="firstDiscovery">True when nobody had scanned it before (WasDiscovered false).</param>
    public static long Star(string starType, double solarMasses, bool firstDiscovery)
    {
        double k = starType switch
        {
            "N" or "H" or "SupermassiveBlackHole" => 22628,
            _ when starType.StartsWith('D') => 14057,
            _ => 1200,
        };
        var value = k + solarMasses * k / 66.25;
        if (firstDiscovery) value *= 2.6;
        return (long)Math.Round(value);
    }

    /// <summary>Value of a scanned planet or moon.</summary>
    /// <param name="planetClass">PlanetClass, e.g. "Earthlike body", "Water world".</param>
    /// <param name="terraformable">TerraformState is "Terraformable" (or already being terraformed).</param>
    /// <param name="earthMasses">MassEM.</param>
    /// <param name="firstDiscovery">Nobody had scanned it before (WasDiscovered false).</param>
    /// <param name="mapped">Mapped with surface probes (SAAScanComplete).</param>
    /// <param name="firstMapped">Nobody had mapped it before (WasMapped false).</param>
    /// <param name="efficient">Mapped with no more probes than the efficiency target.</param>
    public static long Planet(string planetClass, bool terraformable, double earthMasses,
        bool firstDiscovery, bool mapped, bool firstMapped, bool efficient)
    {
        double k;
        switch (planetClass)
        {
            case "Metal rich body": k = 21790; break;
            case "Ammonia world": k = 96932; break;
            case "Sudarsky class I gas giant": k = 1656; break;
            case "High metal content body":
            case "Sudarsky class II gas giant":
                k = 9654 + (terraformable ? 100677 : 0); break;
            case "Water world": k = 64831 + (terraformable ? 116295 : 0); break;
            case "Earthlike body": k = 64831 + 116295; break;
            default: k = 300 + (terraformable ? 93328 : 0); break;
        }

        var mapping = 1.0;
        if (mapped)
        {
            mapping = firstDiscovery && firstMapped ? 3.699622554
                : firstMapped ? 8.0956
                : 10.0 / 3.0;
        }

        // Order as in the community formula: mapping, Odyssey bonus, efficiency, floor, first discovery.
        var value = (k + k * PlanetQ * Math.Pow(Math.Max(earthMasses, 0), 0.2)) * mapping;
        if (mapped)
        {
            value += Math.Max(value * 0.3, 555); // Odyssey mapping bonus
            if (efficient) value *= 1.25;
        }
        value = Math.Max(500, value);
        if (firstDiscovery) value *= 2.6;
        return (long)Math.Round(value);
    }
}
