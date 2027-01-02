using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace XLines.Core.Sync;

/// <summary>Whose journal a file or a database is, as it is written in the open: an id and a name, no key.</summary>
public sealed record OwnerStamp(Guid Id, string Name)
{
    public override string ToString() => $"{Name} ({Id})";
}

/// <summary>
/// The owner of a desk's personal data (ADR 0035): one id, one name and one signing key, kept in
/// <c>owner.json</c> beside the journal in <c>data/personal</c>. That folder is ignored by this
/// public repository and, for the owner, is the clone of the private one, so the key reaches the
/// owner's other machine with the journal and nobody else.
///
/// <para>
/// A journal export is stamped with the owner and signed with the key; an import checks both. The
/// signature answers two questions a merge could not: is this file mine, and is it the file my
/// other machine wrote. It is an HMAC, so whoever holds the key can sign; the key is as private as
/// the repository it travels in, which is the same trust the journal already has.
/// </para>
/// </summary>
public sealed record JournalOwner
{
    /// <summary>The file's name, beside <c>journal.json</c>.</summary>
    public const string FileName = "owner.json";

    public const string Algorithm = "HMAC-SHA256";

    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>The signing key, base64. Never written into a journal file, a manifest or the database.</summary>
    public string Key { get; init; } = string.Empty;

    public OwnerStamp Stamp => new(Id, Name);

    /// <summary>The stamp alone: a record's own text would print <see cref="Key"/>.</summary>
    public override string ToString() => Stamp.ToString();

    /// <summary>The owner file beside <paramref name="journalPath"/>, or null when there is none.</summary>
    public static JournalOwner? Beside(string journalPath)
    {
        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(journalPath))!, FileName);
        return File.Exists(path) ? Load(path) : null;
    }

    /// <summary>The owner file read, or why it cannot be: no id, or a key too short to sign with.</summary>
    public static JournalOwner Load(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
            throw new FileNotFoundException($"No owner file at {full}. scripts/data/publish-journal.ps1 creates one on its first run.", full);

        // Windows PowerShell 5.1 writes UTF-8 with a byte-order mark; ReadAllText drops it.
        var owner = JsonSerializer.Deserialize<JournalOwner>(File.ReadAllText(full), JournalFile.Json)
                    ?? throw new FormatException($"The owner file at {full} is empty.");

        if (owner.Id == Guid.Empty)
            throw new FormatException($"The owner file at {full} has no \"id\".");

        byte[] key;
        try { key = Convert.FromBase64String(owner.Key); }
        catch (FormatException) { throw new FormatException($"The owner file at {full} has a \"key\" that is not base64."); }

        if (key.Length < 32)
            throw new FormatException($"The owner file at {full} has a \"key\" shorter than 32 bytes.");

        return owner;
    }

    /// <summary>The signature of <paramref name="text"/> as a journal file carries it: <c>HMAC-SHA256:&lt;base64&gt;</c>.</summary>
    public string Sign(string text)
    {
        using var hmac = new HMACSHA256(Convert.FromBase64String(Key));
        return $"{Algorithm}:{Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(text)))}";
    }

    /// <summary>Whether <paramref name="signature"/> is this owner's over <paramref name="text"/>, compared in constant time.</summary>
    public bool Verifies(string text, string signature)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(text)), Encoding.UTF8.GetBytes(signature));

    /// <summary>
    /// What is signed: the journal file's JSON without its <c>signature</c>, written compactly.
    /// Taken from the text itself rather than from the typed file, so nothing depends on line
    /// endings (git may rewrite them in the private clone) or indentation, and a property a newer
    /// build added is still covered by a signature an older build checks.
    /// </summary>
    public static string Canonical(string journalText)
    {
        var node = JsonNode.Parse(journalText) as JsonObject
                   ?? throw new FormatException("Not an XLines journal file: it is not a JSON object.");
        node.Remove("signature");
        return node.ToJsonString(Compact);
    }

    private static readonly JsonSerializerOptions Compact = new(JournalFile.Json) { WriteIndented = false };
}
