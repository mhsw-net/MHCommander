using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace MHCommander;

/// <summary>
/// Formatted views of the F3 viewer for files whose content is not text to read: what a
/// program says about itself (version resource, PE header, signature), what a certificate
/// says, and how a font looks.
/// </summary>
internal static class FileFacts
{
    // ---- programs and libraries ----------------------------------------------------------

    public static PreviewResult Program(string path)
    {
        var pe = ReadPeHeader(path) ?? throw new InvalidDataException("not a Windows program (no PE header)");
        var rtf = new RtfWriter();
        var v = FileVersionInfo.GetVersionInfo(LongPath.Prefix(path));
        var title = FirstText(v.FileDescription, v.ProductName, Path.GetFileName(path));
        rtf.Heading(1, title);

        rtf.Field("Product", v.ProductName);
        rtf.Field("Company", v.CompanyName);
        rtf.Field("File version", v.FileVersion);
        rtf.Field("Product version", v.ProductVersion);
        rtf.Field("Copyright", v.LegalCopyright);
        rtf.Field("Original name", v.OriginalFilename);
        rtf.Field("Internal name", v.InternalName);
        rtf.Field("Comments", v.Comments);
        rtf.Field("Language", v.Language);

        rtf.Heading(3, "Build");
        rtf.Field("Type", pe.Kind);
        rtf.Field("Platform", pe.Machine);
        rtf.Field("Subsystem", pe.Subsystem);
        rtf.Field(".NET", pe.Managed ? "yes - a .NET assembly" : "no - native code");
        rtf.Field("Linked", pe.Linked);

        rtf.Heading(3, "Signature");
        try
        {
            using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(LongPath.Prefix(path)));
            rtf.Field("Signed by", signer.GetNameInfo(X509NameType.SimpleName, false));
            rtf.Field("Issued by", signer.GetNameInfo(X509NameType.SimpleName, true));
            rtf.Field("Certificate valid", Validity(signer));
            rtf.Field("Note", "The signature is shown as the file carries it; it is not checked against the file here.");
        }
        catch (CryptographicException)
        {
            rtf.Paragraph("No signature embedded in the file. Windows system files are often signed in a catalog instead.");
        }

        return new PreviewResult { Rtf = rtf.ToString(), Kind = pe.Kind, Summary = $"{pe.Machine}{(pe.Managed ? ", .NET" : string.Empty)}" };
    }

    private sealed class PeInfo
    {
        public string Kind = string.Empty;
        public string Machine = string.Empty;
        public string Subsystem = string.Empty;
        public string Linked = string.Empty;
        public bool Managed;
    }

    /// <summary>The few things of the PE header worth knowing: 32 or 64 bit, which CPU, GUI or console, .NET or not.</summary>
    private static PeInfo? ReadPeHeader(string path)
    {
        using var stream = new FileStream(LongPath.Prefix(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new BinaryReader(stream);
        if (stream.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return null;                 // MZ
        stream.Position = 0x3C;
        var peAt = r.ReadInt32();
        if (peAt <= 0 || peAt > stream.Length - 24) return null;
        stream.Position = peAt;
        if (r.ReadUInt32() != 0x00004550) return null;                                    // PE\0\0
        var machine = r.ReadUInt16();
        r.ReadUInt16();                                                                    // sections
        var stamp = r.ReadUInt32();
        r.ReadUInt32(); r.ReadUInt32();
        r.ReadUInt16();                                                                    // optional header size
        var characteristics = r.ReadUInt16();
        var optionalAt = stream.Position;
        var magic = r.ReadUInt16();
        var pe64 = magic == 0x20B;

        stream.Position = optionalAt + 68;
        var subsystem = r.ReadUInt16();
        // the CLR header is data directory 14; the directories start at 96 (PE32) or 112 (PE32+)
        stream.Position = optionalAt + (pe64 ? 112 : 96) + 14 * 8;
        var clr = stream.Position + 8 <= stream.Length ? r.ReadUInt32() : 0;

        var info = new PeInfo
        {
            Managed = clr != 0,
            Kind = (characteristics & 0x2000) != 0 ? "Library (DLL)" : subsystem == 1 ? "Driver" : "Program",
            Machine = machine switch
            {
                0x014C => "x86 (32 bit)",
                0x8664 => "x64 (64 bit)",
                0xAA64 => "ARM64",
                0x01C4 => "ARM (32 bit)",
                0x0200 => "Itanium",
                _ => "0x" + machine.ToString("X4", CultureInfo.InvariantCulture)
            },
            Subsystem = subsystem switch
            {
                1 => "native (driver)",
                2 => "Windows GUI",
                3 => "console",
                10 or 11 or 12 => "EFI",
                _ => subsystem.ToString(CultureInfo.InvariantCulture)
            }
        };
        if (info.Managed && machine == 0x014C) info.Machine = "Any CPU or x86";
        // a reproducible build stores a hash here, not a time
        var linked = DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime;
        info.Linked = linked.Year is >= 1995 and <= 2100 && linked <= DateTime.Now.AddDays(1)
            ? linked.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture)
            : "no date (reproducible build)";
        return info;
    }

    private static string FirstText(params string?[] values) =>
        values.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim() ?? string.Empty;

    // ---- certificates --------------------------------------------------------------------

    private static readonly Regex PemBlock = new(@"-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>One certificate in DER or PEM, or a PEM file with a whole chain - each of them.</summary>
    public static PreviewResult Certificate(string path)
    {
        var bytes = File.ReadAllBytes(LongPath.Prefix(path));
        var blobs = new List<byte[]>();
        var text = Encoding.ASCII.GetString(bytes);
        foreach (Match m in PemBlock.Matches(text))
            blobs.Add(Convert.FromBase64String(Regex.Replace(m.Groups[1].Value, @"\s+", string.Empty)));
        if (blobs.Count == 0) blobs.Add(bytes);

        var rtf = new RtfWriter();
        var shown = 0;
        foreach (var blob in blobs)
        {
            X509Certificate2 cert;
            try { cert = new X509Certificate2(blob); }
            catch (CryptographicException) when (blobs.Count > 1) { continue; }
            using (cert)
            {
                if (shown++ > 0) rtf.Gap();
                Describe(cert, rtf);
            }
        }
        if (shown == 0) throw new InvalidDataException("no certificate in the file");
        return new PreviewResult
        {
            Rtf = rtf.ToString(),
            Kind = "Certificate",
            Summary = shown > 1 ? $"{shown} certificates" : string.Empty
        };
    }

    private static void Describe(X509Certificate2 cert, RtfWriter rtf)
    {
        rtf.Heading(1, FirstText(cert.GetNameInfo(X509NameType.SimpleName, false), cert.Subject));
        rtf.Field("Status", Validity(cert));
        rtf.Field("Subject", cert.Subject);
        rtf.Field("Issuer", cert.Subject == cert.Issuer ? cert.Issuer + "  (self-signed)" : cert.Issuer);
        rtf.Field("Valid from", cert.NotBefore.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture));
        rtf.Field("Valid to", cert.NotAfter.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture));
        rtf.Field("Serial number", cert.SerialNumber);
        rtf.Field("Signature", cert.SignatureAlgorithm.FriendlyName);
        rtf.Field("Public key", KeyText(cert));

        foreach (var ext in cert.Extensions)
        {
            switch (ext)
            {
                case X509BasicConstraintsExtension basic:
                    rtf.Field("Authority", basic.CertificateAuthority ? "certificate authority (CA)" : "end entity, not a CA");
                    break;
                case X509KeyUsageExtension usage:
                    rtf.Field("Key usage", usage.KeyUsages.ToString());
                    break;
                case X509EnhancedKeyUsageExtension eku:
                    rtf.Field("Purposes", string.Join(", ", eku.EnhancedKeyUsages.Cast<Oid>().Select(o => o.FriendlyName ?? o.Value)));
                    break;
                default:
                    if (ext.Oid?.Value == "2.5.29.17")   // subject alternative names - the domains a server certificate is for
                        rtf.Field("Alternative names", ext.Format(false));
                    break;
            }
        }

        rtf.Field("SHA-1 thumbprint", Spaced(cert.Thumbprint));
        using var sha = SHA256.Create();
        rtf.Field("SHA-256", Spaced(BitConverter.ToString(sha.ComputeHash(cert.RawData)).Replace("-", string.Empty)));
    }

    private static string KeyText(X509Certificate2 cert)
    {
        var name = cert.PublicKey.Oid.FriendlyName ?? cert.PublicKey.Oid.Value;
        try
        {
            using var rsa = cert.GetRSAPublicKey();
            if (rsa != null) return $"{name}, {rsa.KeySize} bit";
            using var ec = cert.GetECDsaPublicKey();
            if (ec != null) return $"{name}, {ec.KeySize} bit";
        }
        catch (CryptographicException) { }
        return name;
    }

    /// <summary>Valid, expired or not yet valid - with how long, which is what one opens a certificate for.</summary>
    private static string Validity(X509Certificate2 cert)
    {
        var now = DateTime.Now;
        if (now < cert.NotBefore) return "not valid yet - from " + cert.NotBefore.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture);
        if (now > cert.NotAfter)
            return $"EXPIRED {cert.NotAfter.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture)} ({(now - cert.NotAfter).Days.ToString("N0", CultureInfo.CurrentCulture)} days ago)";
        return $"valid until {cert.NotAfter.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture)} ({(cert.NotAfter - now).Days.ToString("N0", CultureInfo.CurrentCulture)} days left)";
    }

    private static string Spaced(string hex)
    {
        var sb = new StringBuilder(hex.Length * 3 / 2);
        for (var i = 0; i < hex.Length; i += 2)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(hex, i, Math.Min(2, hex.Length - i));
        }
        return sb.ToString();
    }

    // ---- fonts ---------------------------------------------------------------------------

    private const string PangramCs = "Příliš žluťoučký kůň úpěl ďábelské ódy";
    private const string PangramEn = "The quick brown fox jumps over the lazy dog";

    /// <summary>
    /// A sample sheet: the alphabet and digits, then a Czech and an English pangram in
    /// growing sizes. The font is loaded from memory, so the file is not held open.
    /// GDI+ draws TrueType outlines only - an OpenType font with PostScript (CFF) outlines
    /// is refused, and the viewer says so.
    /// </summary>
    public static PreviewResult Font(string path)
    {
        var data = File.ReadAllBytes(LongPath.Prefix(path));
        var memory = Marshal.AllocCoTaskMem(data.Length);
        try
        {
            Marshal.Copy(data, 0, memory, data.Length);
            using var fonts = new PrivateFontCollection();
            fonts.AddMemoryFont(memory, data.Length);
            if (fonts.Families.Length == 0)
                throw new InvalidDataException("Windows' GDI+ cannot draw this font - an OpenType font with PostScript outlines?");
            var family = fonts.Families[0];
            var style = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic }
                .First(family.IsStyleAvailable);
            var sheet = DrawSheet(family, style);
            // the styles are not listed: GDI+ says yes to bold and italic it would only fake
            return new PreviewResult { Image = sheet, Kind = "Font", Summary = family.Name };
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("Windows' GDI+ cannot draw this font: " + ex.Message, ex);
        }
        finally
        {
            Marshal.FreeCoTaskMem(memory);
        }
    }

    private static Bitmap DrawSheet(FontFamily family, FontStyle style)
    {
        const int Width = 1200;
        const int Pad = 24;
        var lines = new List<(string text, Font font)>();
        try
        {
            lines.Add((family.Name, new Font("Segoe UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel)));
            lines.Add(("ABCDEFGHIJKLMNOPQRSTUVWXYZ", new Font(family, 28f, style, GraphicsUnit.Pixel)));
            lines.Add(("abcdefghijklmnopqrstuvwxyz", new Font(family, 28f, style, GraphicsUnit.Pixel)));
            lines.Add(("0123456789 .,;:!?… ()[]{} @#&%$€ +-*/= \"'", new Font(family, 28f, style, GraphicsUnit.Pixel)));
            lines.Add(("ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ áčďéěíňóřšťúůýž",
                new Font(family, 28f, style, GraphicsUnit.Pixel)));
            foreach (var size in new[] { 14f, 18f, 24f, 32f, 48f, 72f })
            {
                lines.Add((PangramCs, new Font(family, size, style, GraphicsUnit.Pixel)));
                if (size <= 24f) lines.Add((PangramEn, new Font(family, size, style, GraphicsUnit.Pixel)));
            }

            var height = Pad;
            var heights = new List<int>();
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
                foreach (var (text, font) in lines)
                {
                    var h = (int)Math.Ceiling(g.MeasureString(text, font).Height) + 6;
                    heights.Add(h);
                    height += h;
                }
            height += Pad;

            var sheet = new Bitmap(Width, height);
            using (var g = Graphics.FromImage(sheet))
            using (var ink = new SolidBrush(Theme.SurfaceText))
            using (var dim = new SolidBrush(Theme.SurfaceDim))
            {
                g.Clear(Theme.Surface);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.SmoothingMode = SmoothingMode.HighQuality;
                var y = Pad;
                for (var i = 0; i < lines.Count; i++)
                {
                    var (text, font) = lines[i];
                    var size = font.Size;
                    if (i >= 5)
                        g.DrawString(size.ToString("0", CultureInfo.InvariantCulture), SystemFonts.DefaultFont, dim, Pad, y + 4);
                    g.DrawString(text, font, ink, new RectangleF(i >= 5 ? Pad + 36 : Pad, y, Width - 2 * Pad - 36, heights[i]),
                        new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter });
                    y += heights[i];
                }
            }
            return sheet;
        }
        finally
        {
            foreach (var (_, font) in lines) font.Dispose();
        }
    }
}
