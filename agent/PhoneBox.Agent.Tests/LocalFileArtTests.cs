using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Spotify shows no cover for a song from its Local Files: the agent reads the one embedded in the file.</summary>
public sealed class LocalFileArtTests
{
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 1, 2, 3];
    private static readonly byte[] Png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 9];

    private static byte[] Be32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return b; }
    private static byte[] SyncSafe(int v) => [(byte)(v >> 21 & 0x7f), (byte)(v >> 14 & 0x7f), (byte)(v >> 7 & 0x7f), (byte)(v & 0x7f)];

    private static byte[] Frame(int version, string id, byte[] body) =>
        [.. Encoding.ASCII.GetBytes(id), .. version == 4 ? SyncSafe(body.Length) : Be32(body.Length), 0, 0, .. body];

    private static byte[] Apic(byte encoding, byte type, byte[] picture, string description = "Cover")
    {
        byte[] desc = encoding is 1 ? [0xff, 0xfe, .. Encoding.Unicode.GetBytes(description), 0, 0] : [.. Encoding.Latin1.GetBytes(description), 0];
        return [encoding, .. "image/jpeg"u8, 0, type, .. desc, .. picture];
    }

    private static byte[] Id3(int version, params byte[][] frames)
    {
        byte[] body = [.. frames.SelectMany(f => f), 0, 0, 0, 0];
        return [.. "ID3"u8, (byte)version, 0, 0, .. SyncSafe(body.Length), .. body, 0xff, 0xfb, 0x90, 0x00];
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void TheFrontCoverOfAnMp3IsRead(int version)
    {
        var file = Id3(version, Frame(version, "TIT2", [0, .. "505"u8]), Frame(version, "APIC", Apic(0, 4, Png)), Frame(version, "APIC", Apic(1, 3, Jpeg)));
        var art = LocalFileArt.Embedded(file)!;
        Assert.Equal("image/jpeg", art.Mime);
        Assert.Equal(Jpeg, art.Bytes);
    }

    [Fact]
    public void AnyPictureIsTakenWhenThereIsNoFrontCover()
    {
        var art = LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 0, Png))))!;
        Assert.Equal("image/png", art.Mime);
    }

    [Fact]
    public void AFileWithoutAPictureOrADamagedTagHasNone()
    {
        Assert.Null(LocalFileArt.Embedded(Id3(3, Frame(3, "TIT2", [0, .. "x"u8]))));
        Assert.Null(LocalFileArt.Embedded([.. "ID3"u8, 3, 0, 0, 0, 0, 0, 50, .. "APIC"u8, 0, 0, 1, 0, 0, 0]));
        Assert.Null(LocalFileArt.Embedded([0xff, 0xfb, 0x90, 0x00, 1, 2, 3, 4]));
        Assert.Null(LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 3, [1, 2, 3]))))); // not an image
    }

    private static byte[] Atom(string name, params byte[][] children)
    {
        byte[] body = [.. children.SelectMany(c => c)];
        return [.. Be32(body.Length + 8), .. Encoding.ASCII.GetBytes(name), .. body];
    }

    [Fact]
    public void TheCoverOfAnM4aIsRead()
    {
        byte[] file = [.. Atom("ftyp", "M4A "u8.ToArray()), .. Atom("free"),
            .. Atom("moov", Atom("mvhd", new byte[8]), Atom("udta", Atom("meta", new byte[4], Atom("hdlr", new byte[8]),
                Atom("ilst", Atom("©nam", Atom("data", new byte[8], "x"u8.ToArray())), Atom("covr", Atom("data", new byte[] { 0, 0, 0, 13, 0, 0, 0, 0 }, Jpeg))))))];
        Assert.Equal(Jpeg, LocalFileArt.Embedded(file)!.Bytes);
    }

    [Fact]
    public void TheCoverOfAFlacIsRead()
    {
        byte[] Picture(int type, byte[] data) => [.. Be32(type), .. Be32(10), .. "image/jpeg"u8, .. Be32(0), .. new byte[16], .. Be32(data.Length), .. data];
        var back = Picture(4, Png);
        var front = Picture(3, Jpeg);
        byte[] Len(int n) => [(byte)(n >> 16), (byte)(n >> 8), (byte)n];
        byte[] file = [.. "fLaC"u8, 0, 0, 0, 2, 1, 2, 6, .. Len(back.Length), .. back, 0x86, .. Len(front.Length), .. front];
        Assert.Equal(Jpeg, LocalFileArt.Embedded(file)!.Bytes);
    }

    [Fact]
    public void SpotlightIsAskedForTheTagsTheSongShows()
    {
        Assert.Equal("kMDItemContentTypeTree == \"public.audio\" && kMDItemTitle == \"505\"c && kMDItemAuthors == \"Arctic Monkeys\"c && kMDItemAlbum == \"Fav*\\\"\\\\\"c",
            LocalFileArt.Query("505", "Arctic Monkeys", "Fav*\"\\").Replace("\\*", "*"));
        Assert.Contains("\\*", LocalFileArt.Query("a*", "", ""));
        Assert.DoesNotContain("kMDItemAuthors", LocalFileArt.Query("Song", " ", ""));
    }

    [Fact]
    public void TheFirstFoundFileWithAPictureIsUsed()
    {
        var dir = Directory.CreateTempSubdirectory("pb-localart-").FullName;
        try
        {
            var none = Path.Combine(dir, "a.mp3"); File.WriteAllBytes(none, Id3(3));
            var with = Path.Combine(dir, "b.mp3"); File.WriteAllBytes(with, Id3(3, Frame(3, "APIC", Apic(0, 3, Jpeg))));
            string? asked = null;
            var art = LocalFileArt.Find("505", "Arctic Monkeys", "", q => { asked = q; return [Path.Combine(dir, "missing.mp3"), none, with]; });
            Assert.Equal(Jpeg, art!.Bytes);
            Assert.Contains("505", asked);
            Assert.Null(LocalFileArt.Find("", "x", "y", _ => throw new InvalidOperationException("not asked")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SpotifyWithoutArtworkShowsTheLocalFilesCoverOncePerTrack()
    {
        var asked = 0;
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            AppPosition = _ => 0,
            FindLocalArt = (title, artist, _) => { asked++; return title == "505" && artist == "Arctic Monkeys" ? new AlbumArt(Jpeg, "image/jpeg") : null; },
        };
        const string json = """{"title":"505","artist":"Arctic Monkeys","album":"Mix","bundleIdentifier":"com.spotify.client","duration":200,"elapsedTime":0,"playbackRate":1,"playing":true}""";
        var now = DateTimeOffset.UtcNow;
        var first = monitor.ReadMacSystemMedia(json, now).Item1!;
        var again = monitor.ReadMacSystemMedia(json, now.AddSeconds(30)).Item1!;
        Assert.NotEqual(0, first.ArtId);
        Assert.Equal(first.ArtId, again.ArtId); // the same cover: the phone does not load it again
        Assert.Equal(Jpeg, monitor.Art!.Bytes);
        Assert.Equal(1, asked);

        // another song without a local file: no cover, and not the previous one's
        var other = monitor.ReadMacSystemMedia(json.Replace("505", "Other"), now.AddSeconds(31)).Item1!;
        Assert.Equal(0, other.ArtId);
        Assert.Null(monitor.Art);
    }

    [Fact]
    public void ANewTitleShownWithTheOldArtistForAMomentStillGetsItsCover()
    {
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            AppPosition = _ => 0,
            FindLocalArt = (title, artist, _) => title == "Blame" && artist == "Calvin Harris" ? new AlbumArt(Jpeg, "image/jpeg") : null,
        };
        const string json = """{"title":"Blame","artist":"Arctic Monkeys","album":"Mix","bundleIdentifier":"com.spotify.client","duration":200,"elapsedTime":0,"playbackRate":1,"playing":true}""";
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(0, monitor.ReadMacSystemMedia(json, now).Item1!.ArtId);
        Assert.NotEqual(0, monitor.ReadMacSystemMedia(json.Replace("Arctic Monkeys", "Calvin Harris"), now.AddSeconds(1)).Item1!.ArtId);
    }

    [Fact]
    public async Task TheAppleScriptReaderShowsEachLocalSongsOwnCover()
    {
        if (!OperatingSystem.IsMacOS()) return; // the AppleScript reader is macOS only
        var title = "505";
        using var polled = new SemaphoreSlim(0);
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ActivePollInterval = TimeSpan.FromMilliseconds(20),
            IdlePollInterval = TimeSpan.FromMilliseconds(20),
            // Spotify through AppleScript: no artwork url for a local file
            ReadPlatform = () => { polled.Release(); return (new MediaSnapshot("Spotify", Volatile.Read(ref title), "A", "B", true, 0, 1000, 0, true), ""); },
            FindLocalArt = (t, _, _) => t == "505" ? new AlbumArt(Jpeg, "image/jpeg") : t == "Blame" ? new AlbumArt(Png, "image/png") : null,
        };
        async Task<AlbumArt?> ArtAfterReading()
        {
            for (var i = 0; i < 3; i++) Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(5)));
            return monitor.Art;
        }
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.Equal(Jpeg, (await ArtAfterReading())!.Bytes);
            Volatile.Write(ref title, "Blame"); // the next song, also without an url
            Assert.Equal(Png, (await ArtAfterReading())!.Bytes);
            Volatile.Write(ref title, "No file");
            Assert.Null(await ArtAfterReading());
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public void OnlySpotifyWithoutArtworkLooksForALocalFile()
    {
        var asked = 0;
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            AppPosition = _ => 0,
            FindLocalArt = (_, _, _) => { asked++; return new AlbumArt(Jpeg, "image/jpeg"); },
        };
        var now = DateTimeOffset.UtcNow;
        monitor.ReadMacSystemMedia("""{"title":"T","bundleIdentifier":"com.apple.Safari","duration":200,"elapsedTime":0,"playbackRate":1}""", now);
        var published = Convert.ToBase64String(Png);
        var withArt = monitor.ReadMacSystemMedia("""{"title":"U","bundleIdentifier":"com.spotify.client","duration":200,"elapsedTime":0,"playbackRate":1,"artworkData":"%"}""".Replace("%", published), now);
        Assert.Equal(0, asked);
        Assert.Equal(Png, monitor.Art!.Bytes);
        Assert.NotEqual(0, withArt.Item1!.ArtId);
    }
}
