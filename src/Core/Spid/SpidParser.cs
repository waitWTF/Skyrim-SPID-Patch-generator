using System.Globalization;
using System.Text.RegularExpressions;

namespace WearableDistributor.Spid;

/// <summary>
/// Parses <c>_DISTR.ini</c> text with SPID's own rules (docs/research/01-spid.md §1, EBNF §6.1):
/// case-sensitive keys, whole-line <c>;</c>/<c>#</c> comments only, entries under a <c>[Section]</c> ignored,
/// at most 7 <c>|</c> sections, <c>NONE</c> or empty for unused sections, SPID's sanitizer applied first.
/// </summary>
public static partial class SpidParser
{
    /// <summary>The type keys SPID accepts, exactly as written (01 §1.3).</summary>
    public static readonly IReadOnlyList<string> TypeNames =
        ["Form", "Spell", "Perk", "Item", "Shout", "LevSpell", "Package", "Outfit", "Keyword", "Faction", "SleepOutfit", "Skin"];

    public const int MaxSections = 7;

    /// <summary>Parses a whole file. Lines under a section header are reported once and skipped.</summary>
    public static SpidFile ParseFile(string path, string text, SpidOptions? options = null)
    {
        options ??= SpidOptions.Default;
        var lines = new List<SpidLine>();
        var fileDiagnostics = new List<SpidDiagnostic>();
        string? section = null;
        var number = 0;
        foreach (var rawLine in SplitLines(text))
        {
            number++;
            var raw = number == 1 ? rawLine.TrimStart('﻿') : rawLine;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || IsComment(trimmed)) continue;
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                section = trimmed[1..^1].Trim();
                fileDiagnostics.Add(new(SpidSeverity.Warning, SpidCodes.SectionIgnored,
                    $"Everything below the header [{section}] is ignored by SPID. SPID only reads lines above the first [section] header.",
                    path, number, "Remove the header or move the lines above it."));
                continue;
            }
            if (section is not null) continue;
            var line = ParseLine(raw, options, path, number);
            if (line is null)
                fileDiagnostics.Add(new(SpidSeverity.Warning, SpidCodes.NotAnEntry,
                    "This line has no '=' so SPID ignores it.", path, number, "Write it as 'Type = Form|…' or start it with ';' to make it a comment."));
            else lines.Add(line);
        }
        return new SpidFile(path, lines.ToValueList(), fileDiagnostics.ToValueList());
    }

    /// <summary>
    /// Parses one physical line. Returns null for blank lines, comments, section headers and lines without <c>=</c>.
    /// </summary>
    public static SpidLine? ParseLine(string text, SpidOptions? options = null, string sourceFile = "", int lineNumber = 0)
    {
        options ??= SpidOptions.Default;
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || IsComment(trimmed) || (trimmed.StartsWith('[') && trimmed.EndsWith(']'))) return null;
        var equals = trimmed.IndexOf('=');
        if (equals < 0) return null;
        var context = new Context(options, sourceFile, lineNumber);
        var entry = ParseEntry(trimmed[..equals].Trim(), trimmed[(equals + 1)..].Trim(), context);
        return new SpidLine(entry, sourceFile, lineNumber, text, context.Diagnostics.ToValueList());
    }

    /// <summary>Whole-line comment check (CSimpleIni: first non-blank char is ';' or '#').</summary>
    public static bool IsComment(string trimmedLine) => trimmedLine.StartsWith(';') || trimmedLine.StartsWith('#');

    /// <summary>
    /// SPID's sanitizer (01 §1.4): <c>" - "</c> → <c>~</c>, whitespace around <c>|</c> and <c>,</c> removed,
    /// leading zeros after <c>0x</c> stripped. If the result differs, SPID writes it back into the file.
    /// </summary>
    public static string Sanitize(string value)
    {
        var result = value.Replace(" - ", "~", StringComparison.Ordinal);
        result = SeparatorSpaces().Replace(result, "$1");
        result = string.Join('|', result.Split('|').Select(section =>
            string.Join(',', section.Split(',').Select(item =>
                string.Join('+', item.Split('+').Select(NormalizeFormIdToken))))));
        return result;
    }

    private static string NormalizeFormIdToken(string token)
    {
        var tilde = token.IndexOf('~');
        if (tilde <= 0) return token;
        var negation = token.StartsWith('-') ? "-" : "";
        var idText = token[negation.Length..tilde];
        var prefixed = idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var digits = prefixed ? idText[2..] : idText;
        if (digits.Length == 0 || !digits.All(Uri.IsHexDigit)) return token;
        var trimmed = digits.TrimStart('0');
        if (trimmed.Length == 0) trimmed = "0";
        if (prefixed && trimmed == digits) return token;
        return negation + "0x" + trimmed + token[tilde..];
    }

    /// <summary>Classifies a form token (01 §1.4 order: <c>~</c>, plugin name, <c>0x</c> hex, EditorID).</summary>
    public static SpidFormRef ParseFormRef(string token)
    {
        if (token.Contains('~'))
        {
            var split = token.IndexOf('~');
            var idText = token[..split];
            var plugin = token[(split + 1)..];
            if (idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) idText = idText[2..];
            if (idText.Length == 0 || idText.Length > 8 || !uint.TryParse(idText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) || !IsPluginName(plugin))
                return new SpidFormRef(SpidFormRefKind.Invalid, token);
            var local = StripLoadOrderByte(id, plugin);
            return new SpidFormRef(SpidFormRefKind.FormIdPlugin, SpidFormRef.Format(local, plugin), local, plugin);
        }
        if (token.Contains(".es", StringComparison.OrdinalIgnoreCase))
            return IsPluginName(token) ? SpidFormRef.PluginName(token) : new SpidFormRef(SpidFormRefKind.Invalid, token);
        if (HexId().IsMatch(token))
        {
            var id = uint.Parse(token[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new SpidFormRef(SpidFormRefKind.RawFormId, "0x" + id.ToString("X", CultureInfo.InvariantCulture), id);
        }
        return SpidFormRef.EditorId(token);
    }

    /// <summary>
    /// Removes the load-order byte: light IDs (<c>0xFExxxyyy</c>) keep the low 3 hex digits, full IDs the low 6.
    /// </summary>
    public static uint StripLoadOrderByte(uint id, string plugin)
    {
        if (id <= 0xFFFFFF) return id;
        return (id >> 24) == 0xFE || plugin.EndsWith(".esl", StringComparison.OrdinalIgnoreCase) ? id & 0xFFF : id & 0xFFFFFF;
    }

    public static bool IsPluginName(string text) =>
        text.Length > 4 && text.IndexOfAny(['|', '~', ',', '+', '\\', '/']) < 0 &&
        (text.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) || text.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) || text.EndsWith(".esl", StringComparison.OrdinalIgnoreCase));

    private sealed class Context(SpidOptions options, string file, int line)
    {
        public SpidOptions Options { get; } = options;
        public List<SpidDiagnostic> Diagnostics { get; } = [];
        public void Add(SpidSeverity severity, string code, string message, string? suggestion = null) =>
            Diagnostics.Add(new SpidDiagnostic(severity, code, message, file, line, suggestion));
    }

    private static SpidEntry ParseEntry(string keyText, string value, Context context)
    {
        var key = ParseKey(keyText, context);
        if (key.Type is SpidLineType.Linked or SpidLineType.ExclusiveGroup or SpidLineType.Unknown)
        {
            var form = value.Split('|')[0].Trim();
            // Unknown keys still get a classified target so callers can read operands of near-miss lines.
            var unknownTarget = key.Type == SpidLineType.Unknown && form.Length > 0 ? ParseFormRef(Sanitize(value).Split('|')[0].Trim()) : SpidFormRef.EditorId(form);
            return SpidEntry.Create(key, unknownTarget) with { RawKey = keyText, RawValue = value };
        }

        if (value.Contains(';'))
            context.Add(value.Split('|')[0].Contains(';') ? SpidSeverity.Error : SpidSeverity.Warning, SpidCodes.InlineComment,
                "This line contains ';'. SPID has no inline comments, so the ';' and the text after it become part of the value.",
                "Put the comment on its own line above, starting with ';'.");

        var sanitized = Sanitize(value);
        if (sanitized != value)
            context.Add(SpidSeverity.Info, SpidCodes.Rewrite,
                "SPID will rewrite this line inside your file the next time the game starts (spaces around | or , or an old FormID style).",
                "Write it as: " + keyText + " = " + sanitized);

        var sections = sanitized.Split('|');
        if (sections.Length > MaxSections)
            context.Add(SpidSeverity.Error, SpidCodes.TooManySections,
                $"This line has {sections.Length} sections but SPID allows at most {MaxSections} (6 '|' separators). SPID skips the whole line.",
                "Remove the extra '|'.");
        string Section(int index) => index < sections.Length && !IsNone(sections[index]) ? sections[index] : "";

        var target = ParseTarget(sections[0].Trim(), Section(1), context);
        var strings = ParseStringFilters(Section(1), context);
        var forms = ParseFormFilters(Section(2), context);
        var levels = ParseLevelFilters(Section(3), context);
        var traits = ParseTraits(Section(4), context);
        var count = ParseCount(Section(5), key, context);
        var chance = ParseChance(Section(6), context);
        if (key.Type == SpidLineType.Form)
            context.Add(SpidSeverity.Info, SpidCodes.FormInference,
                "'Form =' lets SPID guess the record type. Outfit lines written this way are checked after every 'Outfit =' line, and SleepOutfit or Skin can't be guessed.",
                "Use the exact type key, e.g. 'Outfit ='.");
        return new SpidEntry(key, target, strings, forms, levels, traits, count, chance);
    }

    private static bool IsNone(string section) => section.Length == 0 || section.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase);

    private static SpidKey ParseKey(string keyText, Context context)
    {
        if (keyText == "ExclusiveGroup")
        {
            context.Add(SpidSeverity.Info, SpidCodes.NotSimulated, "Exclusive groups are read but not simulated.");
            return new SpidKey(SpidLineType.ExclusiveGroup);
        }
        if (keyText.StartsWith("Linked", StringComparison.Ordinal) || keyText.StartsWith("GlobalLinked", StringComparison.Ordinal))
        {
            context.Add(SpidSeverity.Info, SpidCodes.NotSimulated, "Linked distribution lines are read but not simulated.");
            return new SpidKey(SpidLineType.Linked);
        }
        var rest = keyText;
        var final = rest.StartsWith("Final", StringComparison.Ordinal) && rest.Length > 5;
        if (final) rest = rest[5..];
        var death = rest.StartsWith("Death", StringComparison.Ordinal) && rest.Length > 5;
        if (death) rest = rest[5..];
        var index = TypeNames.ToList().IndexOf(rest);
        if (index < 0)
        {
            var close = AllKeyForms().FirstOrDefault(known => known.Equals(keyText, StringComparison.OrdinalIgnoreCase));
            if (close is not null)
                context.Add(SpidSeverity.Error, SpidCodes.KeyCase,
                    $"SPID does not know the type '{keyText}'. Type names are case-sensitive, so SPID skips this line.", $"Write '{close}'.");
            else
                context.Add(SpidSeverity.Error, SpidCodes.UnknownKey,
                    $"SPID does not know the type '{keyText}' and skips this line.", "Use one of: " + string.Join(", ", TypeNames) + ".");
            return new SpidKey(SpidLineType.Unknown);
        }
        var type = Enum.Parse<SpidLineType>(TypeNames[index]);
        if (final && type != SpidLineType.Outfit)
        {
            context.Add(SpidSeverity.Warning, SpidCodes.FinalOnNonOutfit,
                $"'Final' only works on outfits. SPID ignores it on '{type}' lines.", $"Write '{(death ? "Death" : "")}{type}'.");
            final = false;
        }
        if (final && !context.Options.SupportsFinal)
            context.Add(SpidSeverity.Error, SpidCodes.FinalNeedsVersion, "'FinalOutfit' needs SPID 7.2 or newer. Older SPID skips this line.");
        return new SpidKey(type, final, death);
    }

    private static IEnumerable<string> AllKeyForms() =>
        TypeNames.Concat(["FinalOutfit", "DeathItem", "DeathOutfit", "FinalDeathOutfit", "ExclusiveGroup"]);

    private static SpidFormRef ParseTarget(string text, string nextSection, Context context)
    {
        if (text.Length == 0 || IsNone(text))
        {
            context.Add(SpidSeverity.Error, SpidCodes.MissingForm, "The line names nothing to distribute (the part right after '=' is empty).", "Write an EditorID or 0xID~Plugin.esp after '='.");
            return new SpidFormRef(SpidFormRefKind.Invalid, text);
        }
        var form = ParseFormRef(text);
        switch (form.Kind)
        {
            case SpidFormRefKind.PluginName when HexLike().IsMatch(nextSection):
            {
                var id = uint.Parse(nextSection.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? nextSection[2..] : nextSection, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var fixedRef = SpidFormRef.Format(StripLoadOrderByte(id, form.Plugin), form.Plugin);
                context.Add(SpidSeverity.Error, SpidCodes.PluginPipeForm,
                    $"'{text}|{nextSection}' is SkyPatcher style, not SPID. SPID reads '{text}' as the thing to give and '{nextSection}' as a name filter, so nobody gets anything.",
                    $"Write '{fixedRef}'.");
                break;
            }
            case SpidFormRefKind.PluginName:
                context.Add(SpidSeverity.Error, SpidCodes.PluginAsTarget, $"'{text}' is a plugin file, which can't be given to NPCs.", "Write 0xID~" + text + " or an EditorID.");
                break;
            case SpidFormRefKind.RawFormId:
                context.Add(SpidSeverity.Warning, SpidCodes.RawFormId,
                    $"'{text}' is a FormID without a plugin name, so it depends on your load order and breaks when it changes.", $"Write {text}~YourPlugin.esp.");
                break;
            case SpidFormRefKind.Invalid:
                context.Add(SpidSeverity.Error, SpidCodes.BadFormId, $"'{text}' is not a valid FormID~Plugin reference.", "Write it as 0x800~Plugin.esp (hex ID, then ~, then the plugin file).");
                break;
            case SpidFormRefKind.EditorId when text.Contains(' '):
                context.Add(SpidSeverity.Warning, SpidCodes.BadFormId, $"'{text}' contains a space, but EditorIDs never do. SPID will not find it.");
                break;
        }
        WarnLoadOrderByte(text, form, context);
        return form;
    }

    private static void WarnLoadOrderByte(string text, SpidFormRef form, Context context)
    {
        if (form.Kind != SpidFormRefKind.FormIdPlugin) return;
        var idText = text[..text.IndexOf('~')];
        if (idText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) idText = idText[2..];
        if (uint.TryParse(idText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) && id > 0xFFFFFF)
            context.Add(SpidSeverity.Warning, SpidCodes.LoadOrderByte,
                $"'{text}' includes the load-order position. SPID expects the ID inside the plugin.", $"Write '{form.Text}'.");
    }

    private static SpidFilter<SpidStringAtom> ParseStringFilters(string section, Context context) =>
        ParseFilter(section, context, (token, ctx) =>
        {
            if (token.StartsWith('*')) return new SpidStringAtom(token[1..], Partial: true);
            return new SpidStringAtom(token);
        }, allowPartial: true);

    private static SpidFilter<SpidFormRef> ParseFormFilters(string section, Context context) =>
        ParseFilter(section, context, (token, ctx) =>
        {
            var form = ParseFormRef(token);
            switch (form.Kind)
            {
                case SpidFormRefKind.Invalid:
                    ctx.Add(SpidSeverity.Error, SpidCodes.BadFormId, $"The NPC filter '{token}' is not a valid form reference.", "Use an EditorID, 0xID~Plugin.esp or a plugin file name.");
                    break;
                case SpidFormRefKind.RawFormId:
                    ctx.Add(SpidSeverity.Warning, SpidCodes.RawFormId, $"The NPC filter '{token}' has no plugin name, so it depends on your load order.");
                    break;
            }
            WarnLoadOrderByte(token, form, ctx);
            return form;
        }, allowPartial: false);

    private static SpidFilter<T> ParseFilter<T>(string section, Context context, Func<string, Context, T> atom, bool allowPartial)
    {
        if (section.Length == 0) return SpidFilter<T>.None;
        var clauses = new List<SpidFilterClause<T>>();
        foreach (var item in section.Split(','))
        {
            if (item.Length == 0)
            {
                context.Add(SpidSeverity.Warning, SpidCodes.EmptyAtom, "A filter list has an empty entry (two commas in a row or a trailing comma). It is ignored.");
                continue;
            }
            if (!allowPartial && item.TrimStart('-').StartsWith('*'))
                context.Add(SpidSeverity.Warning, SpidCodes.PartialInForms, $"'*' only works in name/keyword filters, not in NPC record filters. '{item}' will never match.");
            if (item.Contains('+'))
            {
                var parts = item.Split('+');
                if (parts.Any(part => part != part.Trim()))
                    context.Add(SpidSeverity.Warning, SpidCodes.SpacesAroundPlus, $"SPID does not remove spaces around '+' in '{item}', so those names must include the spaces.", "Remove the spaces around '+'.");
                var atoms = new List<T>();
                foreach (var part in parts)
                {
                    if (part.Length == 0) { context.Add(SpidSeverity.Warning, SpidCodes.EmptyAtom, $"'{item}' has an empty part around '+'."); continue; }
                    if (part.StartsWith('-') || part.StartsWith('*'))
                    {
                        if (context.Options.ModifiersInsidePlusAreLiteral)
                        {
                            context.Add(SpidSeverity.Warning, SpidCodes.ModifierMix,
                                $"'{item}' mixes '+' with '-' or '*'. SPID allows one kind per entry and reads '{part}' literally, so this entry never matches.",
                                "Split it: write the exclusion as its own entry, e.g. 'A,-B'.");
                            atoms.Add(allowPartial ? (T)(object)new SpidStringAtom(part) : atom(part, context));
                            continue;
                        }
                        if (part.StartsWith('-')) { clauses.Add(SpidFilterClause<T>.One(atom(part[1..], context), negated: true)); continue; }
                    }
                    atoms.Add(atom(part, context));
                }
                if (atoms.Count > 0) clauses.Add(new SpidFilterClause<T>(atoms.ToValueList()));
            }
            else if (item.StartsWith('-') && item.Length > 1)
            {
                var rest = item[1..];
                if (rest.StartsWith('*') && allowPartial)
                    context.Add(SpidSeverity.Warning, SpidCodes.ModifierMix, $"'{item}' combines '-' and '*'. SPID allows only one, so it excludes the literal text '{rest}'.");
                clauses.Add(SpidFilterClause<T>.One(allowPartial ? (T)(object)new SpidStringAtom(rest) : atom(rest, context), negated: true));
            }
            else clauses.Add(SpidFilterClause<T>.One(atom(item, context)));
        }
        return new SpidFilter<T>(clauses.ToValueList());
    }

    private static SpidLevelFilters ParseLevelFilters(string section, Context context)
    {
        if (section.Length == 0) return SpidLevelFilters.None;
        SpidRange? actor = null;
        var skills = new List<SpidSkillFilter>();
        foreach (var item in section.Split(','))
        {
            var skill = SkillLevel().Match(item);
            if (skill.Success)
            {
                var index = int.Parse(skill.Groups[2].Value, CultureInfo.InvariantCulture);
                var range = ParseRange(skill.Groups[3].Value, skill.Groups[4], context, isSkill: true, item);
                if (range is null) continue;
                if (index >= 18) { context.Add(SpidSeverity.Warning, SpidCodes.LevelSyntax, $"Skill number {index} in '{item}' does not exist (0–17). SPID ignores it."); continue; }
                skills.Add(new SpidSkillFilter((SpidSkill)index, range, skill.Groups[1].Success));
                continue;
            }
            var level = ActorLevel().Match(item);
            if (level.Success)
            {
                var range = ParseRange(level.Groups[1].Value, level.Groups[2], context, isSkill: false, item);
                if (range is null) continue;
                if (actor is not null)
                    context.Add(SpidSeverity.Warning, SpidCodes.LevelRepeated, $"SPID keeps only the last level range. '{actor}' is replaced by '{range}'.", "Use one level range per line.");
                actor = range;
                continue;
            }
            context.Add(SpidSeverity.Error, SpidCodes.LevelSyntax, $"'{item}' is not a level filter SPID understands. SPID skips this line.", "Use '5/20' for levels or '14(50/100)' for skills.");
        }
        return new SpidLevelFilters(actor, skills.ToValueList());
    }

    private static SpidRange? ParseRange(string minText, Group maxGroup, Context context, bool isSkill, string item)
    {
        var min = uint.Parse(minText, CultureInfo.InvariantCulture);
        if (!maxGroup.Success)
        {
            if (!isSkill) return new SpidRange(min);
            if (context.Options.SingleSkillValueIsExact) return new SpidRange(min, min);
            context.Add(SpidSeverity.Info, SpidCodes.SkillSingle, $"'{item}' means 'skill at least {min}' in SPID's code (not 'exactly {min}').", $"Write an explicit range such as '({min}/{min})' or '({min}/100)'.");
            return new SpidRange(min);
        }
        if (maxGroup.Value.Length == 0)
        {
            if (context.Options.AcceptHalfOpenLevelRange) return new SpidRange(min);
            context.Add(SpidSeverity.Error, SpidCodes.LevelHalfOpen, $"'{item}' ends with '/'. The SPID docs allow it but the SPID code rejects the whole line.", $"Write '{min}' for 'at least {min}'.");
            return null;
        }
        var max = uint.Parse(maxGroup.Value, CultureInfo.InvariantCulture);
        if (max < min) context.Add(SpidSeverity.Warning, SpidCodes.LevelSyntax, $"'{item}' has a maximum below its minimum, so it never matches.");
        return new SpidRange(min, max);
    }

    private static SpidTraits ParseTraits(string section, Context context)
    {
        if (section.Length == 0) return SpidTraits.None;
        var traits = SpidTraits.None;
        var sexSeen = false;
        foreach (var token in section.Split('/'))
        {
            var negated = token.StartsWith('-');
            var letter = negated ? token[1..] : token;
            switch (letter)
            {
                case "M" or "F":
                    if (sexSeen) context.Add(SpidSeverity.Warning, SpidCodes.SexRepeated, "Both a male and a female trait are set. SPID uses the last one.");
                    sexSeen = true;
                    traits = traits with { Sex = (letter == "F") != negated ? SpidSex.Female : SpidSex.Male };
                    break;
                case "U": traits = traits with { Unique = !negated }; break;
                case "S": traits = traits with { Summonable = !negated }; break;
                case "C": traits = traits with { Child = !negated }; break;
                case "L": traits = traits with { Leveled = !negated }; break;
                case "T": traits = traits with { Teammate = !negated }; break;
                case "D":
                    if (!context.Options.SupportsDeadTrait)
                    {
                        context.Add(SpidSeverity.Warning, SpidCodes.DeadNeedsVersion, "The 'D' (dead) trait needs SPID 7.2 or newer. Older SPID ignores it.");
                        break;
                    }
                    traits = traits with { Dead = !negated };
                    break;
                default:
                    context.Add(SpidSeverity.Warning, SpidCodes.UnknownTrait,
                        $"'{token}' is not a SPID trait, so SPID silently ignores it.", "Use M, F, U, S, C, L, T or D, optionally with '-' in front, separated by '/'.");
                    break;
            }
        }
        return traits;
    }

    private static SpidCount? ParseCount(string section, SpidKey key, Context context)
    {
        if (section.Length == 0) return null;
        var match = CountPattern().Match(section);
        if (!match.Success)
        {
            context.Add(SpidSeverity.Warning, SpidCodes.BadCount, $"'{section}' is not a count. Use a number like '2' or a range like '1-3'.");
            return null;
        }
        if (key.Type is SpidLineType.Outfit or SpidLineType.SleepOutfit or SpidLineType.Keyword or SpidLineType.Faction or SpidLineType.Skin)
            context.Add(SpidSeverity.Info, SpidCodes.CountIgnored, $"{key.Type} lines ignore the count section.");
        var min = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Success ? new SpidCount(min, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)) : new SpidCount(min);
    }

    private static SpidChance ParseChance(string section, Context context)
    {
        if (section.Length == 0) return SpidChance.Always;
        var stable = section.EndsWith('!');
        var body = stable ? section[..^1] : section;
        var match = LeadingNumber().Match(body);
        if (!match.Success || !decimal.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
        {
            context.Add(SpidSeverity.Error, SpidCodes.BadChance, $"'{section}' is not a chance. SPID can't read it and skips the line.", "Use a number from 0 to 100, e.g. '40' or '58.3333'.");
            return SpidChance.Always;
        }
        if (match.Length != body.Length)
            context.Add(SpidSeverity.Warning, SpidCodes.BadChance, $"Only '{match.Value}' of the chance '{section}' is read; the rest is ignored.", $"Write '{match.Value}{(stable ? "!" : "")}'.");
        if (percent is < 0 or > 100)
            context.Add(SpidSeverity.Warning, SpidCodes.ChanceRange, $"The chance {match.Value} is outside 0–100. SPID treats it as {(percent > 100 ? "100 (always)" : "0 (never)")}.");
        if (stable && !context.Options.SupportsStableChance)
            context.Add(SpidSeverity.Warning, SpidCodes.StableNeedsVersion, "The '!' (same result every time for a character) needs SPID 7.3 or newer. Older SPID ignores it and re-rolls.");
        return new SpidChance(percent, stable);
    }

    internal static IEnumerable<string> SplitLines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r'));

    [GeneratedRegex(@"\s*([|,])\s*")] private static partial Regex SeparatorSpaces();
    [GeneratedRegex(@"^0[xX][0-9A-Fa-f]{1,8}$")] private static partial Regex HexId();
    [GeneratedRegex(@"^(0[xX])?[0-9A-Fa-f]{1,8}$")] private static partial Regex HexLike();
    [GeneratedRegex(@"^(w)?(\d{1,3})\((\d{1,9})(?:/(\d{0,9}))?\)$")] private static partial Regex SkillLevel();
    [GeneratedRegex(@"^(\d{1,9})(?:/(\d{0,9}))?$")] private static partial Regex ActorLevel();
    [GeneratedRegex(@"^(\d{1,9})(?:-(\d{1,9}))?$")] private static partial Regex CountPattern();
    [GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)")] private static partial Regex LeadingNumber();
}
