using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MHCommander;

/// <summary>What the F3 viewer shows as the formatted view (D) of a file that is neither text nor a picture.</summary>
internal sealed class PreviewResult
{
    /// <summary>The document as RTF for the rich text box, or null when the preview is a picture.</summary>
    public string? Rtf { get; init; }
    /// <summary>A picture instead of a document - a font sample.</summary>
    public Bitmap? Image { get; init; }
    /// <summary>The RTF is a real document with its own colours: shown black on white like paper, not in the theme.</summary>
    public bool Paper { get; init; }
    /// <summary>Monospaced, not wrapped - JSON and XML.</summary>
    public bool Mono { get; init; }
    /// <summary>What kind of file it is, for the info line: "Word document", "Certificate" ...</summary>
    public string Kind { get; init; } = string.Empty;
    /// <summary>A few words about the content for the info line, or empty.</summary>
    public string Summary { get; init; } = string.Empty;
}

/// <summary>
/// The formatted views of the F3 viewer. Office documents (DOCX, ODT, PPTX, ODP) and EPUB
/// are ZIP files with XML inside - their text is read out with its headings, lists and
/// tables, without pictures and page layout. RTF is shown as it is. JSON and XML are
/// indented. Programs, certificates and fonts are in <see cref="FileFacts"/>. Nothing
/// here needs an installed program.
/// </summary>
internal static class Previews
{
    /// <summary>
    /// The most of a file each kind is worth reading whole - beyond it the file is shown as
    /// text or hex. JSON, XML and RTF go into a rich text box, which gets slow; a font or a
    /// certificate that big is not one. Programs and the ZIP-based documents have no limit:
    /// only their header or the few parts needed are read.
    /// </summary>
    private static long MaxBytes(Func<string, PreviewResult> builder) =>
        builder == Json || builder == Xml ? 8L * 1024 * 1024
        : builder == Rtf ? 16L * 1024 * 1024
        : builder == FileFacts.Font ? 64L * 1024 * 1024
        : builder == FileFacts.Certificate ? 1L * 1024 * 1024
        : long.MaxValue;

    private static readonly Dictionary<string, Func<string, PreviewResult>> Builders = new(StringComparer.OrdinalIgnoreCase)
    {
        [".docx"] = Docx, [".docm"] = Docx, [".dotx"] = Docx,
        [".odt"] = Odt, [".ott"] = Odt,
        [".pptx"] = Pptx, [".ppsx"] = Pptx, [".pptm"] = Pptx,
        [".odp"] = Odp,
        [".epub"] = Epub,
        [".rtf"] = Rtf,
        [".json"] = Json,
        [".xml"] = Xml, [".xaml"] = Xml, [".config"] = Xml, [".csproj"] = Xml, [".manifest"] = Xml, [".svg"] = Xml, [".resx"] = Xml,
        [".exe"] = FileFacts.Program, [".dll"] = FileFacts.Program, [".sys"] = FileFacts.Program, [".ocx"] = FileFacts.Program,
        [".scr"] = FileFacts.Program, [".cpl"] = FileFacts.Program, [".efi"] = FileFacts.Program,
        [".cer"] = FileFacts.Certificate, [".crt"] = FileFacts.Certificate, [".der"] = FileFacts.Certificate, [".pem"] = FileFacts.Certificate,
        [".ttf"] = FileFacts.Font, [".otf"] = FileFacts.Font, [".ttc"] = FileFacts.Font
    };

    public static bool Handles(string path) => Builders.ContainsKey(Path.GetExtension(path));

    /// <summary>Builds the view; throws when the file is not what its name says - the viewer then shows its bytes.</summary>
    public static PreviewResult Build(string path, long length)
    {
        var builder = Builders[Path.GetExtension(path)];
        if (length > MaxBytes(builder))
            throw new InvalidDataException($"too big to be formatted ({Format.Bytes(length)})");
        return builder(path);
    }

    /// <summary>
    /// Opens a ZIP-based document - after checking it is one. ZipArchive looks for the
    /// end-of-archive record by scanning back from the end, and in a file that has none it
    /// scans the whole file: minutes for a few GB. The record is always in the last 64 kB,
    /// so that is all that is looked at here.
    /// </summary>
    private static ZipArchive OpenZip(string path)
    {
        var stream = new FileStream(LongPath.Prefix(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            var head = new byte[4];
            if (stream.Length < 22 || stream.Read(head, 0, 4) != 4 || head[0] != 0x50 || head[1] != 0x4B || head[2] != 3 || head[3] != 4)
                throw new InvalidDataException("not a ZIP-based document");
            var tailLength = (int)Math.Min(stream.Length, 65535 + 22);
            var tail = new byte[tailLength];
            stream.Position = stream.Length - tailLength;
            var read = 0;
            while (read < tailLength)
            {
                var got = stream.Read(tail, read, tailLength - read);
                if (got <= 0) break;
                read += got;
            }
            var found = false;
            for (var i = read - 22; i >= 0 && !found; i--)
                found = tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 5 && tail[i + 3] == 6;
            if (!found) throw new InvalidDataException("a damaged ZIP - the end of the archive is missing");
            stream.Position = 0;
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static XDocument ReadXml(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException(name + " is missing - not a document of this kind");
        using var stream = Bounded(entry);
        return XDocument.Load(stream);
    }

    /// <summary>What one part of a document may unpack to. Real ones are far below it.</summary>
    private const long MaxPart = 64L * 1024 * 1024;

    /// <summary>
    /// A part of a ZIP-based document, refused past <see cref="MaxPart"/>. A crafted file of
    /// a megabyte can unpack to gigabytes; read whole, it took all the memory there was.
    /// The length in the header can lie, so the stream counts as well.
    /// </summary>
    private static Stream Bounded(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxPart) throw new InvalidDataException("the document is too large to preview");
        return new LimitedStream(entry.Open(), MaxPart);
    }

    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private long _left;

        public LimitedStream(Stream inner, long limit) { _inner = inner; _left = limit; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            _left -= read;
            if (_left < 0) throw new InvalidDataException("the document is too large to preview");
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }

    // ---- Word -------------------------------------------------------------------------

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static PreviewResult Docx(string path)
    {
        using var zip = OpenZip(path);
        var doc = ReadXml(zip, "word/document.xml");
        var headings = DocxHeadingStyles(zip);
        var rtf = new RtfWriter();
        var body = doc.Root?.Element(W + "body") ?? throw new InvalidDataException("the document has no body");
        DocxBlocks(body, rtf, headings);
        return new PreviewResult { Rtf = rtf.ToString(), Kind = "Word document", Summary = rtf.Stats };
    }

    /// <summary>Style id to heading level. The ids are localised ("Nadpis1"), the names are not ("heading 1").</summary>
    private static Dictionary<string, int> DocxHeadingStyles(ZipArchive zip)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (zip.GetEntry("word/styles.xml") == null) return map;
        foreach (var style in ReadXml(zip, "word/styles.xml").Descendants(W + "style"))
        {
            var id = (string?)style.Attribute(W + "styleId");
            var name = ((string?)style.Element(W + "name")?.Attribute(W + "val") ?? string.Empty).ToLowerInvariant();
            if (id == null) continue;
            if (name == "title") map[id] = 1;
            else if (name.StartsWith("heading ", StringComparison.Ordinal) && int.TryParse(name.Substring(8), out var level)) map[id] = level;
            else if ((string?)style.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val") is { } outline
                     && int.TryParse(outline, out var lvl) && lvl < 9) map[id] = lvl + 1;
        }
        return map;
    }

    private static void DocxBlocks(XElement parent, RtfWriter rtf, Dictionary<string, int> headings)
    {
        foreach (var block in parent.Elements())
        {
            if (block.Name == W + "p") DocxParagraph(block, rtf, headings);
            else if (block.Name == W + "tbl")
            {
                foreach (var row in block.Elements(W + "tr"))
                    rtf.TableRow(row.Elements(W + "tc").Select(c => string.Join(" ", c.Descendants(W + "p").Select(p => PlainRuns(DocxRuns(p))))));
                rtf.Gap();
            }
            else if (block.Name == W + "sdt") DocxBlocks(block.Element(W + "sdtContent") ?? block, rtf, headings);
        }
    }

    private static void DocxParagraph(XElement p, RtfWriter rtf, Dictionary<string, int> headings)
    {
        var runs = DocxRuns(p).ToList();
        var props = p.Element(W + "pPr");
        var style = (string?)props?.Element(W + "pStyle")?.Attribute(W + "val");
        if (style != null && headings.TryGetValue(style, out var level)) { rtf.Heading(level, PlainRuns(runs)); return; }
        var numbering = props?.Element(W + "numPr");
        if (numbering != null)
        {
            int.TryParse((string?)numbering.Element(W + "ilvl")?.Attribute(W + "val"), out var depth);
            rtf.Bullet(depth, runs);
            return;
        }
        rtf.Paragraph(runs);
    }

    /// <summary>The text of a paragraph in pieces with their bold and italic; text boxes and deleted text are left out.</summary>
    private static IEnumerable<RtfWriter.Run> DocxRuns(XElement p)
    {
        foreach (var node in p.Descendants())
        {
            if (node.Ancestors().Any(a => a.Name == W + "txbxContent" || a.Name == W + "del")) continue;
            var run = node.Parent?.Name == W + "r" ? node.Parent.Element(W + "rPr") : null;
            if (node.Name == W + "t") yield return new RtfWriter.Run(node.Value, On(run, "b"), On(run, "i"));
            else if (node.Name == W + "tab") { if (node.Parent?.Name == W + "r") yield return new RtfWriter.Run("\t"); }
            else if (node.Name == W + "br" || node.Name == W + "cr") yield return new RtfWriter.Run("\n");
            else if (node.Name == W + "noBreakHyphen") yield return new RtfWriter.Run("-");
        }
    }

    private static bool On(XElement? runProps, string flag)
    {
        var e = runProps?.Element(W + flag);
        if (e == null) return false;
        var val = (string?)e.Attribute(W + "val");
        return val is null or "1" or "true" or "on";
    }

    private static string PlainRuns(IEnumerable<RtfWriter.Run> runs) => string.Concat(runs.Select(r => r.Text)).Replace('\n', ' ');

    // ---- OpenDocument -------------------------------------------------------------------

    private static readonly XNamespace OText = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace OTable = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace OOffice = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace ODraw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace OPresentation = "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0";

    private static PreviewResult Odt(string path)
    {
        using var zip = OpenZip(path);
        var text = ReadXml(zip, "content.xml").Root?.Element(OOffice + "body")?.Element(OOffice + "text")
                   ?? throw new InvalidDataException("not an OpenDocument text");
        var rtf = new RtfWriter();
        OdfBlocks(text, rtf, -1);
        return new PreviewResult { Rtf = rtf.ToString(), Kind = "OpenDocument text", Summary = rtf.Stats };
    }

    private static void OdfBlocks(XElement parent, RtfWriter rtf, int listDepth)
    {
        foreach (var block in parent.Elements())
        {
            if (block.Name == OText + "h")
            {
                int.TryParse((string?)block.Attribute(OText + "outline-level"), out var level);
                rtf.Heading(Math.Max(1, level), OdfInline(block));
            }
            else if (block.Name == OText + "p")
            {
                if (listDepth >= 0) rtf.Bullet(listDepth, new[] { new RtfWriter.Run(OdfInline(block)) });
                else rtf.Paragraph(OdfInline(block));
            }
            else if (block.Name == OText + "list")
            {
                foreach (var item in block.Elements())
                    OdfBlocks(item, rtf, listDepth + 1);
            }
            else if (block.Name == OTable + "table")
            {
                foreach (var row in block.Descendants(OTable + "table-row"))
                    rtf.TableRow(row.Elements(OTable + "table-cell").Select(c => string.Join(" ", c.Elements(OText + "p").Select(OdfInline))));
                rtf.Gap();
            }
            else if (block.Name == OText + "section" || block.Name == OText + "list-item" || block.Name == OText + "list-header")
                OdfBlocks(block, rtf, listDepth);
        }
    }

    /// <summary>The text of an ODF paragraph: spans and links inside, notes and frames left out.</summary>
    private static string OdfInline(XElement e)
    {
        var sb = new StringBuilder();
        foreach (var node in e.Nodes())
        {
            if (node is XText t) sb.Append(t.Value);
            else if (node is XElement x)
            {
                if (x.Name == OText + "s") sb.Append(' ', int.TryParse((string?)x.Attribute(OText + "c"), out var c) ? c : 1);
                else if (x.Name == OText + "tab") sb.Append('\t');
                else if (x.Name == OText + "line-break") sb.Append('\n');
                else if (x.Name == OText + "note" || x.Name.Namespace == ODraw) { }
                else sb.Append(OdfInline(x));
            }
        }
        return sb.ToString();
    }

    private static PreviewResult Odp(string path)
    {
        using var zip = OpenZip(path);
        var pres = ReadXml(zip, "content.xml").Root?.Element(OOffice + "body")?.Element(OOffice + "presentation")
                   ?? throw new InvalidDataException("not an OpenDocument presentation");
        var rtf = new RtfWriter();
        var n = 0;
        foreach (var page in pres.Elements(ODraw + "page"))
        {
            rtf.Heading(2, "Slide " + (++n).ToString(CultureInfo.CurrentCulture));
            foreach (var p in page.Descendants(OText + "p"))
            {
                if (p.Ancestors(OPresentation + "notes").Any()) continue;
                var text = OdfInline(p);
                if (text.Trim().Length > 0) rtf.Paragraph(text);
            }
        }
        return new PreviewResult { Rtf = rtf.ToString(), Kind = "OpenDocument presentation", Summary = $"{n} slides" };
    }

    // ---- PowerPoint ---------------------------------------------------------------------

    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static PreviewResult Pptx(string path)
    {
        using var zip = OpenZip(path);
        var slides = zip.Entries
            .Select(e => (entry: e, m: Regex.Match(e.FullName, @"^ppt/slides/slide(\d+)\.xml$")))
            .Where(x => x.m.Success)
            .OrderBy(x => int.Parse(x.m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Select(x => x.entry)
            .ToList();
        if (slides.Count == 0) throw new InvalidDataException("no slides - not a PowerPoint presentation");
        var rtf = new RtfWriter();
        var n = 0;
        foreach (var slide in slides)
        {
            rtf.Heading(2, "Slide " + (++n).ToString(CultureInfo.CurrentCulture));
            XDocument xml;
            using (var stream = Bounded(slide)) xml = XDocument.Load(stream);
            foreach (var p in xml.Descendants(A + "p"))
            {
                var runs = p.Descendants().Where(d => d.Name == A + "t" || d.Name == A + "br")
                    .Select(d => d.Name == A + "br" ? "\n" : d.Value);
                var text = string.Concat(runs);
                if (text.Trim().Length > 0) rtf.Paragraph(text);
            }
        }
        return new PreviewResult { Rtf = rtf.ToString(), Kind = "PowerPoint presentation", Summary = $"{n} slides" };
    }

    // ---- EPUB ---------------------------------------------------------------------------

    private static readonly XNamespace Container = "urn:oasis:names:tc:opendocument:xmlns:container";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    /// <summary>
    /// The book in reading order: container.xml names the package, its spine orders the
    /// chapters. The chapters are XHTML, often with entities an XML parser refuses, so
    /// they are taken apart with a forgiving tag scan instead.
    /// </summary>
    private static PreviewResult Epub(string path)
    {
        using var zip = OpenZip(path);
        var opfPath = (string?)ReadXml(zip, "META-INF/container.xml").Descendants(Container + "rootfile").FirstOrDefault()?.Attribute("full-path")
                      ?? throw new InvalidDataException("the book names no package");
        var opf = ReadXml(zip, opfPath);
        var folder = opfPath.Substring(0, opfPath.LastIndexOf('/') + 1);   // empty when the package is at the top
        var manifest = opf.Descendants(Opf + "item")
            .Where(i => i.Attribute("id") != null && i.Attribute("href") != null)
            .GroupBy(i => (string)i.Attribute("id")!)
            .ToDictionary(g => g.Key, g => (string)g.First().Attribute("href")!);

        var rtf = new RtfWriter();
        var title = opf.Descendants(Dc + "title").FirstOrDefault()?.Value;
        var author = opf.Descendants(Dc + "creator").FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(title)) rtf.Heading(1, title!.Trim());
        if (!string.IsNullOrWhiteSpace(author)) rtf.Paragraph(new[] { new RtfWriter.Run(author!.Trim(), Italic: true) });

        var chapters = 0;
        foreach (var itemref in opf.Descendants(Opf + "itemref"))
        {
            var id = (string?)itemref.Attribute("idref");
            if (id == null || !manifest.TryGetValue(id, out var href)) continue;
            var entry = zip.GetEntry(folder + Uri.UnescapeDataString(href.Split('#')[0]));
            if (entry == null) continue;
            string html;
            using (var reader = new StreamReader(Bounded(entry), Encoding.UTF8)) html = reader.ReadToEnd();
            Html(html, rtf);
            chapters++;
        }
        return new PreviewResult { Rtf = rtf.ToString(), Kind = "EPUB book", Summary = $"{chapters} chapters" };
    }

    private static readonly Regex HtmlNoise = new(@"<(head|script|style)\b.*?</\1\s*>|<!--.*?-->|<\?.*?\?>|<!DOCTYPE[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(5));   // an unclosed <script repeated many times is quadratic
    private static readonly Regex HtmlTag = new(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Headings, paragraphs and list items out of HTML; everything else is just text.</summary>
    private static void Html(string html, RtfWriter rtf)
    {
        html = HtmlNoise.Replace(html, " ");
        var text = new StringBuilder();
        var heading = 0;
        var bullet = false;

        void Flush()
        {
            // a table row ends on the bar after its last cell
            var s = Spaces.Replace(WebUtility.HtmlDecode(text.ToString()), " ").Trim().TrimEnd('|').Trim();
            text.Clear();
            if (s.Length == 0) return;
            if (heading > 0) rtf.Heading(heading, s);
            else if (bullet) rtf.Bullet(0, new[] { new RtfWriter.Run(s) });
            else rtf.Paragraph(s);
        }

        var at = 0;
        foreach (Match m in HtmlTag.Matches(html))
        {
            text.Append(html, at, m.Index - at);
            at = m.Index + m.Length;
            var closing = m.Groups[1].Value == "/";
            var tag = m.Groups[2].Value.ToLowerInvariant();
            if (tag.Length == 2 && tag[0] == 'h' && tag[1] >= '1' && tag[1] <= '6')
            {
                Flush();
                heading = closing ? 0 : tag[1] - '0';
            }
            else if (tag is "p" or "div" or "br" or "tr" or "blockquote" or "section" or "li" or "dt" or "dd" or "pre")
            {
                Flush();
                if (tag == "li") bullet = !closing;
            }
            else if (tag is "td" or "th" && closing) text.Append(" | ");
        }
        text.Append(html, at, html.Length - at);
        Flush();
    }

    // ---- RTF, JSON, XML -------------------------------------------------------------------

    private static PreviewResult Rtf(string path)
    {
        var bytes = File.ReadAllBytes(LongPath.Prefix(path));
        if (bytes.Length < 5 || Encoding.ASCII.GetString(bytes, 0, 5) != @"{\rtf") throw new InvalidDataException("not an RTF document");
        // RTF is 7-bit with escapes; anything above that is in the code page the file declares
        var text = Encoding.Default.GetString(bytes);
        // An embedded or linked object would be loaded by the rich edit control - the way
        // in for the WordPad OLE holes. Such a file is shown as plain text instead.
        if (text.IndexOf(@"\object", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf(@"\objdata", StringComparison.OrdinalIgnoreCase) >= 0)
            throw new InvalidDataException("the document has embedded objects - shown as text");
        return new PreviewResult { Rtf = text, Paper = true, Kind = "RTF document" };
    }

    private static PreviewResult Json(string path)
    {
        var text = File.ReadAllText(LongPath.Prefix(path));
        var pretty = IndentJson(text, out var valid);
        if (!valid) throw new InvalidDataException("not valid JSON");
        var rtf = new RtfWriter();
        rtf.Mono(pretty);
        return new PreviewResult { Rtf = rtf.ToString(), Mono = true, Kind = "JSON", Summary = "indented" };
    }

    /// <summary>Re-indents JSON by its brackets, leaving strings alone. Checks the brackets pair up.</summary>
    internal static string IndentJson(string text, out bool valid)
    {
        var sb = new StringBuilder(text.Length + text.Length / 4);
        var depth = 0;
        var inString = false;
        var stack = new Stack<char>();
        valid = true;

        void NewLine() { sb.Append('\n').Append(' ', depth * 2); }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < text.Length) sb.Append(text[++i]);
                else if (c == '"') inString = false;
                continue;
            }
            switch (c)
            {
                case '"': inString = true; sb.Append(c); break;
                case '{' or '[':
                    stack.Push(c);
                    sb.Append(c);
                    // an empty pair stays on one line
                    var j = i + 1;
                    while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                    if (j < text.Length && text[j] == (c == '{' ? '}' : ']')) { sb.Append(text[j]); stack.Pop(); i = j; break; }
                    depth++;
                    NewLine();
                    break;
                case '}' or ']':
                    if (stack.Count == 0 || stack.Pop() != (c == '}' ? '{' : '[')) valid = false;
                    depth = Math.Max(0, depth - 1);
                    NewLine();
                    sb.Append(c);
                    break;
                case ',': sb.Append(c); NewLine(); break;
                case ':': sb.Append(": "); break;
                default:
                    if (!char.IsWhiteSpace(c)) sb.Append(c);
                    break;
            }
        }
        if (inString || stack.Count > 0) valid = false;
        var first = text.TrimStart();
        if (first.Length == 0 || (first[0] != '{' && first[0] != '[')) valid = false;
        return sb.ToString();
    }

    private static PreviewResult Xml(string path)
    {
        XDocument doc;
        using (var stream = new FileStream(LongPath.Prefix(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            doc = XDocument.Load(stream);
        var text = (doc.Declaration != null ? doc.Declaration + "\n" : string.Empty) + doc.ToString();
        var rtf = new RtfWriter();
        rtf.Mono(text);
        return new PreviewResult { Rtf = rtf.ToString(), Mono = true, Kind = "XML", Summary = "indented" };
    }
}

/// <summary>
/// Writes the little RTF the formatted views need: headings, paragraphs with bold and
/// italic, bullets, table rows, label - value pairs and monospaced blocks. No colours -
/// the viewer paints the text in the theme.
/// </summary>
internal sealed class RtfWriter
{
    public readonly record struct Run(string Text, bool Bold = false, bool Italic = false);

    private readonly StringBuilder _sb = new();
    private int _paragraphs;
    private int _headings;

    public RtfWriter()
    {
        _sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Segoe UI;}{\f1\fmodern Consolas;}}\viewkind4\uc1 ");
    }

    public string Stats => _headings > 0
        ? $"{_paragraphs.ToString("N0", CultureInfo.CurrentCulture)} paragraphs, {_headings.ToString("N0", CultureInfo.CurrentCulture)} headings"
        : $"{_paragraphs.ToString("N0", CultureInfo.CurrentCulture)} paragraphs";

    public void Heading(int level, string text)
    {
        if (text.Trim().Length == 0) return;
        var size = level switch { 1 => 36, 2 => 30, 3 => 26, _ => 23 };
        _sb.Append(@"\pard\sb240\sa120\f0\b\fs").Append(size).Append(' ');
        Escape(text.Replace('\n', ' '));
        _sb.Append(@"\b0\par").Append('\n');
        _headings++;
    }

    public void Paragraph(string text) => Paragraph(new[] { new Run(text) });

    public void Paragraph(IEnumerable<Run> runs)
    {
        _sb.Append(@"\pard\sa120\f0\fs20 ");
        Runs(runs);
        _sb.Append(@"\par").Append('\n');
        _paragraphs++;
    }

    public void Bullet(int depth, IEnumerable<Run> runs)
    {
        var indent = 360 * (Math.Max(0, Math.Min(depth, 8)) + 1);
        _sb.Append(@"\pard\sa60\li").Append(indent).Append(@"\fi-240\f0\fs20 ");
        Escape(depth % 2 == 0 ? "•\t" : "–\t");
        Runs(runs);
        _sb.Append(@"\par").Append('\n');
        _paragraphs++;
    }

    /// <summary>A table row as one line, cells divided by a bar - readable without a grid.</summary>
    public void TableRow(IEnumerable<string> cells)
    {
        _sb.Append(@"\pard\sa40\li240\f0\fs20 ");
        Escape(string.Join("  |  ", cells.Select(c => c.Trim())));
        _sb.Append(@"\par").Append('\n');
    }

    public void Field(string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        _sb.Append(@"\pard\sa60\li2400\fi-2400\tx2400\f0\fs20\b ");
        Escape(label);
        _sb.Append(@"\b0\tab ");
        Escape(value!.Trim());
        _sb.Append(@"\par").Append('\n');
    }

    public void Gap() => _sb.Append(@"\pard\sa60\fs12\par").Append('\n');

    public void Mono(string text)
    {
        _sb.Append(@"\pard\f1\fs19 ");
        Escape(text.Replace("\r\n", "\n"));
        _sb.Append(@"\par").Append('\n');
    }

    private void Runs(IEnumerable<Run> runs)
    {
        foreach (var r in runs)
        {
            if (r.Bold) _sb.Append(@"\b ");
            if (r.Italic) _sb.Append(@"\i ");
            Escape(r.Text);
            if (r.Italic) _sb.Append(@"\i0 ");
            if (r.Bold) _sb.Append(@"\b0 ");
        }
    }

    /// <summary>Braces and backslashes escaped, line ends and tabs as control words, anything past ASCII as \u.</summary>
    private void Escape(string text)
    {
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': _sb.Append(@"\\"); break;
                case '{': _sb.Append(@"\{"); break;
                case '}': _sb.Append(@"\}"); break;
                case '\n': _sb.Append(@"\line "); break;
                case '\t': _sb.Append(@"\tab "); break;
                case '\r': break;
                default:
                    if (c < 0x20) break;
                    if (c < 0x80) _sb.Append(c);
                    else _sb.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
                    break;
            }
        }
    }

    public override string ToString() => _sb + "}";
}
