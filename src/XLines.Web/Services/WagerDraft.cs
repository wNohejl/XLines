using System.Text.Json;
using System.Text.Json.Serialization;

namespace XLines.Web.Services;

/// <summary>
/// A wager as far as it had got in its window: what the Place wager window leaves with the desk
/// (<c>WindowManager.KeepDraft</c>) so a reload puts back the bet being made, not only the game
/// the window was opened on. No fetched price goes in: the window reads today's again, as it
/// would have had it stayed open.
/// </summary>
public sealed record WagerDraft
{
    /// <summary>The game chosen, which on the game search is not the one the window was opened on.</summary>
    public int? GameId { get; init; }

    public string? Market { get; init; }
    public string? Outcome { get; init; }
    public string? Book { get; init; }

    /// <summary>The price is the operator's own, from the three fields below.</summary>
    public bool Manual { get; init; }

    public decimal? Price { get; init; }
    public decimal? Line { get; init; }
    public string? TypedBook { get; init; }

    public decimal Stake { get; init; }
    public string? Note { get; init; }

    /// <summary>A bet on no game, and its words.</summary>
    public bool NoGame { get; init; }

    public string? Described { get; init; }

    /// <summary>The operator picked the side, rather than arriving on it.</summary>
    public bool SideChosen { get; init; }

    /// <summary>
    /// The slip card this bet was banked as, so logging it here after a reload still takes the
    /// card off the slip instead of leaving the same bet to be logged twice.
    /// </summary>
    public Guid? Card { get; init; }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null for nothing kept, or text this build cannot read: a window without its draft beats no window.</summary>
    public static WagerDraft? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        try
        {
            return JsonSerializer.Deserialize<WagerDraft>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
