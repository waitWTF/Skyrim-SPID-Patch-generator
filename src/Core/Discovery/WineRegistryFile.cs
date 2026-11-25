using System.Text;

namespace WearableDistributor;

/// <summary>
/// Reads string values from a Wine registry text file (<c>&lt;prefix&gt;/user.reg</c>, <c>system.reg</c>) without Windows.
/// Format: <c>[Software\\Mod Organizer Team\\Mod Organizer] 1700000000</c> followed by <c>"CurrentInstance"="Skyrim SE"</c>.
/// Key paths are relative to the hive (no <c>HKEY_CURRENT_USER\</c>) and compared case-insensitively.
/// </summary>
public static class WineRegistryFile
{
    public static string? ReadString(IFileSystem fileSystem, string registryFile, string keyPath, string valueName)
        => fileSystem.TryReadText(registryFile) is { } text ? ReadString(text, keyPath, valueName) : null;

    public static string? ReadString(string text, string keyPath, string valueName)
    {
        var wanted = keyPath.Replace('/', '\\').Trim('\\');
        var inKey = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                var end = line.IndexOf(']');
                inKey = end > 0 && Unescape(line[1..end]).Trim('\\').Equals(wanted, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inKey || !line.StartsWith('"')) continue;
            var nameEnd = ClosingQuote(line, 1);
            if (nameEnd < 0 || !Unescape(line[1..nameEnd]).Equals(valueName, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = line[(nameEnd + 1)..].TrimStart();
            if (!rest.StartsWith('=')) continue;
            rest = rest[1..].Trim();
            if (rest.StartsWith("str:", StringComparison.OrdinalIgnoreCase)) rest = rest[4..];
            if (!rest.StartsWith('"')) return null; // dword:/hex: values are not strings
            var valueEnd = ClosingQuote(rest, 1);
            return valueEnd < 0 ? null : Unescape(rest[1..valueEnd]);
        }
        return null;
    }

    private static int ClosingQuote(string text, int start)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '"') return i;
        }
        return -1;
    }

    private static string Unescape(string value)
    {
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 >= value.Length) { builder.Append(value[i]); continue; }
            var next = value[++i];
            if (next == 'x')
            {
                var hex = 0; var digits = 0;
                while (i + 1 < value.Length && digits < 4 && Uri.IsHexDigit(value[i + 1])) { hex = hex * 16 + Convert.ToInt32(value[++i].ToString(), 16); digits++; }
                builder.Append(digits > 0 ? (char)hex : 'x');
            }
            else builder.Append(next switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', _ => next });
        }
        return builder.ToString();
    }
}
