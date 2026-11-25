using System.Text;

namespace WearableDistributor;

/// <summary>
/// Reader for Qt <c>QSettings</c> INI files (<c>ModOrganizer.ini</c>, <c>meta.ini</c>). Values are unescaped
/// (<c>\\</c>, <c>\"</c>, <c>\xNNNN</c>, surrounding quotes), then <c>@ByteArray(...)</c> is unwrapped as UTF-8 text.
/// <c>@Variant(...)</c> values are binary and read as empty. Keys are <c>Section/key</c>, compared case-insensitively;
/// keys outside any section belong to <c>General</c> (as QSettings does).
/// </summary>
public sealed class QtSettingsIni
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Values => values;

    public string? Get(string section, string key) => values.GetValueOrDefault(section + "/" + key);

    public string Get(string section, string key, string fallback) => Get(section, key) is { Length: > 0 } value ? value : fallback;

    public static QtSettingsIni Parse(string text)
    {
        var ini = new QtSettingsIni();
        var section = "General";
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']') { section = line[1..^1].Trim(); continue; }
            var separator = line.IndexOf('=');
            if (separator <= 0) continue;
            ini.values[section + "/" + line[..separator].Trim()] = DecodeValue(line[(separator + 1)..]);
        }
        return ini;
    }

    public static QtSettingsIni? Load(IFileSystem fileSystem, string path) => fileSystem.TryReadText(path) is { } text ? Parse(text) : null;

    /// <summary>Decodes one raw QSettings value.</summary>
    public static string DecodeValue(string raw)
    {
        var value = Unescape((raw ?? "").Trim());
        if (value.StartsWith("@ByteArray(", StringComparison.Ordinal) && value.EndsWith(')')) return value[11..^1];
        if (value.StartsWith("@Variant(", StringComparison.Ordinal)) return "";
        if (value.StartsWith("@@", StringComparison.Ordinal)) return value[1..];
        return value;
    }

    private static string Unescape(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '"') continue; // quotes only group text; they are never part of the value
            if (c != '\\' || i + 1 >= raw.Length) { builder.Append(c); continue; }
            var next = raw[++i];
            switch (next)
            {
                case 'n': builder.Append('\n'); break;
                case 't': builder.Append('\t'); break;
                case 'r': builder.Append('\r'); break;
                case '0': builder.Append('\0'); break;
                case 'a': builder.Append('\a'); break;
                case 'x':
                    var hex = 0; var digits = 0;
                    while (i + 1 < raw.Length && digits < 4 && Uri.IsHexDigit(raw[i + 1])) { hex = hex * 16 + Convert.ToInt32(raw[++i].ToString(), 16); digits++; }
                    if (digits > 0) builder.Append((char)hex); else builder.Append('x');
                    break;
                default: builder.Append(next); break; // \\ → \, \" → ", \; → ;
            }
        }
        return builder.ToString();
    }
}
