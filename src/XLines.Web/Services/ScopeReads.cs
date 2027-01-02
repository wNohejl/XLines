namespace XLines.Web.Services;

/// <summary>
/// One call in its own scope: the shape every desk seam's single-service read had written out by
/// hand. A window outlives a request, so it never holds a DbContext across renders; each read gets a
/// fresh scope, and the scope is disposed only after the read has finished.
/// </summary>
public static class ScopeReads
{
    /// <inheritdoc cref="InScopeAsync{TService, T}(IServiceScopeFactory, Func{TService, Task{T}})"/>
    public static async Task<T> InScopeAsync<TService, T>(this DeskScopes scopes, Func<TService, Task<T>> read)
        where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <inheritdoc cref="InScopeAsync{TService}(IServiceScopeFactory, Func{TService, Task})"/>
    public static async Task InScopeAsync<TService>(this DeskScopes scopes, Func<TService, Task> read)
        where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        await read(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>Resolves <typeparamref name="TService"/> in a new async scope and awaits <paramref name="read"/> inside it.</summary>
    public static async Task<T> InScopeAsync<TService, T>(this IServiceScopeFactory scopes, Func<TService, Task<T>> read)
        where TService : notnull
    {
        // Awaited here, not returned: handing the task back would dispose the scope, and the
        // DbContext in it, while the query was still running.
        await using var scope = scopes.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>The same for a write whose result nobody reads.</summary>
    public static async Task InScopeAsync<TService>(this IServiceScopeFactory scopes, Func<TService, Task> read)
        where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        await read(scope.ServiceProvider.GetRequiredService<TService>());
    }
}

/// <summary>
/// Where a scope made for one read is told who is reading. A new scope has no circuit and so no
/// signed-in user: left to itself it answers "visitor", and on a shared desk the operator's own
/// reads withheld what the operator may see, beside reads on the circuit that did not.
/// </summary>
public sealed class DataTierSeat
{
    public XLines.Core.Contracts.IDataTier? Inherited { get; set; }
}

/// <summary>
/// The scopes a window's reads are made in: the host's, each seated with the tier of the circuit
/// that asked (<see cref="DataTierSeat"/>). What the desk injects wherever it reads in a scope of
/// its own, in place of <see cref="IServiceScopeFactory"/>, which cannot know the circuit.
/// </summary>
public sealed class DeskScopes(IServiceScopeFactory scopes, XLines.Core.Contracts.IDataTier tier)
{
    public AsyncServiceScope CreateAsyncScope()
    {
        var scope = scopes.CreateAsyncScope();

        // The answer as it stands now, not the circuit's tier itself: that belongs to the circuit's
        // scope, and this one may outlive a render.
        if (scope.ServiceProvider.GetService<DataTierSeat>() is { } seat)
            seat.Inherited = tier.CanSeePersonalUseSources ? XLines.Core.Contracts.FullDataTier.Instance : Withheld.Instance;

        return scope;
    }

    private sealed class Withheld : XLines.Core.Contracts.IDataTier
    {
        public static readonly Withheld Instance = new();

        public bool CanSeePersonalUseSources => false;
    }
}
