using XLines.Core.Entities;

namespace XLines.Data.Gamecast;

/// <summary>
/// A game the operator chose to keep for review in the Gamecast's replay. The row is the choice and
/// nothing more: the game and its plays are held as every game's are, whether it is here or not, so
/// letting one go deletes this row and never a play.
///
/// <para>
/// One row per game, keyed by it, and written only whole (an insert or a delete): two desks on the
/// one database that save the same game at once cannot make two rows, and neither has anything of
/// the other's to overwrite. It names the game by this database's own id, so it does not travel in
/// the journal file, which names games by their providers' ids and carries a deletion as a tombstone
/// (ADR 0025); and as the operator's own it stays out of the published snapshot (publish-data.ps1).
/// </para>
/// </summary>
public class SavedGame
{
    public int GameId { get; set; }
    public Game? Game { get; set; }

    /// <summary>When it was saved. Saving a game already saved leaves it as it was.</summary>
    public DateTimeOffset SavedAt { get; set; }
}
