using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Wic = System.Windows.Media.Imaging;

namespace MHCommander;

/// <summary>
/// Turns the bytes of a picture file into a bitmap for the F3 viewer. GDI+ goes first -
/// it knows JPEG, PNG, GIF, BMP, TIFF and ICO. What it does not know (HEIC, WebP, AVIF,
/// JPEG XR) goes to WIC, the Windows Imaging Component, through the WPF wrapper that is
/// part of .NET Framework - so the codecs installed in Windows decide, nothing ships next
/// to the exe. HEIC needs two of them from the Microsoft Store: HEIF Image Extensions and
/// HEVC Video Extensions; without the second the photo cannot be decoded at all, and
/// <see cref="Problem"/> says which one is missing.
/// </summary>
internal static class PictureDecoder
{
    /// <summary>Store page of the free "HEVC Video Extensions from Device Manufacturer".</summary>
    public const string HevcStoreUrl = "ms-windows-store://pdp/?ProductId=9N4WGH0Z6VHQ";

    /// <summary>Store page of "HEIF Image Extensions".</summary>
    public const string HeifStoreUrl = "ms-windows-store://pdp/?ProductId=9PMMSR1CGPWG";

    private const int MfTopoCodecNotFound = unchecked((int)0xC00D5212);     // the HEVC decoder is missing
    private const int WincodecComponentNotFound = unchecked((int)0x88982F50); // no WIC decoder for the format

    public sealed class Result
    {
        public Bitmap? Image { get; init; }
        public string Format { get; init; } = string.Empty;
        /// <summary>Why there is no picture - shown in its place. Null when there is one.</summary>
        public string? Problem { get; init; }
        /// <summary>A Store page that would fix <see cref="Problem"/>, or null.</summary>
        public string? StoreUrl { get; init; }
        /// <summary>The size of the picture in the file, turned upright - <see cref="Image"/> may be smaller.</summary>
        public Size Original { get; init; }
    }

    /// <summary>
    /// The longer side a decoded picture is kept at, at most. The viewer never shows a
    /// picture bigger than the window, so a 100 MP photo would only cost 400 MB of memory
    /// (and a cached neighbour as much again) for nothing; shrunk to this it is 50 MB.
    /// </summary>
    private const int MaxSide = 4096;

    private static Size Shrunk(int width, int height)
    {
        var longer = Math.Max(width, height);
        if (longer <= MaxSide) return new Size(width, height);
        var scale = (double)MaxSide / longer;
        return new Size(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>Orientations 5 to 8 turn the picture by 90 degrees - width and height swap.</summary>
    private static Size Upright(Size size, int orientation) =>
        orientation is >= 5 and <= 8 ? new Size(size.Height, size.Width) : size;

    /// <summary>
    /// A picture file bigger than this is not decoded: it is read whole into memory and
    /// then decoded into a bitmap several times its size. No photo is anywhere near it.
    /// </summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    /// <summary>Reads and decodes a picture file; a file too big or unreadable gives a result with the reason.</summary>
    public static Result FromFile(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        try
        {
            var length = new FileInfo(LongPath.Prefix(path)).Length;
            if (length > MaxFileBytes)
                return new Result { Format = ext, Problem = $"Too big to show as a picture ({Format.Bytes(length)}) - H shows its bytes." };
            return Decode(File.ReadAllBytes(LongPath.Prefix(path)), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new Result { Format = ext, Problem = ex.Message };
        }
    }

    public static Result Decode(byte[] data, string path)
    {
        var gdi = TryGdi(data);
        if (gdi != null) return gdi;
        return TryWic(data, path);
    }

    private static Result? TryGdi(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data);
            using var decoded = System.Drawing.Image.FromStream(stream);
            var format = FormatName(decoded);
            // a copy that no longer needs the stream - shrunk on the way if it is huge
            var size = Shrunk(decoded.Width, decoded.Height);
            Bitmap image;
            if (size == decoded.Size) image = new Bitmap(decoded);
            else
            {
                image = new Bitmap(size.Width, size.Height);
                using var g = Graphics.FromImage(image);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(decoded, new Rectangle(0, 0, size.Width, size.Height));
            }
            var orientation = GdiOrientation(decoded);
            Orient(image, orientation);
            return new Result { Image = image, Format = format, Original = Upright(decoded.Size, orientation) };
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or IOException or ExternalException)
        {
            return null;
        }
    }

    private static Result TryWic(byte[] data, string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        var heif = ext is "HEIC" or "HEIF" or "HIF";
        try
        {
            using var stream = new MemoryStream(data);
            var decoder = Wic.BitmapDecoder.Create(stream,
                Wic.BitmapCreateOptions.IgnoreColorProfile, Wic.BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            var size = Shrunk(frame.PixelWidth, frame.PixelHeight);
            Wic.BitmapSource source = frame;
            if (size.Width != frame.PixelWidth)
                source = new Wic.TransformedBitmap(frame, new System.Windows.Media.ScaleTransform(
                    (double)size.Width / frame.PixelWidth, (double)size.Height / frame.PixelHeight));
            var image = ToBitmap(source);
            var orientation = WicOrientation(frame);
            Orient(image, orientation);
            return new Result
            {
                Image = image,
                Format = ext.Length > 0 ? ext : "picture",
                Original = Upright(new Size(frame.PixelWidth, frame.PixelHeight), orientation)
            };
        }
        catch (Exception ex)
        {
            var code = HResult(ex);
            if (code == MfTopoCodecNotFound || (heif && code == null))
                return new Result
                {
                    Format = ext,
                    Problem = "Windows cannot decode this HEIC photo - the HEVC Video Extensions are missing.\n" +
                              "S opens the free \"HEVC Video Extensions from Device Manufacturer\" in the Microsoft Store.",
                    StoreUrl = HevcStoreUrl
                };
            if (code == WincodecComponentNotFound && heif)
                return new Result
                {
                    Format = ext,
                    Problem = "Windows has no decoder for HEIC - the HEIF Image Extensions are missing.\n" +
                              "S opens them in the Microsoft Store; the HEVC Video Extensions are needed too.",
                    StoreUrl = HeifStoreUrl
                };
            if (code == WincodecComponentNotFound)
                return new Result { Format = ext, Problem = "Windows has no decoder for this kind of picture." };
            return new Result { Format = ext, Problem = "The picture could not be decoded: " + ex.Message };
        }
    }

    /// <summary>
    /// One of the two telling HRESULTs anywhere in the chain - WPF wraps the COM error in
    /// its own exception more often than not. Null for anything else.
    /// </summary>
    private static int? HResult(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e.HResult is MfTopoCodecNotFound or WincodecComponentNotFound)
                return e.HResult;
        return null;
    }

    /// <summary>Any WIC pixel format, converted to 32 bit BGRA and copied into a GDI+ bitmap.</summary>
    private static Bitmap ToBitmap(Wic.BitmapSource source)
    {
        var bgra = source.Format == System.Windows.Media.PixelFormats.Bgra32
            ? source
            : new Wic.FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var bitmap = new Bitmap(bgra.PixelWidth, bgra.PixelHeight, PixelFormat.Format32bppArgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try
        {
            bgra.CopyPixels(System.Windows.Int32Rect.Empty, bits.Scan0, bits.Stride * bits.Height, bits.Stride);
        }
        finally
        {
            bitmap.UnlockBits(bits);
        }
        return bitmap;
    }

    private static string FormatName(System.Drawing.Image image)
    {
        var f = image.RawFormat;
        if (f.Equals(ImageFormat.Jpeg)) return "JPEG";
        if (f.Equals(ImageFormat.Png)) return "PNG";
        if (f.Equals(ImageFormat.Gif)) return "GIF";
        if (f.Equals(ImageFormat.Bmp) || f.Equals(ImageFormat.MemoryBmp)) return "BMP";
        if (f.Equals(ImageFormat.Tiff)) return "TIFF";
        if (f.Equals(ImageFormat.Icon)) return "ICO";
        return "picture";
    }

    /// <summary>The EXIF Orientation tag (0x0112) as GDI+ reads it, 1 when there is none.</summary>
    private static int GdiOrientation(System.Drawing.Image source)
    {
        const int OrientationTag = 0x0112;
        if (Array.IndexOf(source.PropertyIdList, OrientationTag) < 0) return 1;
        var item = source.GetPropertyItem(OrientationTag);
        if (item?.Value == null || item.Value.Length < 2) return 1;
        return item.Value[0] | (item.Value[1] << 8);
    }

    /// <summary>
    /// The same thing through WIC's metadata policy, which maps it from EXIF in a JPEG and
    /// from the irot / imir boxes in a HEIF file alike.
    /// </summary>
    private static int WicOrientation(Wic.BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is Wic.BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort value)
                return value;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or COMException)
        {
            // a format without metadata, or a reader that does not know the policy
        }
        return 1;
    }

    /// <summary>
    /// Turns the picture the way the camera meant it. A phone stores a portrait photo
    /// lying on its side and says so in the orientation; without this half the photos
    /// would show on their side.
    /// </summary>
    private static void Orient(System.Drawing.Image image, int orientation)
    {
        var turn = orientation switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone
        };
        if (turn != RotateFlipType.RotateNoneFlipNone) image.RotateFlip(turn);
    }
}
