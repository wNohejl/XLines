using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Core.Entities;

namespace XLines.Ingestion.Services;

// The pure matching: names, fighters, provider claims, statuses and the live columns' json.
public partial class EntityResolver
{
    /// <summary>
    /// The one team held under another of the club's names, else the one team with the desk's
    /// abbreviation for it — and none when two qualify, since a guess between two clubs is worse
    /// than a new row an operator can see.
    /// </summary>
    private static Team? KnownAsMatch(IReadOnlyList<Team> unclaimed, CanonicalTeamRef reference)
    {
        if (reference.KnownAs is { Count: > 0 } names)
        {
            var aliases = names.Select(Normalise).ToHashSet();
            var byName = unclaimed.Where(t => aliases.Contains(Normalise(t.Name))).ToList();
            if (byName.Count == 1)
                return byName[0];
        }

        // The abbreviation alone is not enough: a table that gave one club another's letters would
        // merge two franchises. The club's last word ("Clippers", "Athletics") has to agree too.
        if (reference.DeskAbbrev is { Length: > 0 } abbrev
            && reference.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words)
        {
            var nickname = Normalise(words[^1]);
            var byAbbrev = unclaimed.Where(t => string.Equals(t.Abbrev, abbrev, StringComparison.OrdinalIgnoreCase)
                                                && Normalise(t.Name).EndsWith(nickname, StringComparison.Ordinal)).ToList();
            if (byAbbrev.Count == 1)
                return byAbbrev[0];
        }

        return null;
    }

    /// <summary>Whether this row carries an id from this source that is not the one being resolved.</summary>
    private static bool ClaimedByAnother(Team team, string sourceKey, string? sourceTeamId)
        => sourceTeamId is not null
           && team.ExternalIds.TryGetValue(sourceKey, out var existing)
           && existing != sourceTeamId
           && existing != team.Name;

    /// <summary>
    /// A name for a new side that no other side in the sport holds. Names are unique per sport, so
    /// a second fighter of the same name is written with what tells them apart — "Bruno Silva
    /// (Flyweight)" — and, failing that, the provider's id. Readers that compare fighters fold the
    /// bracket away (<see cref="FighterNames.Fold"/>).
    /// </summary>
    private static string UnusedName(IReadOnlyList<Team> known, CanonicalTeamRef reference)
    {
        if (known.All(t => t.Name != reference.Name))
            return reference.Name;

        foreach (var qualifier in new[] { reference.Qualifier, reference.SourceTeamId })
        {
            if (string.IsNullOrWhiteSpace(qualifier))
                continue;

            var name = $"{reference.Name} ({qualifier})";
            if (known.All(t => t.Name != name))
                return name;
        }

        return $"{reference.Name} ({Guid.NewGuid():N})"[..Math.Min(128, reference.Name.Length + 35)];
    }

    /// <summary>How far a book's start for a fight may sit from ESPN's start for the bout.</summary>
    public static readonly TimeSpan BoutDrift = TimeSpan.FromHours(36);

    /// <summary>
    /// Whether a book's two fighters are this bout's, and which way round: strength 2 when both
    /// names agree, 1 when one does and the other's surname does, null when they are not this bout.
    /// </summary>
    private static (bool Swapped, int Strength)? Orientation(Game game, CanonicalGame canonical)
    {
        var home = game.HomeTeam?.Name;
        var away = game.AwayTeam?.Name;

        static int Fit(string? ours, string? theirs)
            => FighterNames.Same(ours, theirs) ? 2 : FighterNames.SameSurname(ours, theirs) ? 1 : 0;

        var straight = (Fit(home, canonical.HomeTeamName), Fit(away, canonical.AwayTeamName));
        var swapped = (Fit(home, canonical.AwayTeamName), Fit(away, canonical.HomeTeamName));

        static int? Strength((int A, int B) fit)
            => fit is (2, 2) ? 2 : fit is (2, 1) or (1, 2) ? 1 : null;

        return (Strength(straight), Strength(swapped)) switch
        {
            ({ } s, { } t) => t > s ? (true, t) : (false, s),
            ({ } s, null) => (false, s),
            (null, { } t) => (true, t),
            _ => null
        };
    }

    /// <summary>The linescore column's json — <c>{"home":[10,7],"away":[3,0]}</c> — or null when ESPN sent neither side.</summary>
    private static string? Linescore(CanonicalLive live)
        => live.HomeLinescore is null && live.AwayLinescore is null
            ? null
            : System.Text.Json.JsonSerializer.Serialize(new { home = live.HomeLinescore ?? [], away = live.AwayLinescore ?? [] });

    /// <summary>Whether two jsonb values say the same thing, whatever their spacing and key order.</summary>
    private static bool SameJson(string? a, string? b)
    {
        if (a is null || b is null)
            return a == b;

        if (a == b)
            return true;

        try
        {
            return System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse(a), System.Text.Json.Nodes.JsonNode.Parse(b));
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether this row is already spoken for by a different fixture from the same provider.
    ///
    /// A provider's own identifier is the one thing that distinguishes two games it reports
    /// between the same teams at nearly the same time. Once a row carries one, no other id from
    /// that provider may claim it.
    /// </summary>
    private static bool ClaimedByAnotherGameFrom(Game game, string sourceKey, string sourceGameId)
        => game.ExternalIds.TryGetValue(sourceKey, out var existing) && existing != sourceGameId;

    /// <summary>A provider's status word as our status. The live pass reads it here too, to pick the games it writes.</summary>
    internal static GameStatus MapStatus(string? raw) => raw?.ToLowerInvariant() switch
    {
        "live" or "in_progress" or "inprogress" or "status_in_progress" => GameStatus.Live,
        "final" or "settled" or "complete" or "status_final" => GameStatus.Final,
        "postponed" or "cancelled" or "canceled" => GameStatus.Postponed,
        _ => GameStatus.Scheduled
    };

    private static string Normalise(string name)
        => new(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string Abbreviate(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 1
            ? words[0][..Math.Min(3, words[0].Length)].ToUpperInvariant()
            : new string(words.Select(w => w[0]).ToArray()).ToUpperInvariant();
    }
}
