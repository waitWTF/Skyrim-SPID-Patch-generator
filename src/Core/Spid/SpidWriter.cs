using System.Text;

namespace WearableDistributor.Spid;

/// <summary>One item of a file to write: a comment line, a blank line or an entry.</summary>
public abstract record SpidWriterItem
{
    public sealed record Comment(string Text) : SpidWriterItem;
    public sealed record Blank : SpidWriterItem;
    public sealed record Entry(SpidEntry Value, string? CommentAbove = null) : SpidWriterItem;
}

/// <summary>
/// Writes canonical SPID lines that SPID's sanitizer leaves alone (01 §1.4, "Implications for the app"):
/// explicit case-exact keys, no spaces around separators, <c>0xLOCALID~Plugin.ext</c> without the load-order byte
/// or leading zeros, <c>NONE</c> for empty middle sections, trailing default sections left out, comments only on
/// their own line. <c>SpidParser.ParseLine(Write(e)).Entry == e</c> for every canonical entry.
/// </summary>
public static class SpidWriter
{
    public const string WindowsNewLine = "\r\n";

    /// <summary>The canonical line for one entry (no newline).</summary>
    public static string Write(SpidEntry entry)
    {
        if (entry.Key.Type is SpidLineType.Linked or SpidLineType.ExclusiveGroup or SpidLineType.Unknown)
            return (entry.RawKey ?? entry.Key.Text) + " = " + Clean(entry.RawValue ?? entry.Target.Text);

        var sections = new List<string>
        {
            FormText(entry.Target),
            Filter(entry.StringFilters, atom => atom.ToString()),
            Filter(entry.FormFilters, FormText),
            Levels(entry.LevelFilters),
            Traits(entry.Traits),
            entry.Count is null ? "" : entry.Count.ToString(),
            entry.Chance.IsDefault ? "" : entry.Chance.ToString(),
        };
        while (sections.Count > 1 && sections[^1].Length == 0) sections.RemoveAt(sections.Count - 1);
        for (var i = 1; i < sections.Count; i++)
            if (sections[i].Length == 0) sections[i] = "NONE";
        return entry.Key.Text + " = " + string.Join('|', sections);
    }

    public static string Write(SpidLine line) => Write(line.Entry);

    /// <summary>A whole file. Comments become their own <c>; …</c> lines; multi-line comments are split.</summary>
    public static string WriteFile(IEnumerable<SpidWriterItem> items, string newLine = WindowsNewLine)
    {
        var builder = new StringBuilder();
        foreach (var item in items)
        {
            switch (item)
            {
                case SpidWriterItem.Comment comment: AppendComment(builder, comment.Text, newLine); break;
                case SpidWriterItem.Blank: builder.Append(newLine); break;
                case SpidWriterItem.Entry entry:
                    if (!string.IsNullOrWhiteSpace(entry.CommentAbove)) AppendComment(builder, entry.CommentAbove, newLine);
                    builder.Append(Write(entry.Value)).Append(newLine);
                    break;
            }
        }
        return builder.ToString();
    }

    public static string WriteFile(IEnumerable<SpidEntry> entries, string newLine = WindowsNewLine) =>
        WriteFile(entries.Select(entry => (SpidWriterItem)new SpidWriterItem.Entry(entry)), newLine);

    private static void AppendComment(StringBuilder builder, string text, string newLine)
    {
        foreach (var line in SpidParser.SplitLines(text))
            builder.Append("; ").Append(line.Trim()).Append(newLine);
    }

    private static string Clean(string text) => text.Replace('\r', ' ').Replace('\n', ' ');

    private static string FormText(SpidFormRef form) => form.Kind switch
    {
        SpidFormRefKind.FormIdPlugin => SpidFormRef.Format(form.LocalId, form.Plugin),
        SpidFormRefKind.PluginName => form.Plugin,
        _ => form.Text,
    };

    private static string Filter<T>(SpidFilter<T> filter, Func<T, string> atom) =>
        string.Join(',', filter.Clauses.Select(clause => (clause.Negated ? "-" : "") + string.Join('+', clause.AllOf.Select(atom))));

    private static string Levels(SpidLevelFilters levels)
    {
        var parts = new List<string>();
        if (levels.ActorLevel is not null) parts.Add(levels.ActorLevel.ToString());
        parts.AddRange(levels.Skills.Select(skill => skill.ToString()));
        return string.Join(',', parts);
    }

    private static string Traits(SpidTraits traits)
    {
        var parts = new List<string>();
        if (traits.Sex != SpidSex.Any) parts.Add(traits.Sex == SpidSex.Female ? "F" : "M");
        void Add(bool? value, string letter) { if (value is not null) parts.Add((value.Value ? "" : "-") + letter); }
        Add(traits.Unique, "U");
        Add(traits.Summonable, "S");
        Add(traits.Child, "C");
        Add(traits.Leveled, "L");
        Add(traits.Teammate, "T");
        Add(traits.Dead, "D");
        return string.Join('/', parts);
    }
}
