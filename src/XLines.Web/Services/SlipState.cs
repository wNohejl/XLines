using System.Text.Json;

namespace XLines.Web.Services;

/// <summary>The slip written down: its items and the parlay's money (<see cref="WagerSlip"/>).</summary>
public sealed record SlipState(
    IReadOnlyList<SlipItem> Items, SlipMode Mode, decimal ParlayStake, decimal? ParlayPriceQuoted, string? ParlayBook)
{
    /// <summary>
    /// The longest slip kept, in characters. The browser hands it back in one message, and the
    /// connection ends on one over 32 KB; a slip that long (some fifty bets) is not kept rather
    /// than kept and never loadable.
    /// </summary>
    public const int Longest = 28_000;

    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    /// <summary>The slip as it stands, or null for an empty one, which is nothing to keep.</summary>
    public static SlipState? Of(WagerSlip slip)
        => slip.Items.Count == 0 ? null
            : new SlipState([.. slip.Items], slip.Mode, slip.ParlayStake, slip.ParlayPriceQuoted, slip.ParlayBook);

    public string? Write()
    {
        var text = JsonSerializer.Serialize(this, Json);
        return System.Text.Encoding.UTF8.GetByteCount(text) <= Longest ? text : null;
    }

    /// <summary>Null for nothing kept, or for text this build cannot read.</summary>
    public static SlipState? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SlipState>(text, Json) is { Items.Count: > 0 } state ? state : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
