using System.Buffers.Binary;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// macOS: the cover embedded in a local music file, for a player that publishes no artwork for it (Spotify playing a
/// file from "Local Files": checked, neither its "artwork url" nor Now Playing has one). The file is found with Spotlight
/// by the title, artist and album the player shows, in the user's home only, and its picture is read from the tags
/// (ID3v2 in MP3, the covr atom in MP4/M4A, a PICTURE block in FLAC). Nothing is written and no tool decodes the audio.
/// </summary>
internal static class LocalFileArt
{
    /// <summary>Files larger than this are not read: a cover sits in the first megabytes, an MP4's moov may be anywhere.</summary>
    internal const long MaxFileBytes = 200L * 1024 * 1024;
    private const int MaxPictureBytes = 8_000_000;

    /// <summary>The cover of the first audio file in the home folder with these tags, or null.</summary>
    internal static AlbumArt? Find(string title, string artist, string album, Func<string, IReadOnlyList<string>>? search = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        foreach (var path in (search ?? Spotlight)(Query(title, artist, album)).Take(5))
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxFileBytes) continue;
                if (Embedded(File.ReadAllBytes(path)) is { } art) return art;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>A Spotlight query for audio with exactly these tags (case-insensitive); an empty tag is not asked for.</summary>
    internal static string Query(string title, string artist, string album)
    {
        var q = new StringBuilder("kMDItemContentTypeTree == \"public.audio\"");
        q.Append(" && kMDItemTitle == \"").Append(Escape(title)).Append("\"c");
        if (!string.IsNullOrWhiteSpace(artist)) q.Append(" && kMDItemAuthors == \"").Append(Escape(artist)).Append("\"c");
        if (!string.IsNullOrWhiteSpace(album)) q.Append(" && kMDItemAlbum == \"").Append(Escape(album)).Append("\"c");
        return q.ToString();
    }

    /// <summary>A value inside a quoted Spotlight string: quotes and backslashes escaped, and * so it is no wildcard.</summary>
    private static string Escape(string value) =>
        value.Trim().Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("*", "\\*");

    private static IReadOnlyList<string> Spotlight(string query)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var output = Sh.RunWithTimeout(3000, "mdfind", "-onlyin", home, query);
        return output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    }

    /// <summary>The embedded picture of an MP3, M4A or FLAC file (the front cover when there are several), or null.</summary>
    internal static AlbumArt? Embedded(byte[] file)
    {
        try
        {
            var picture = file.AsSpan().StartsWith("ID3"u8) ? Id3(file)
                : file.AsSpan().StartsWith("fLaC"u8) ? Flac(file)
                : file.Length >= 8 && file.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? Mp4(file)
                : null;
            return picture is null ? null : Image(picture);
        }
        catch (ArgumentException) { return null; } // a length that runs past the end: a damaged tag
    }

    /// <summary>JPEG or PNG by their bytes, whatever the tag claims.</summary>
    private static AlbumArt? Image(byte[] b)
    {
        if (b.Length == 0 || b.Length > MaxPictureBytes) return null;
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff) return new(b, "image/jpeg");
        if (b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return new(b, "image/png");
        return null;
    }

    private static int SyncSafe(ReadOnlySpan<byte> b) => (b[0] & 0x7f) << 21 | (b[1] & 0x7f) << 14 | (b[2] & 0x7f) << 7 | (b[3] & 0x7f);

    private static byte[]? Id3(byte[] file)
    {
        if (file.Length < 10) return null;
        int version = file[3], flags = file[5];
        var end = Math.Min(file.Length, 10 + SyncSafe(file.AsSpan(6, 4)));
        var tag = file.AsSpan(10, end - 10).ToArray();
        // unsynchronisation of the whole tag (v2.2/v2.3): FF 00 is FF
        if ((flags & 0x80) != 0 && version < 4) tag = Resync(tag);
        var pos = 0;
        if ((flags & 0x40) != 0 && version >= 3 && tag.Length >= 4) // an extended header
            pos = version == 4 ? SyncSafe(tag.AsSpan(0, 4)) : 4 + BinaryPrimitives.ReadInt32BigEndian(tag.AsSpan(0, 4));
        byte[]? first = null;
        var header = version == 2 ? 6 : 10;
        while (pos >= 0 && pos + header <= tag.Length && tag[pos] != 0)
        {
            var id = Encoding.ASCII.GetString(tag, pos, version == 2 ? 3 : 4);
            var size = version switch
            {
                2 => tag[pos + 3] << 16 | tag[pos + 4] << 8 | tag[pos + 5],
                4 => SyncSafe(tag.AsSpan(pos + 4, 4)),
                _ => BinaryPrimitives.ReadInt32BigEndian(tag.AsSpan(pos + 4, 4)),
            };
            if (size <= 0 || pos + header + size > tag.Length) break;
            var body = tag.AsSpan(pos + header, size);
            if (version == 4 && (tag[pos + 9] & 0x02) != 0) body = Resync(body.ToArray()); // this frame alone is unsynchronised
            if (id is "APIC" or "PIC" && ApicPicture(body, version == 2) is var (type, data))
            {
                if (type == 3) return data; // the front cover
                first ??= data;
            }
            pos += header + size;
        }
        return first;
    }

    private static byte[] Resync(byte[] b)
    {
        var o = new List<byte>(b.Length);
        for (var i = 0; i < b.Length; i++) { o.Add(b[i]); if (b[i] == 0xff && i + 1 < b.Length && b[i + 1] == 0) i++; }
        return [.. o];
    }

    /// <summary>An APIC (or v2.2 PIC) frame: encoding, MIME (PIC: a 3-letter format), picture type, description, data.</summary>
    private static (int Type, byte[] Data)? ApicPicture(ReadOnlySpan<byte> f, bool pic)
    {
        if (f.Length < 4) return null;
        var encoding = f[0];
        int p;
        if (pic) p = 4;
        else { var z = f[1..].IndexOf((byte)0); if (z < 0) return null; p = 1 + z + 1; }
        if (p >= f.Length) return null;
        var type = f[p++];
        var wide = encoding is 1 or 2;
        // the description ends with one zero (Latin-1, UTF-8) or two on a 2-byte boundary (UTF-16)
        while (p < f.Length)
        {
            if (!wide) { if (f[p++] == 0) break; continue; }
            if (p + 1 >= f.Length) return null;
            var done = f[p] == 0 && f[p + 1] == 0;
            p += 2;
            if (done) break;
        }
        return p < f.Length ? (type, f[p..].ToArray()) : null;
    }

    private static byte[]? Flac(byte[] file)
    {
        var pos = 4;
        byte[]? first = null;
        while (pos + 4 <= file.Length)
        {
            var last = (file[pos] & 0x80) != 0;
            var type = file[pos] & 0x7f;
            var length = file[pos + 1] << 16 | file[pos + 2] << 8 | file[pos + 3];
            pos += 4;
            if (pos + length > file.Length) break;
            if (type == 6) // PICTURE
            {
                var b = file.AsSpan(pos, length);
                var kind = BinaryPrimitives.ReadInt32BigEndian(b);
                var q = 4;
                var mime = BinaryPrimitives.ReadInt32BigEndian(b[q..]); q += 4 + mime;
                var desc = BinaryPrimitives.ReadInt32BigEndian(b[q..]); q += 4 + desc + 16;
                var size = BinaryPrimitives.ReadInt32BigEndian(b[q..]); q += 4;
                if (size > 0 && q + size <= b.Length)
                {
                    var data = b.Slice(q, size).ToArray();
                    if (kind == 3) return data;
                    first ??= data;
                }
            }
            pos += length;
            if (last) break;
        }
        return first;
    }

    /// <summary>moov › udta › meta › ilst › covr › data (the first picture).</summary>
    private static byte[]? Mp4(byte[] file)
    {
        var span = (Start: 0, End: file.Length);
        foreach (var name in new[] { "moov", "udta", "meta", "ilst", "covr", "data" })
        {
            if (Atom(file, span.Start, span.End, name) is not { } found) return null;
            span = found;
            if (name == "meta") span.Start += 4; // version and flags before its children
        }
        // data: type and locale, then the picture
        return span.End - span.Start > 8 ? file[(span.Start + 8)..span.End] : null;
    }

    private static (int Start, int End)? Atom(byte[] file, int start, int end, string name)
    {
        var pos = start;
        while (pos + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(pos, 4));
            var header = 8;
            if (size == 1 && pos + 16 <= end) { size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(pos + 8, 8)); header = 16; }
            else if (size == 0) size = end - pos;
            if (size < header || pos + size > end) return null;
            if (file.AsSpan(pos + 4, 4).SequenceEqual(Encoding.ASCII.GetBytes(name))) return (pos + header, (int)(pos + size));
            pos += (int)size;
        }
        return null;
    }
}
