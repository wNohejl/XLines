using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace XLines.Desk.Hosting.Tests;

/// <summary>A sign-in ends with its code, its sign-out or its age, whoever holds a copy of the cookie.</summary>
public class DeskSessionsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private static DeskSessions Sessions(string operatorHash = "hash-a", string? guestHash = null, string? path = null,
        DateTimeOffset? now = null)
        => new(Options.Create(new DeskAccessOptions
        {
            Mode = DeskAccessMode.Gated,
            OperatorCodeHash = operatorHash,
            GuestCodeHash = guestHash,
            RevokedSessionsPath = path
        }), NullLogger<DeskSessions>.Instance, new At(now ?? Start));

    private static ClaimsPrincipal SignIn(DeskSessions sessions, string role = DeskAccessRoles.Operator)
        => new(sessions.Issue(role, "test"));

    [Fact]
    public void A_sign_in_counts_and_survives_a_restart_on_the_same_code()
    {
        var user = SignIn(Sessions());

        Assert.True(user.IsInRole(DeskAccessRoles.Operator));
        Assert.True(Sessions().IsCurrent(user));
    }

    [Fact]
    public void Changing_a_code_ends_the_sign_ins_made_with_it_and_no_others()
    {
        var before = Sessions(guestHash: "guest");
        var (op, guest) = (SignIn(before), SignIn(before, DeskAccessRoles.Visitor));

        var after = Sessions(operatorHash: "hash-b", guestHash: "guest");

        Assert.False(after.IsCurrent(op));
        Assert.True(after.IsCurrent(guest));
        Assert.False(Sessions(guestHash: null).IsCurrent(guest));
    }

    [Fact]
    public void Signing_out_ends_that_sign_in_alone()
    {
        var sessions = Sessions();
        var (one, other) = (SignIn(sessions), SignIn(sessions));

        sessions.Revoke(one);

        Assert.False(sessions.IsCurrent(one));
        Assert.True(sessions.IsCurrent(other));
    }

    [Fact]
    public void A_sign_out_is_remembered_across_a_restart_where_there_is_a_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"desk-revoked-{Guid.NewGuid():N}");
        try
        {
            var sessions = Sessions(path: path);
            var user = SignIn(sessions);
            sessions.Revoke(user);

            Assert.False(Sessions(path: path).IsCurrent(user));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Use_does_not_keep_a_sign_in_alive_past_its_absolute_lifetime()
    {
        var user = SignIn(Sessions());

        Assert.True(Sessions(now: Start.AddDays(89)).IsCurrent(user));
        Assert.False(Sessions(now: Start.AddDays(90)).IsCurrent(user));
    }

    [Fact]
    public void A_cookie_from_before_sessions_counts_for_nothing()
    {
        var old = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, DeskAccessRoles.Operator)], "test"));

        Assert.False(Sessions().IsCurrent(old));
        Assert.False(Sessions().IsCurrent(new ClaimsPrincipal()));
        Assert.False(Sessions().IsCurrent(null));
    }

    private sealed class At(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
