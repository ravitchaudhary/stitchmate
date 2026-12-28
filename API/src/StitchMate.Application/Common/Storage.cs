namespace StitchMate.Application.Common;

/// <summary>Private object storage. Keys are server-generated; callers never pass user-supplied paths.</summary>
public interface IBlobStorage
{
    Task PutAsync(string key, Stream content, string contentType, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
    /// <summary>Writes, reads back and deletes a tiny probe object. Throws if the storage is misconfigured or unreachable.</summary>
    Task<StorageStatus> CheckAsync(CancellationToken ct);
}

public record StorageStatus(string Provider, string Location, bool PublicAccessDisabled, long RoundTripMs);

/// <summary>Short-lived HMAC-signed links so &lt;img&gt; tags and mobile Image components can load a private photo without a bearer header.</summary>
public interface IUrlSigner
{
    string Sign(Guid attachmentId, long expiresUnix);
    bool Verify(Guid attachmentId, long expiresUnix, string signature);
}

public record SanitizedImage(byte[] Bytes, string ContentType, string Extension);

/// <summary>
/// Validates by file signature (never by the client-declared type) and strips metadata that can leak personal data,
/// notably EXIF (GPS location, device, timestamps). Only JPEG and PNG are accepted.
/// </summary>
public static class ImageSanitizer
{
    public const int MaxBytes = 10 * 1024 * 1024;

    public static SanitizedImage Sanitize(byte[] d)
    {
        if (d.Length < 16) throw new AppException("The file is empty or not a valid image.");
        if (d.Length > MaxBytes) throw new AppException("Image is too large (max 10 MB).", 413);
        if (d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return new SanitizedImage(StripJpeg(d), "image/jpeg", "jpg");
        if (d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47 && d[4] == 0x0D && d[5] == 0x0A && d[6] == 0x1A && d[7] == 0x0A) return new SanitizedImage(StripPng(d), "image/png", "png");
        throw new AppException("Only JPEG and PNG photos are supported.", 415);
    }

    private static byte[] StripJpeg(byte[] d)
    {
        using var o = new MemoryStream(d.Length);
        o.Write(d, 0, 2); // SOI
        var i = 2;
        while (i < d.Length)
        {
            if (d[i] != 0xFF) throw new AppException("The image is corrupt.");
            while (i < d.Length && d[i] == 0xFF) i++; // fill bytes
            if (i >= d.Length) throw new AppException("The image is corrupt.");
            var marker = d[i++];
            if (marker == 0xD9) { o.WriteByte(0xFF); o.WriteByte(0xD9); return o.ToArray(); }          // EOI
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { o.WriteByte(0xFF); o.WriteByte(marker); continue; } // standalone markers
            if (i + 2 > d.Length) throw new AppException("The image is corrupt.");
            var len = (d[i] << 8) | d[i + 1];
            if (len < 2 || i + len > d.Length) throw new AppException("The image is corrupt.");
            var drop = marker is 0xE1 or 0xED or 0xFE; // APP1 (EXIF/XMP), APP13 (IPTC/Photoshop), COM
            if (!drop) { o.WriteByte(0xFF); o.WriteByte(marker); o.Write(d, i, len); }
            i += len;
            if (marker == 0xDA) { o.Write(d, i, d.Length - i); return o.ToArray(); } // SOS: entropy-coded data follows, copy verbatim
        }
        throw new AppException("The image is corrupt.");
    }

    private static byte[] StripPng(byte[] d)
    {
        using var o = new MemoryStream(d.Length);
        o.Write(d, 0, 8);
        var i = 8; var sawIend = false;
        while (i + 12 <= d.Length)
        {
            var len = (d[i] << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3];
            if (len < 0 || i + 12 + (long)len > d.Length) throw new AppException("The image is corrupt.");
            var type = System.Text.Encoding.ASCII.GetString(d, i + 4, 4);
            var drop = type is "eXIf" or "tEXt" or "iTXt" or "zTXt" or "tIME";
            if (!drop) o.Write(d, i, 12 + len);
            i += 12 + len;
            if (type == "IEND") { sawIend = true; break; }
        }
        if (!sawIend) throw new AppException("The image is corrupt.");
        return o.ToArray();
    }
}
