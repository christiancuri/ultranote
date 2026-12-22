namespace UltraNote.Agents;

/// <summary>
/// A reasoning-effort level (<c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c>, <c>max</c>, Codex also <c>ultra</c>). Kept
/// as a raw string so a level a newer CLI adds still round-trips.
/// </summary>
public readonly record struct AskEffort(string RawValue)
{
    public static readonly AskEffort Low = new("low");
    public static readonly AskEffort Medium = new("medium");
    public static readonly AskEffort High = new("high");
    public static readonly AskEffort ExtraHigh = new("xhigh");
    public static readonly AskEffort Max = new("max");

    /// <summary>English label: <c>xhigh</c> is "Extra high", others capitalised. See <see cref="AskPresentation.EffortName"/>.</summary>
    public string DisplayName => RawValue switch
    {
        "xhigh" => "Extra high",
        null or "" => "",
        _ => char.ToUpperInvariant(RawValue[0]) + RawValue[1..],
    };

    public override string ToString() => RawValue ?? "";
}
