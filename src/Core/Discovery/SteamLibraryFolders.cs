using System.Text;

namespace WearableDistributor;

/// <summary>One Steam library from <c>steamapps/libraryfolders.vdf</c>.</summary>
public sealed record SteamLibrary(string Path, IReadOnlySet<string> AppIds)
{
    public bool HasSkyrim => AppIds.Contains(GameRootInspector.SteamAppId);
}

/// <summary>Minimal Valve KeyValues reader for <c>libraryfolders.vdf</c> (both the 2021+ and the older flat format).</summary>
public static class SteamLibraryFolders
{
    public static IReadOnlyList<SteamLibrary> Parse(string text)
    {
        var tokens = Tokenize(text ?? "");
        var libraries = new List<SteamLibrary>();
        // Walk "libraryfolders" { "<n>" { "path" "..." "apps" { "489830" "123" } } } and the old "<n>" "path" form.
        var position = 0;
        if (tokens.Count >= 2 && tokens[0] is { Quoted: true } && tokens[1].Text == "{") position = 2;
        while (position < tokens.Count && tokens[position].Text != "}")
        {
            var key = tokens[position++];
            if (position >= tokens.Count) break;
            if (tokens[position].Quoted)
            {
                var value = tokens[position++].Text;
                if (int.TryParse(key.Text, out _)) libraries.Add(new SteamLibrary(value, new HashSet<string>()));
                continue;
            }
            if (tokens[position].Text != "{") break;
            position++;
            string? path = null; var apps = new HashSet<string>(StringComparer.Ordinal);
            while (position < tokens.Count && tokens[position].Text != "}")
            {
                var name = tokens[position++].Text;
                if (position >= tokens.Count) break;
                if (tokens[position].Text == "{")
                {
                    position++;
                    while (position < tokens.Count && tokens[position].Text != "}")
                    {
                        var appKey = tokens[position++].Text;
                        if (position < tokens.Count && tokens[position].Quoted) position++;
                        else if (position < tokens.Count && tokens[position].Text == "{") position = SkipBlock(tokens, position);
                        if (name.Equals("apps", StringComparison.OrdinalIgnoreCase)) apps.Add(appKey);
                    }
                    position++;
                }
                else
                {
                    var value = tokens[position++].Text;
                    if (name.Equals("path", StringComparison.OrdinalIgnoreCase)) path = value;
                }
            }
            position++;
            if (path is { Length: > 0 }) libraries.Add(new SteamLibrary(path, apps));
        }
        return libraries;
    }

    private static int SkipBlock(List<Token> tokens, int position)
    {
        var depth = 0;
        for (; position < tokens.Count; position++)
        {
            if (tokens[position].Text == "{" && !tokens[position].Quoted) depth++;
            else if (tokens[position].Text == "}" && !tokens[position].Quoted && --depth == 0) return position + 1;
        }
        return position;
    }

    private readonly record struct Token(string Text, bool Quoted);

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
            if (c is '{' or '}') { tokens.Add(new Token(c.ToString(), false)); continue; }
            if (c != '"') continue;
            var builder = new StringBuilder();
            for (i++; i < text.Length && text[i] != '"'; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length) { i++; builder.Append(text[i] switch { 'n' => '\n', 't' => '\t', _ => text[i] }); }
                else builder.Append(text[i]);
            }
            tokens.Add(new Token(builder.ToString(), true));
        }
        return tokens;
    }
}
