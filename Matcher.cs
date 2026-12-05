using System.Globalization;
using System.Text;

namespace ABAShortcut;

public record Hit(Shortcut Shortcut, string Typed, int Erase);

/// <summary>Remembers the last few typed characters, in memory only, and spots a shortcut the moment it is complete.</summary>
public class Matcher(Func<Data> data)
{
    const int Keep = 64;
    readonly StringBuilder recent = new();

    public void Reset() => recent.Clear();

    public void Backspace() { if (recent.Length > 0) recent.Length--; }

    /// <summary>Takes what one key typed. Erase is how many characters of the shortcut are already on screen.</summary>
    public Hit? Type(string typed)
    {
        recent.Append(typed);
        if (recent.Length > Keep) recent.Remove(0, recent.Length - Keep);
        var text = recent.ToString();
        var d = data();
        var found = d.Shortcuts.Where(s => text.EndsWith(d.Prefix + s.Key, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Key.Length).FirstOrDefault();
        if (found == null) return null;
        var trigger = d.Prefix + found.Key;
        var written = text[^trigger.Length..];
        recent.Clear();
        return new Hit(found, written, Math.Max(0, trigger.Length - typed.Length));
    }
}

/// <summary>Text ready to insert. Back is how far the cursor moves back to reach {cursor}.</summary>
public record Ready(string Plain, List<Para>? Format, int Back);

public static class Rules
{
    public const int LongestKey = 40, LongestPrefix = 5, LongestText = 5000;
    const char Mark = '\u0001';

    /// <summary>Returns the language key of what is wrong with a shortcut sign, or null.</summary>
    public static string? PrefixProblem(string prefix, IReadOnlyList<Shortcut> shortcuts)
    {
        if (prefix.Length is 0 or > LongestPrefix || prefix.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return "bad.prefix";
        for (int i = 0; i < shortcuts.Count; i++)
            if (Clash(prefix, shortcuts[i].Key, shortcuts.Where((_, n) => n != i)) != null) return "bad.prefixClash";
        return null;
    }

    /// <summary>Says what is wrong with a shortcut, or null when it can be saved.</summary>
    public static string? Problem(string prefix, string key, string text, IEnumerable<Shortcut> others)
    {
        if (key.Length == 0) return Lang.T("bad.empty");
        if (key.Length > LongestKey) return Lang.T("bad.long");
        if (key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return Lang.T("bad.space");
        if (text.Trim().Length == 0) return Lang.T("bad.text");
        if (text.Length > LongestText) return Lang.T("bad.textLong");
        var clash = Clash(prefix, key, others);
        return clash == null ? null : string.Format(Lang.T("bad.clash"), prefix + clash.Key);
    }

    // Replacement is instant, so a shortcut found before the end of a longer one hides the longer one.
    static Shortcut? Clash(string prefix, string key, IEnumerable<Shortcut> others) => others.FirstOrDefault(o =>
        o.Key.Equals(key, StringComparison.OrdinalIgnoreCase) || FiresInside(prefix + key, prefix + o.Key) || FiresInside(prefix + o.Key, prefix + key));

    static bool FiresInside(string small, string big)
    {
        int at = big.IndexOf(small, StringComparison.OrdinalIgnoreCase);
        return at >= 0 && at + small.Length < big.Length;
    }

    /// <summary>Fills in {date}, {time} and {clipboard}, and works out where {cursor} is.</summary>
    public static Ready Prepare(Shortcut s, DateTime now, string clipboard)
    {
        string Fill(string text) => text.Replace("\r", "")
            .Replace("{date}", now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HH:mm", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{cursor}", Mark.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{clipboard}", clipboard.Replace("\r", "").Replace(Mark.ToString(), ""), StringComparison.OrdinalIgnoreCase);

        var format = s.Format?.Select(p => new Para { List = p.List, Align = p.Align, Rtl = p.Rtl, Pieces = p.Pieces.Select(x => { var c = x.Copy(); c.T = Fill(c.T); return c; }).ToList() }).ToList();
        var plain = format == null ? Fill(s.Text) : Rich.Plain(format);
        int back = 0;
        int at = plain.IndexOf(Mark);
        if (at >= 0)
        {
            // Count what follows the cursor mark; an emoji made of two units is one step.
            var after = plain[(at + 1)..].Replace(Mark.ToString(), "");
            back = after.Count(c => !char.IsLowSurrogate(c));
            plain = plain[..at] + after;
        }
        if (format != null)
            foreach (var x in format.SelectMany(p => p.Pieces)) x.T = x.T.Replace(Mark.ToString(), "");
        return new Ready(plain, format, back);
    }
}
