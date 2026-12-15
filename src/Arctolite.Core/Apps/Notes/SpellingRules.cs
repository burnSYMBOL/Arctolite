namespace Arctolite.Core.Apps.Notes;

/// <summary>
/// Which of the spell checker's findings Notes underlines. Notes is also a code editor, so words that are clearly
/// not prose — identifiers (snake_case, camelCase, PascalCase with inner capitals), ALL-CAPS constants, anything with
/// digits, single letters, and parts of paths, addresses or e-mail — are left alone.
/// </summary>
public static class SpellingRules
{
    /// <summary>True when the word <paramref name="start"/>..+<paramref name="length"/> of <paramref name="line"/> should be underlined.</summary>
    public static bool ShouldFlag(string line, int start, int length)
    {
        if (start < 0 || length < 2 || start + length > line.Length) return false;
        var word = line.AsSpan(start, length);
        int upper = 0, letters = 0;
        for (int i = 0; i < word.Length; i++)
        {
            char c = word[i];
            if (char.IsDigit(c) || c == '_') return false;
            if (char.IsLetter(c)) letters++;
            if (char.IsUpper(c)) { upper++; if (i > 0 && char.IsLower(word[i - 1])) return false; } // camelCase / PascalCase
        }
        if (letters < 2) return false;
        if (upper == letters) return false; // ALL CAPS: a constant or an acronym
        // Glued to code or an address: foo.bar, a/b, x@y, $var, #tag, \path, ::member, `code`.
        char before = start > 0 ? line[start - 1] : ' ', after = start + length < line.Length ? line[start + length] : ' ';
        if (before is '_' or '$' or '@' or '#' or '\\' or '/' or '`' or '<' || after is '_' or '@' or '\\' or '/' or '`' or '(' or '>') return false;
        if (before == '.' && start > 1 && char.IsLetterOrDigit(line[start - 2])) return false; // obj.member, file.ext
        if (after == '.' && start + length + 1 < line.Length && char.IsLetter(line[start + length + 1])) return false; // name.ext
        return true;
    }
}
