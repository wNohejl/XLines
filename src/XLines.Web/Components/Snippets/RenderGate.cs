using System.Collections;
using Microsoft.AspNetCore.Components;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// Whether a Gamecast graphic handed lists redraws when its window does (the review of 9 December,
/// §2.2). Blazor treats a list or a dictionary parameter as changed on every render of the parent,
/// so without this the field, the court, the game flow, the drive chart and the log all redraw on
/// every update of the window, whatever it changed. The window stamps what it hands in with a
/// <c>Version</c>: while the stamp is the same, the lists are the same, and the graphic redraws only
/// when the stamp moves, when one of its other parameters that is a value (a string, a number, a
/// flag) changes, or when it asks to itself (the pointer, a key, a step of watching back).
///
/// <para>
/// With no <c>Version</c> handed in — a window that stamps nothing — every set is a change, which is
/// how the graphics drew before: nothing is skipped and every derived index is rebuilt.
/// </para>
///
/// <para>
/// How a parameter is compared: a value (a string, a number, a flag, an enum, a nullable of one) by
/// <see cref="object.Equals(object, object)"/>; a list or a dictionary not at all, since the stamp
/// stands for it; a callback not at all, since it is read when it is called; and any other object
/// (the window's shared <see cref="PlayPointer"/>) by reference. Used by
/// <see cref="ComponentBase.SetParametersAsync"/> before the base sets the properties, so it sees the
/// incoming values against the ones last read.
/// </para>
/// </summary>
public sealed class RenderGate
{
    /// <summary>The parameter the stamp is handed in as.</summary>
    public const string VersionName = "Version";

    private Dictionary<string, object?> _seen = new(StringComparer.Ordinal);
    private bool _read;
    private bool _setting;

    /// <summary>The stamp last handed in; null when the window stamps nothing.</summary>
    public long? Version { get; private set; }

    /// <summary>
    /// Whether the data behind the lists is new this set: always with no stamp, and on the first set;
    /// otherwise when the stamp moved. A graphic rebuilds what it derives from its lists on this.
    /// </summary>
    public bool DataChanged { get; private set; } = true;

    /// <summary>Whether anything handed in this set differs from the last: the data, or a value.</summary>
    public bool Changed { get; private set; } = true;

    /// <summary>Reads a set of parameters against the last, before they are applied.</summary>
    public void Read(ParameterView parameters)
    {
        long? version = null;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            if (string.Equals(parameter.Name, VersionName, StringComparison.Ordinal))
            {
                version = parameter.Value is long v ? v : null;
                continue;
            }

            if (Compared(parameter.Value))
            {
                values[parameter.Name] = parameter.Value;

                // A cascaded value is often built anew by its provider on every render of its
                // own (FormGroup's DeskSectionState): it is compared by its value, not its instance.
                if (parameter.Cascading)
                    _byValue.Add(parameter.Name);
            }
        }

        var valuesChanged = !_read || values.Count != _seen.Count
            || values.Any(kv => !_seen.TryGetValue(kv.Key, out var was)
                                || (_byValue.Contains(kv.Key) ? !Equals(was, kv.Value) : !Same(was, kv.Value)));

        DataChanged = !_read || version is null || version != Version;
        Changed = DataChanged || valuesChanged;
        Version = version;
        _seen = values;
        _read = true;
    }

    /// <summary>The parameters are being applied: a render asked for now is the set's own.</summary>
    public void Begin() => _setting = true;

    /// <summary>The set is applied: a render asked for from here on is the graphic's own.</summary>
    public void End() => _setting = false;

    /// <summary>
    /// Whether to render: a render the graphic asks for itself always; one that comes with a set of
    /// parameters only when something in it changed.
    /// </summary>
    public bool ShouldRender() => !_setting || Changed;

    /// <summary>Whether a parameter's value is compared at all: everything but a collection and a callback.</summary>
    private static bool Compared(object? value) => value switch
    {
        null or string => true,
        Delegate => false,
        IEnumerable => false,
        _ when IsCallback(value.GetType()) => false,
        _ => true,
    };

    private static bool IsCallback(Type type)
        => type == typeof(EventCallback) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EventCallback<>));

    /// <summary>The parameters that arrive by cascade, compared by value (<see cref="Read"/>).</summary>
    private readonly HashSet<string> _byValue = new(StringComparer.Ordinal);

    private static bool Same(object? was, object? now)
    {
        if (was is null || now is null)
            return was is null && now is null;

        return was.GetType().IsValueType || was is string ? Equals(was, now) : ReferenceEquals(was, now);
    }
}
