using System.Globalization;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ABAShortcut;

/// <summary>A piece of text with its formatting. Size is in points; zero means the app's own size.</summary>
public class Piece
{
    public string T { get; set; } = "";
    public bool B { get; set; }
    public bool I { get; set; }
    public bool U { get; set; }
    public double Size { get; set; }
    public string? Color { get; set; }
    public string? Link { get; set; }
    public Piece Copy() => (Piece)MemberwiseClone();
}

public class Para
{
    /// <summary>Empty, "bullet" or "number".</summary>
    public string List { get; set; } = "";
    /// <summary>Empty (starting side), "center" or "end".</summary>
    public string Align { get; set; } = "";
    public bool Rtl { get; set; }
    public List<Piece> Pieces { get; set; } = new();
}

/// <summary>Turns formatted text into what the editor, the clipboard and plain typing need.</summary>
public static class Rich
{
    public static bool IsRtl(string text) => text.FirstOrDefault(char.IsLetter) is >= '\u0590' and <= '\u08FF';

    public static bool HasFormatting(IReadOnlyList<Para> paragraphs) => paragraphs.Any(p =>
        p.List.Length > 0 || p.Align.Length > 0 || p.Pieces.Any(x => x.B || x.I || x.U || x.Size > 0 || x.Color != null || x.Link != null));

    public static bool SafeLink(string? link) => Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto";

    public static List<Para> FromPlain(string text) => text.Replace("\r", "").Split('\n')
        .Select(line => new Para { Rtl = IsRtl(line), Pieces = { new Piece { T = line } } }).ToList();

    public static string Plain(IReadOnlyList<Para> paragraphs)
    {
        var lines = new List<string>();
        int number = 0;
        foreach (var p in paragraphs)
        {
            number = p.List == "number" ? number + 1 : 0;
            var mark = p.List == "bullet" ? "• " : p.List == "number" ? $"{number}. " : "";
            lines.Add(mark + string.Concat(p.Pieces.Select(x => x.T)));
        }
        return string.Join("\n", lines);
    }

    // ---------- the editor ----------

    public static List<Para> FromDocument(FlowDocument document)
    {
        var result = new List<Para>();
        void Blocks(IEnumerable<Block> blocks, string list)
        {
            foreach (var block in blocks)
            {
                if (block is Paragraph p) Read(p, list);
                else if (block is Section s) Blocks(s.Blocks, list);
                else if (block is List l)
                {
                    var kind = l.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin or TextMarkerStyle.UpperLatin or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman ? "number" : "bullet";
                    foreach (var item in l.ListItems) Blocks(item.Blocks, kind);
                }
                else if (block is Table t)
                    foreach (var cell in t.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells)) Blocks(cell.Blocks, list);
            }
        }
        void Read(Paragraph p, string list)
        {
            var current = new Para
            {
                List = list, Rtl = p.FlowDirection == FlowDirection.RightToLeft,
                Align = p.TextAlignment == TextAlignment.Center ? "center" : p.TextAlignment == TextAlignment.Right ? "end" : ""
            };
            void Inlines(InlineCollection inlines, bool underline, string? link)
            {
                foreach (var inline in inlines)
                {
                    bool u = underline || (inline.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true && inline is not Hyperlink);
                    if (inline is Run run)
                    {
                        if (run.Text.Length == 0) continue;
                        current.Pieces.Add(new Piece
                        {
                            T = run.Text, U = u, Link = link,
                            B = run.FontWeight.ToOpenTypeWeight() >= 600,
                            I = run.FontStyle != FontStyles.Normal,
                            Size = Local(run, TextElement.FontSizeProperty) is double size ? Math.Round(size * 72 / 96, 1) : 0,
                            Color = Local(run, TextElement.ForegroundProperty) is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : null
                        });
                    }
                    else if (inline is LineBreak)
                    {
                        result.Add(current);
                        current = new Para { Rtl = current.Rtl, Align = current.Align };
                    }
                    else if (inline is Span span)
                        Inlines(span.Inlines, u, span is Hyperlink h && SafeLink(h.NavigateUri?.OriginalString) ? h.NavigateUri!.OriginalString : link);
                }
            }
            Inlines(p.Inlines, false, null);
            result.Add(current);
        }
        Blocks(document.Blocks, "");
        while (result.Count > 0 && result[^1].Pieces.Count == 0 && result[^1].List.Length == 0) result.RemoveAt(result.Count - 1);
        return result;
    }

    // Only formatting the person set counts, not what the editor looks like by default.
    static object? Local(TextElement element, DependencyProperty property)
    {
        for (DependencyObject? e = element; e is Inline or Paragraph; e = ((TextElement)e).Parent)
        {
            var value = e.ReadLocalValue(property);
            if (value != DependencyProperty.UnsetValue) return value;
        }
        return null;
    }

    public static FlowDocument ToDocument(IReadOnlyList<Para> paragraphs)
    {
        var document = new FlowDocument { PagePadding = new Thickness(4) };
        List? list = null; string kind = "";
        foreach (var p in paragraphs)
        {
            var block = new Paragraph
            {
                Margin = new Thickness(0),
                FlowDirection = p.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                TextAlignment = p.Align == "center" ? TextAlignment.Center : p.Align == "end" ? TextAlignment.Right : TextAlignment.Left
            };
            foreach (var x in p.Pieces)
            {
                var run = new Run(x.T);
                if (x.B) run.FontWeight = FontWeights.Bold;
                if (x.I) run.FontStyle = FontStyles.Italic;
                if (x.U) run.TextDecorations = TextDecorations.Underline;
                if (x.Size is > 0 and < 200) run.FontSize = x.Size * 96 / 72;
                if (Hex(x.Color) is Color c) run.Foreground = new SolidColorBrush(c);
                if (SafeLink(x.Link)) block.Inlines.Add(new Hyperlink(run) { NavigateUri = new Uri(x.Link!) });
                else block.Inlines.Add(run);
            }
            if (p.List.Length == 0) { list = null; document.Blocks.Add(block); continue; }
            if (list == null || kind != p.List)
            {
                kind = p.List;
                list = new List { MarkerStyle = kind == "number" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0), FlowDirection = block.FlowDirection };
                document.Blocks.Add(list);
            }
            list.ListItems.Add(new ListItem(block));
        }
        if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
        return document;
    }

    static Color? Hex(string? value) => value is { Length: 7 } && value[0] == '#' && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)
        ? Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n) : null;

    // ---------- the clipboard ----------

    public static string Html(IReadOnlyList<Para> paragraphs)
    {
        var html = new StringBuilder();
        string open = "";
        void CloseList() { if (open.Length > 0) html.Append(open == "number" ? "</ol>" : "</ul>"); open = ""; }
        foreach (var p in paragraphs)
        {
            var style = "margin:0";
            if (p.Align == "center") style += ";text-align:center";
            else if (p.Align == "end") style += p.Rtl ? ";text-align:left" : ";text-align:right";
            var direction = p.Rtl ? " dir=\"rtl\"" : "";
            if (p.List != open) { CloseList(); if (p.List.Length > 0) { html.Append(p.List == "number" ? "<ol" : "<ul").Append(direction).Append('>'); open = p.List; } }
            var tag = p.List.Length > 0 ? "li" : "p";
            html.Append('<').Append(tag).Append(direction).Append(" style=\"").Append(style).Append("\">");
            foreach (var x in p.Pieces)
            {
                var text = WebUtility.HtmlEncode(x.T).Replace("  ", " &nbsp;");
                var css = "";
                if (x.Size is > 0 and < 200) css += $"font-size:{x.Size.ToString(CultureInfo.InvariantCulture)}pt;";
                if (Hex(x.Color) != null) css += $"color:{x.Color};";
                if (css.Length > 0) text = $"<span style=\"{css}\">{text}</span>";
                if (x.B) text = $"<b>{text}</b>";
                if (x.I) text = $"<i>{text}</i>";
                if (x.U) text = $"<u>{text}</u>";
                if (SafeLink(x.Link)) text = $"<a href=\"{WebUtility.HtmlEncode(x.Link)}\">{text}</a>";
                html.Append(text);
            }
            if (p.Pieces.All(x => x.T.Length == 0)) html.Append("<br>");
            html.Append("</").Append(tag).Append('>');
        }
        CloseList();
        return html.ToString();
    }

    /// <summary>Wraps HTML the way the Windows clipboard expects, with positions counted in UTF-8 bytes.</summary>
    public static string ClipboardHtml(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->", after = "<!--EndFragment--></body></html>";
        int start = string.Format(header, 0, 0, 0, 0).Length;
        int from = start + Encoding.UTF8.GetByteCount(before);
        int to = from + Encoding.UTF8.GetByteCount(fragment);
        return string.Format(header, start, to + Encoding.UTF8.GetByteCount(after), from, to) + before + fragment + after;
    }

    public static string Rtf(IReadOnlyList<Para> paragraphs)
    {
        var colors = paragraphs.SelectMany(p => p.Pieces).Select(x => x.Color).Where(c => Hex(c) != null).Distinct().ToList();
        var rtf = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Calibri;}}{\\colortbl;");
        foreach (var c in colors) { var v = Hex(c)!.Value; rtf.Append($"\\red{v.R}\\green{v.G}\\blue{v.B};"); }
        rtf.Append('}');
        static string Escape(string text)
        {
            var s = new StringBuilder();
            foreach (var c in text)
            {
                if (c is '\\' or '{' or '}') s.Append('\\').Append(c);
                else if (c == '\t') s.Append("\\tab ");
                else if (c > 127) s.Append("\\u").Append((short)c).Append('?');
                else s.Append(c);
            }
            return s.ToString();
        }
        int number = 0;
        for (int i = 0; i < paragraphs.Count; i++)
        {
            var p = paragraphs[i];
            number = p.List == "number" ? number + 1 : 0;
            rtf.Append("\\pard");
            if (p.Rtl) rtf.Append("\\rtlpar");
            rtf.Append(p.Align == "center" ? "\\qc" : (p.Align == "end") != p.Rtl ? "\\qr" : "\\ql").Append(' ');
            if (p.List == "bullet") rtf.Append("\\bullet\\tab ");
            if (p.List == "number") rtf.Append(number).Append(".\\tab ");
            foreach (var x in p.Pieces)
            {
                rtf.Append('{');
                int start = rtf.Length;
                if (x.B) rtf.Append("\\b");
                if (x.I) rtf.Append("\\i");
                if (x.U) rtf.Append("\\ul");
                if (x.Size is > 0 and < 200) rtf.Append("\\fs").Append((int)Math.Round(x.Size * 2));
                if (Hex(x.Color) != null) rtf.Append("\\cf").Append(colors.IndexOf(x.Color) + 1);
                if (p.Rtl) rtf.Append("\\rtlch");
                // The space only ends a control word. With none before it, it would become part of the text.
                if (rtf.Length > start) rtf.Append(' ');
                if (SafeLink(x.Link) && !x.Link!.Contains('"'))
                    rtf.Append("{\\field{\\*\\fldinst{HYPERLINK \"").Append(Escape(x.Link)).Append("\"}}{\\fldrslt{").Append(Escape(x.T)).Append("}}}");
                else rtf.Append(Escape(x.T));
                rtf.Append('}');
            }
            if (i < paragraphs.Count - 1) rtf.Append("\\par\n");
        }
        return rtf.Append('}').ToString();
    }
}
