using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// macOS: the cover embedded in a local music file, for a player that publishes no artwork for it (Spotify playing a
/// file from "Local Files": checked, neither its "artwork url" nor Now Playing has one). Only while a Now playing widget
/// on an enabled page has its "Cover from your music files" option on. The file is found with Spotlight by the title,
/// artist and album the player shows, in the user's home only (not in iCloud Drive or other cloud folders, where opening
/// an evicted file downloads it), and its picture is read from the tags: ID3v2 in MP3, the covr atom in MP4/M4A, a
/// PICTURE block in FLAC. Only the tag is read (the headers of the others), never the audio, and nothing is written.
/// </summary>
internal static class LocalFileArt
{
    /// <summary>An ID3 tag larger than this is not read: covers sit in the first megabytes.</summary>
    internal const int MaxTagBytes = 16 * 1024 * 1024;
    private const int Candidates = 5;

    /// <summary>Folders under the home whose files may be cloud placeholders: opening one downloads it.</summary>
    /// <summary>A picture frame or block larger than this holds a picture over <see cref="MediaMonitor.MaxArtBytes"/>: it is not read.
    /// The margin is for its other fields (MIME type, description, the ID3 data length and unsynchronisation).</summary>
    internal const int MaxPictureBlock = MediaMonitor.MaxArtBytes + MediaMonitor.MaxArtBytes / 4 + 64 * 1024;

    internal static readonly string[] CloudFolders = ["Library/Mobile Documents", "Library/CloudStorage"];

    /// <summary>The cover of the first audio file in the home folder with these tags, or null; gives up when <paramref name="ct"/> ends.</summary>
    internal static AlbumArt? Find(string title, string artist, string album, CancellationToken ct,
        Func<string, CancellationToken, IReadOnlyList<string>>? search = null, string? home = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var path in (search ?? Spotlight)(Query(title, artist, album), ct).Where(p => !InCloudFolder(p, home)).Take(Candidates))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                if (Embedded(file, ct) is { } art) return art;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static bool InCloudFolder(string path, string home)
    {
        // one separator on both sides: Path.GetFullPath gives backslashes on Windows
        static string Norm(string p) => Path.GetFullPath(p).Replace('\\', '/');
        var full = Norm(path);
        return CloudFolders.Any(f => full.StartsWith(Norm(Path.Combine(home, f)).TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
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

    private static IReadOnlyList<string> Spotlight(string query, CancellationToken ct)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var psi = new ProcessStartInfo("mdfind") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-onlyin", home, query }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return [];
        using var stop = ct.Register(() => { try { p.Kill(); } catch { } });
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        ct.ThrowIfCancellationRequested();
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>The embedded picture of an MP3, M4A or FLAC file in memory (the front cover when there are several), or null.</summary>
    internal static AlbumArt? Embedded(byte[] file) => Embedded(new MemoryStream(file, false), CancellationToken.None);

    /// <summary>The embedded picture of an MP3, M4A or FLAC file (the front cover when there are several), or null.</summary>
    internal static AlbumArt? Embedded(Stream file, CancellationToken ct)
    {
        try
        {
            Span<byte> head = stackalloc byte[10];
            if (!Read(file, head)) return null;
            var picture = head.StartsWith("ID3"u8) ? Id3(file, head)
                : head.StartsWith("fLaC"u8) ? Flac(file, ct)
                : head[4..8].SequenceEqual("ftyp"u8) ? Mp4(file, ct)
                : null;
            return picture is not null && MediaMonitor.SniffImageMime(picture) is { } mime ? new AlbumArt(picture, mime) : null;
        }
        catch (EndOfStreamException) { return null; } // a tag that runs past the end of the file
    }

    /// <summary>Fills <paramref name="buffer"/> from the stream; false at its end.</summary>
    private static bool Read(Stream s, Span<byte> buffer)
    {
        try { s.ReadExactly(buffer); return true; }
        catch (EndOfStreamException) { return false; }
    }

    /// <summary><paramref name="count"/> bytes from here, or null when they are more than <paramref name="limit"/> or past the end.</summary>
    private static byte[]? ReadBlock(Stream s, long count, long limit)
    {
        if (count <= 0 || count > limit || s.Length - s.Position < count) return null;
        var b = new byte[count];
        return Read(s, b) ? b : null;
    }

    private static int SyncSafe(ReadOnlySpan<byte> b) => (b[0] & 0x7f) << 21 | (b[1] & 0x7f) << 14 | (b[2] & 0x7f) << 7 | (b[3] & 0x7f);

    // ---------------------------------------------------------------- ID3v2 (2.2, 2.3, 2.4)

    private static byte[]? Id3(Stream file, ReadOnlySpan<byte> header)
    {
        int version = header[3], flags = header[5];
        if (version is < 2 or > 4) return null;
        var size = SyncSafe(header[6..10]);
        if (size > MaxTagBytes) return null;
        var tag = ReadBlock(file, Math.Min(size, file.Length - file.Position), MaxTagBytes);
        if (tag is null) return null;
        // unsynchronisation of the whole tag (v2.2/v2.3): FF 00 is FF; in v2.4 each frame says it on its own
        if ((flags & 0x80) != 0 && version < 4) tag = Resync(tag);
        long pos = 0;
        if ((flags & 0x40) != 0 && version >= 3 && tag.Length >= 4) // an extended header
            pos = version == 4 ? SyncSafe(tag.AsSpan(0, 4)) : 4L + BinaryPrimitives.ReadUInt32BigEndian(tag.AsSpan(0, 4));
        byte[]? first = null; // only pictures in a format a phone shows: an unusable one must not hide a good one
        var frameHeader = version == 2 ? 6 : 10;
        while (pos + frameHeader <= tag.Length && tag[pos] != 0)
        {
            var at = (int)pos;
            var id = Encoding.ASCII.GetString(tag, at, version == 2 ? 3 : 4);
            long frameSize = version switch
            {
                2 => tag[at + 3] << 16 | tag[at + 4] << 8 | tag[at + 5],
                4 => SyncSafe(tag.AsSpan(at + 4, 4)),
                _ => BinaryPrimitives.ReadUInt32BigEndian(tag.AsSpan(at + 4, 4)),
            };
            if (frameSize <= 0 || pos + frameHeader + frameSize > tag.Length) break; // an oversize length: the rest is not frames
            // a picture frame too large for any picture the phone is sent is not copied at all
            if (id is "APIC" or "PIC" && frameSize <= MaxPictureBlock && FrameBody(tag.AsSpan(at + frameHeader, (int)frameSize), version, version == 2 ? (byte)0 : tag[at + 9]) is { } body
                && ApicPicture(body, version == 2) is var (type, data) && MediaMonitor.SniffImageMime(data) is not null)
            {
                if (type == 3) return data; // the front cover
                first ??= data;
            }
            pos += frameHeader + frameSize;
        }
        return first;
    }

    /// <summary>
    /// A frame's content without what its format flags put before it (a group id; in v2.4 also a data length), undone when
    /// v2.4 unsynchronised it; null for a compressed or encrypted frame, which is not read.
    /// </summary>
    private static byte[]? FrameBody(ReadOnlySpan<byte> body, int version, byte format)
    {
        var skip = 0;
        if (version == 3)
        {
            if ((format & 0xc0) != 0) return null; // compressed, encrypted
            if ((format & 0x20) != 0) skip = 1;    // grouping identity
        }
        else if (version == 4)
        {
            if ((format & 0x0c) != 0) return null; // compressed, encrypted
            if ((format & 0x40) != 0) skip += 1;   // grouping identity
            if ((format & 0x01) != 0) skip += 4;   // data length indicator
        }
        if (skip >= body.Length) return null;
        var content = body[skip..].ToArray();
        return version == 4 && (format & 0x02) != 0 ? Resync(content) : content;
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
        var length = f.Length - p;
        return length > 0 && length <= MediaMonitor.MaxArtBytes ? (type, f[p..].ToArray()) : null;
    }

    // ---------------------------------------------------------------- FLAC

    private static byte[]? Flac(Stream file, CancellationToken ct)
    {
        file.Position = 4;
        byte[]? first = null;
        Span<byte> header = stackalloc byte[4];
        while (Read(file, header))
        {
            ct.ThrowIfCancellationRequested();
            var last = (header[0] & 0x80) != 0;
            var type = header[0] & 0x7f;
            long length = header[1] << 16 | header[2] << 8 | header[3];
            var next = file.Position + length;
            if (next > file.Length) break;
            // PICTURE: its fields, then the picture; the 24-bit length keeps it under 16 MB
            if (type == 6 && ReadBlock(file, length, MaxPictureBlock) is { } block && FlacPicture(block) is var (kind, data)
                && MediaMonitor.SniffImageMime(data) is not null)
            {
                if (kind == 3) return data;
                first ??= data;
            }
            if (last) break;
            file.Position = next;
        }
        return first;
    }

    private static (uint Type, byte[] Data)? FlacPicture(byte[] b)
    {
        long q = 0;
        uint U32() { if (q + 4 > b.Length) throw new EndOfStreamException(); var v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan((int)q, 4)); q += 4; return v; }
        var kind = U32();
        var mime = U32();
        q += mime;                    // the MIME type
        var description = U32();
        q += description + 16L;       // the description, then width, height, depth and colours
        var size = U32();
        return size > 0 && size <= MediaMonitor.MaxArtBytes && q + size <= b.Length ? (kind, b.AsSpan((int)q, (int)size).ToArray()) : null;
    }

    // ---------------------------------------------------------------- MP4 / M4A

    /// <summary>moov › udta › meta › ilst › covr › data (the first picture), walking the atom headers only.</summary>
    private static byte[]? Mp4(Stream file, CancellationToken ct)
    {
        var span = (Start: 0L, End: file.Length);
        foreach (var name in new[] { "moov", "udta", "meta", "ilst", "covr", "data" })
        {
            ct.ThrowIfCancellationRequested();
            if (Atom(file, span.Start, span.End, name) is not { } found) return null;
            span = found;
            if (name == "meta") span.Start += 4; // version and flags before its children
        }
        // data: type and locale, then the picture
        if (span.End - span.Start <= 8) return null;
        file.Position = span.Start + 8;
        return ReadBlock(file, span.End - span.Start - 8, MediaMonitor.MaxArtBytes);
    }

    private static (long Start, long End)? Atom(Stream file, long start, long end, string name)
    {
        Span<byte> header = stackalloc byte[16];
        var wanted = Encoding.ASCII.GetBytes(name);
        var pos = start;
        while (pos + 8 <= end)
        {
            file.Position = pos;
            if (!Read(file, header[..8])) return null;
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;
            if (size == 1)
            {
                if (pos + 16 > end || !Read(file, header[8..16])) return null;
                var large = BinaryPrimitives.ReadUInt64BigEndian(header[8..16]);
                if (large > long.MaxValue) return null;
                size = (long)large;
                headerSize = 16;
            }
            else if (size == 0) size = end - pos;
            if (size < headerSize || size > end - pos) return null; // a truncated file
            if (header[4..8].SequenceEqual(wanted)) return (pos + headerSize, pos + size);
            pos += size;
        }
        return null;
    }
}
