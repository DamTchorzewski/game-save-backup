using System.Text;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// A node of Valve's text KeyValues format (libraryfolders.vdf, appmanifest_*.acf): either a string value or a list
/// of children. Keys are matched without case, as Steam writes them in more than one spelling.
/// </summary>
internal sealed class VdfNode
{
    private readonly List<KeyValuePair<string, VdfNode>> _children = [];

    private VdfNode(string? value) => Value = value;

    public string? Value { get; }

    public IReadOnlyList<KeyValuePair<string, VdfNode>> Children => _children;

    public VdfNode? this[string key] =>
        _children.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    public string? Get(string key) => this[key]?.Value;

    /// <summary>Parses a document; the result is a node whose children are the top-level keys.</summary>
    /// <exception cref="FormatException">The text is not KeyValues.</exception>
    public static VdfNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var position = 0;
        var root = new VdfNode(null);
        ReadChildren(text, ref position, root, topLevel: true);
        return root;
    }

    private static void ReadChildren(string text, ref int position, VdfNode parent, bool topLevel)
    {
        while (true)
        {
            var key = ReadToken(text, ref position);
            if (key is null)
            {
                if (!topLevel)
                {
                    throw new FormatException("A '{' block is not closed.");
                }

                return;
            }

            if (key.Value.Token == "}" && !key.Value.Quoted)
            {
                if (topLevel)
                {
                    throw new FormatException("A '}' closes nothing.");
                }

                return;
            }

            var value = ReadToken(text, ref position)
                        ?? throw new FormatException($"The key '{key.Value.Token}' has no value.");
            if (value.Token == "{" && !value.Quoted)
            {
                var node = new VdfNode(null);
                ReadChildren(text, ref position, node, topLevel: false);
                parent._children.Add(new(key.Value.Token, node));
            }
            else
            {
                parent._children.Add(new(key.Value.Token, new VdfNode(value.Token)));
            }
        }
    }

    private static (string Token, bool Quoted)? ReadToken(string text, ref int position)
    {
        while (position < text.Length)
        {
            var c = text[position];
            if (char.IsWhiteSpace(c))
            {
                position++;
            }
            else if (c == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] != '\n')
                {
                    position++;
                }
            }
            else if (c == '[')
            {
                // A platform condition such as [$WIN32]: not used by the files SaveVault reads.
                var end = text.IndexOf(']', position);
                position = end < 0 ? text.Length : end + 1;
            }
            else
            {
                break;
            }
        }

        if (position >= text.Length)
        {
            return null;
        }

        if (text[position] is '{' or '}')
        {
            return (text[position++].ToString(), false);
        }

        var builder = new StringBuilder();
        if (text[position] == '"')
        {
            position++;
            while (position < text.Length && text[position] != '"')
            {
                if (text[position] == '\\' && position + 1 < text.Length)
                {
                    position++;
                    builder.Append(text[position] switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        _ => text[position],
                    });
                }
                else
                {
                    builder.Append(text[position]);
                }

                position++;
            }

            if (position >= text.Length)
            {
                throw new FormatException("A quoted string is not closed.");
            }

            position++;
            return (builder.ToString(), true);
        }

        while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"'))
        {
            builder.Append(text[position++]);
        }

        return (builder.ToString(), false);
    }
}
