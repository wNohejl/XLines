using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XLines.Desk.Hosting;

/// <summary>
/// Whether a sign-in still counts. The cookie alone cannot say: it is self-contained, so without
/// this it outlives the code it was made with and the sign-out that was meant to end it.
///
/// <para>
/// Each sign-in carries three claims: a stamp of the code hash it was made with, an id of its
/// own, and when it was made. It ends when the configured hash changes, when its id is signed
/// out, or at <see cref="DeskAccessOptions.AbsoluteSessionLifetime"/>, whichever is first. A
/// cookie from before these claims existed has none and is asked to sign in again.
/// </para>
///
/// <para>
/// Signed-out ids are kept in memory and, where <see cref="DeskAccessOptions.RevokedSessionsPath"/>
/// names a file, there too, so a restart does not bring a session back. An id is forgotten once
/// its sign-in would have expired anyway.
/// </para>
/// </summary>
public sealed class DeskSessions
{
    internal const string StampClaim = "desk:stamp";
    internal const string IdClaim = "desk:sid";
    internal const string IssuedClaim = "desk:iat";

    private readonly DeskAccessOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<DeskSessions> _logger;
    private readonly ConcurrentDictionary<string, long> _revoked = new(StringComparer.Ordinal);
    private readonly Lock _file = new();

    public DeskSessions(IOptions<DeskAccessOptions> options, ILogger<DeskSessions> logger, TimeProvider? clock = null)
    {
        _options = options.Value;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
        Load();
    }

    /// <summary>The identity a correct code is exchanged for.</summary>
    public ClaimsIdentity Issue(string role, string authenticationScheme) => new(
        [
            new Claim(ClaimTypes.Name, role),
            new Claim(ClaimTypes.Role, role),
            new Claim(StampClaim, Stamp(HashFor(role))),
            new Claim(IdClaim, Convert.ToHexString(RandomNumberGenerator.GetBytes(16))),
            new Claim(IssuedClaim, _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
        ],
        authenticationScheme);

    /// <summary>Whether this sign-in still counts. Anything missing or unreadable reads as no.</summary>
    public bool IsCurrent(ClaimsPrincipal? user)
    {
        if (user?.FindFirstValue(ClaimTypes.Role) is not { } role
            || HashFor(role) is not { Length: > 0 } hash
            || user.FindFirstValue(StampClaim) is not { } stamp
            || user.FindFirstValue(IdClaim) is not { } id
            || Issued(user) is not { } issued)
            return false;

        return stamp == Stamp(hash)
               && !_revoked.ContainsKey(id)
               && _clock.GetUtcNow().ToUnixTimeSeconds() < Expiry(issued);
    }

    /// <summary>Ends this sign-in everywhere its cookie was copied to.</summary>
    public void Revoke(ClaimsPrincipal? user)
    {
        // Only a sign-in that still counts: one that does not is already ended, and nothing else
        // may grow the list.
        if (!IsCurrent(user))
            return;

        _revoked[user!.FindFirstValue(IdClaim)!] = Expiry(Issued(user!)!.Value);

        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        foreach (var (id, expiry) in _revoked)
        {
            if (expiry <= now)
                _revoked.TryRemove(id, out _);
        }

        Save();
    }

    private string? HashFor(string role) => role switch
    {
        DeskAccessRoles.Operator => _options.OperatorCodeHash,
        DeskAccessRoles.Visitor => _options.GuestCodeHash,
        _ => null
    };

    private static string Stamp(string? hash)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash?.Trim() ?? "")));

    private static long? Issued(ClaimsPrincipal user)
        => long.TryParse(user.FindFirstValue(IssuedClaim), NumberStyles.None, CultureInfo.InvariantCulture, out var at) ? at : null;

    private long Expiry(long issued) => issued + (long)_options.AbsoluteSessionLifetime.TotalSeconds;

    private void Load()
    {
        if (string.IsNullOrWhiteSpace(_options.RevokedSessionsPath) || !File.Exists(_options.RevokedSessionsPath))
            return;

        // Not caught: a list that exists and cannot be read would bring signed-out sessions back.
        foreach (var line in File.ReadAllLines(_options.RevokedSessionsPath))
        {
            if (line.Split(' ') is [var id, var at] && long.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var expiry))
                _revoked[id] = expiry;
        }
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_options.RevokedSessionsPath))
            return;

        lock (_file)
        {
            try
            {
                var partial = _options.RevokedSessionsPath + ".partial";
                File.WriteAllLines(partial, _revoked.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Key} {r.Value}")));
                File.Move(partial, _options.RevokedSessionsPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "A sign-out could not be written to {Path}; it holds until this host restarts",
                    _options.RevokedSessionsPath);
            }
        }
    }
}
