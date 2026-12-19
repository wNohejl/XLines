using System.Text.RegularExpressions;
using XLines.Desk.Tests.Support;

namespace XLines.Desk.Tests;

/// <summary>
/// The Desk names its own icons and columns (ADR 0034): a glyph is a <see cref="DeskIcons"/>
/// constant and a grid column a <c>DeskColumn</c> or <c>DeskTemplateColumn</c>, so leaving
/// MudBlazor changes DeskIcons.cs and Primitives/DeskGridColumn.cs, not every window. Read from
/// the source under src/XLines.Desk. (src/XLines.Desk.Templates pins the published 0.5.0 package
/// and is outside that folder, so it is not read here.)
/// </summary>
public class DeskMudNameConventionTests
{
    private static string DeskRoot => Path.Combine(Repo.Root(), "src", "XLines.Desk");

    /// <summary>Every .razor and .cs file under src/XLines.Desk, by its path from there with '/'.</summary>
    private static IEnumerable<(string Path, string Text)> Sources() =>
        Directory.EnumerateFiles(DeskRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => (Path: Path.GetRelativePath(DeskRoot, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Path.StartsWith("bin/", StringComparison.Ordinal) && !f.Path.StartsWith("obj/", StringComparison.Ordinal))
            .Select(f => (f.Path, File.ReadAllText(f.File)));

    [Fact]
    public void Material_glyphs_are_named_only_in_DeskIcons()
    {
        var offences = Sources()
            .Where(s => s.Path != "DeskIcons.cs")
            .Select(s => (s.Path, Count: Regex.Matches(s.Text, @"\bIcons\.Material\b").Count))
            .Where(s => s.Count > 0)
            .Select(s => $"{s.Path}: {s.Count}")
            .ToList();

        Assert.True(offences.Count == 0,
            "Name the glyph by its DeskIcons constant, not Icons.Material:\n" + string.Join("\n", offences));

        // The scan reads the source it means to: DeskIcons.cs is where every glyph is named.
        Assert.Contains(Sources(), s => s.Path == "DeskIcons.cs" && s.Text.Contains("Icons.Material.Filled.", StringComparison.Ordinal));
    }

    [Fact]
    public void Mud_grid_columns_are_declared_only_by_the_Desk_grid()
    {
        var offences = Sources()
            .Where(s => !Regex.IsMatch(s.Path, @"^Primitives/DeskGrid[^/]*$"))
            .Where(s => Regex.IsMatch(s.Text, @"<(PropertyColumn|TemplateColumn)\b"))
            .Select(s => s.Path)
            .ToList();

        Assert.True(offences.Count == 0,
            "Declare a DeskColumn or DeskTemplateColumn, not MudDataGrid's column:\n" + string.Join("\n", offences));
    }
}
