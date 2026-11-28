using Microsoft.JSInterop;

namespace XLines.Desk.Theming;

// ThemeService: the choices an operator makes, and the machine's own changes of mind.
public sealed partial class ThemeService
{
    /// <summary>Records a new choice, persists it, and repaints. A no-op if nothing moved.</summary>
    public async Task SetModeAsync(DeskThemeMode mode)
    {
        if (mode == Mode)
            return;

        var before = Stamped;
        Mode = mode;

        var module = await ModuleAsync();
        await module.InvokeVoidAsync("store", mode.ToString());

        await CrossFadeAsync(before, PaintAsync);
    }

    /// <summary>
    /// Records a new family, persists it, and repaints. A no-op if nothing moved — but picking
    /// Standard while it is only the default is a move: it pins Standard against Increase Contrast.
    /// </summary>
    public async Task SetFamilyAsync(DeskThemeFamily family)
    {
        if (family == Family && _familyChosen)
            return;

        var before = Stamped;
        Family = family;
        _familyChosen = true;

        var module = await ModuleAsync();
        await module.InvokeVoidAsync("storeFamily", family.ToString());

        await CrossFadeAsync(before, PaintAsync);
    }

    /// <summary>
    /// Records a new accent for the showing family, persists it, and repaints. A no-op if nothing
    /// moved, and for a key the showing family does not offer.
    /// </summary>
    public Task SetAccentAsync(string key) => SetAccentAsync(ShowingFamily, key);

    /// <summary>
    /// Records one of the Standard desk's named accents. Recorded even while another family shows —
    /// a caller that sets it is stating the Standard desk's accent for when it returns.
    /// </summary>
    public Task SetAccentAsync(DeskAccent accent) => SetAccentAsync(DeskThemeFamily.Standard, DeskAccents.Key(accent));

    /// <summary>
    /// Records one family's accent, persists it under that family, and repaints. A no-op if nothing
    /// moved, and for a key the family does not offer. Recorded whether or not the family is
    /// showing; it is stamped only while it is.
    /// </summary>
    public async Task SetAccentAsync(DeskThemeFamily family, string key)
    {
        var accent = DeskThemeFamilies.Info(family).FindAccent(key);

        if (accent is null || accent == AccentOf(family))
            return;

        var before = Stamped;
        _accents[family] = accent.Key;

        var module = await ModuleAsync();
        await module.InvokeVoidAsync("storeAccent", DeskThemeFamilies.Slug(family), accent.Key);

        await CrossFadeAsync(before, PaintAsync);
    }

    /// <summary>
    /// Records a look's new position — by its stored name, read as a stored value is — persists it
    /// under the look's key, and restamps every look inside the cross-fade. A no-op if nothing
    /// moved, and for a name the look does not define. Recorded even while the look is not offered
    /// — the glass under Reduce Transparency: the row is hidden then, but a caller that sets it is
    /// stating the look for when the setting goes off.
    /// </summary>
    public async Task SetLookAsync(DeskLook look, string stored)
    {
        var option = look.Find(stored);

        if (option is null || option == Chosen(look))
            return;

        var before = Stamped;
        _looks[look] = option;

        var module = await ModuleAsync();
        await module.InvokeVoidAsync("storeValue", look.StorageKey, option.Stored);

        await CrossFadeAsync(before, ApplyLooksAsync);
    }

    /// <summary>Records a new glass (<see cref="SetLookAsync"/>).</summary>
    public Task SetGlassAsync(DeskGlass glass) => SetLookAsync(DeskLooks.Glass, glass.ToString());

    /// <summary>Records new corners (<see cref="SetLookAsync"/>).</summary>
    public Task SetShapeAsync(DeskShape shape) => SetLookAsync(DeskLooks.Shape, shape.ToString());

    /// <summary>Records a new density (<see cref="SetLookAsync"/>).</summary>
    public Task SetDensityAsync(DeskDensity density) => SetLookAsync(DeskLooks.Density, density.ToString());

    /// <summary>Records a new ground (<see cref="SetLookAsync"/>).</summary>
    public Task SetBackdropAsync(DeskBackdrop backdrop) => SetLookAsync(DeskLooks.Backdrop, backdrop.ToString());

    /// <summary>Records a new face (<see cref="SetLookAsync"/>).</summary>
    public Task SetTypefaceAsync(DeskTypeface typeface) => SetLookAsync(DeskLooks.Typeface, typeface.ToString());

    /// <summary>
    /// Puts every appearance setting back where a fresh browser has it — System, no family chosen
    /// (so Increase Contrast may choose again), every family in its own accent, every look at its
    /// default — forgets every stored choice, and repaints in one cross-fade. The scales are the
    /// Window manager's, kept with the layout, and are not touched.
    /// </summary>
    public async Task ResetAppearanceAsync()
    {
        var before = Stamped;

        Mode = DeskThemeMode.System;
        Family = DeskThemeFamily.Standard;
        _familyChosen = false;
        _accents.Clear();
        _looks.Clear();

        var module = await ModuleAsync();
        await module.InvokeVoidAsync("forgetAppearance",
            DeskThemeFamilies.All.Select(DeskThemeFamilies.Slug).ToArray(),
            DeskLooks.All.Select(look => look.StorageKey).ToArray());

        await CrossFadeAsync(before, async () =>
        {
            await PaintAsync();
            await ApplyLooksAsync();
        });
    }

    /// <summary>
    /// The machine changed its mind — sunset, or a settings toggle. Called from theme.js.
    /// </summary>
    /// <remarks>
    /// The preference is recorded whatever the mode, rather than only under
    /// <see cref="DeskThemeMode.System"/>: an operator sitting on <see cref="DeskThemeMode.Light"/>
    /// whose machine goes dark and who then switches back to System must land on dark, and
    /// they will not if this method took an early exit and left the flag stale.
    /// <para>
    /// The same rule holds for Increase Contrast and Reduce Transparency: theme.js reports all
    /// three whenever any one moves, every one is recorded, and the desk is repainted only if
    /// what is showing actually changed. Reduce Transparency moving is always announced, even when
    /// no palette moved: the glass comes off or goes back on with it, and the Window manager's
    /// Glass row is offered only while there is glass to tint.
    /// </para>
    /// </remarks>
    [JSInvokable]
    public async Task OnSystemPreferenceChanged(bool prefersDark, bool moreContrast, bool reducedTransparency)
    {
        var showing = (Attribute, AccentAttribute);
        var transparencyMoved = reducedTransparency != _systemReducedTransparency;

        _systemPrefersDark = prefersDark;
        _systemPrefersMoreContrast = moreContrast;
        _systemReducedTransparency = reducedTransparency;

        if (transparencyMoved)
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("applyTransparency", reducedTransparency);
            await ApplyLooksAsync();
        }

        var repaint = (Attribute, AccentAttribute) != showing;

        if (repaint)
            await PaintAsync();

        if (repaint || transparencyMoved)
            await NotifyAsync();
    }

    /// <summary>Only the appearance moved; the contrast and transparency settings stand as they were.</summary>
    public Task OnSystemPreferenceChanged(bool prefersDark)
        => OnSystemPreferenceChanged(prefersDark, _systemPrefersMoreContrast, _systemReducedTransparency);
}
