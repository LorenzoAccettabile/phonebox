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

    private static byte[] Frame(int version, string id, byte[] body, byte format = 0) => version == 2
        ? [.. Encoding.ASCII.GetBytes(id), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body]
        : [.. Encoding.ASCII.GetBytes(id), .. version == 4 ? SyncSafe(body.Length) : Be32(body.Length), 0, format, .. body];

    private static byte[] Apic(byte encoding, byte type, byte[] picture, string description = "Cover")
    {
        byte[] desc = encoding is 1 ? [0xff, 0xfe, .. Encoding.Unicode.GetBytes(description), 0, 0] : [.. Encoding.Latin1.GetBytes(description), 0];
        return [encoding, .. "image/jpeg"u8, 0, type, .. desc, .. picture];
    }

    private static byte[] Id3(int version, params byte[][] frames) => Id3(version, 0, [.. frames.SelectMany(f => f)]);

    private static byte[] Id3(int version, byte flags, byte[] frames)
    {
        byte[] body = [.. frames, 0, 0, 0, 0];
        return [.. "ID3"u8, (byte)version, 0, flags, .. SyncSafe(body.Length), .. body, 0xff, 0xfb, 0x90, 0x00];
    }

    /// <summary>ID3 unsynchronisation: a zero after every FF.</summary>
    private static byte[] Unsync(byte[] b) => [.. b.SelectMany(x => x == 0xff ? new byte[] { 0xff, 0 } : [x])];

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
    public void AVersion22PicFrameIsRead()
    {
        byte[] pic = [0, .. "JPG"u8, 3, .. "Cover"u8, 0, .. Jpeg];
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(2, Frame(2, "TT2", [0, .. "x"u8]), Frame(2, "PIC", pic)))!.Bytes);
    }

    [Fact]
    public void AnUnsynchronisedTagIsRead()
    {
        // v2.3: the whole tag; v2.4: the frame says it itself
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(3, 0x80, Unsync(Frame(3, "APIC", Apic(0, 3, Jpeg)))))!.Bytes);
        var body = Unsync(Apic(0, 3, Jpeg));
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(4, Frame(4, "APIC", body, format: 0x02)))!.Bytes);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void AnExtendedHeaderIsSkipped(int version)
    {
        // v2.3: its size without itself (then flags and padding size); v2.4: a sync-safe size with itself
        byte[] extended = version == 3 ? [.. Be32(6), 0, 0, 0, 0, 0, 0] : [.. SyncSafe(6), 1, 0];
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(version, 0x40, [.. extended, .. Frame(version, "APIC", Apic(0, 3, Jpeg))]))!.Bytes);
    }

    [Fact]
    public void AVersion24FrameWithADataLengthAndAGroupIsRead()
    {
        byte[] apic = Apic(0, 3, Jpeg);
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(4, Frame(4, "APIC", [.. SyncSafe(apic.Length), .. apic], format: 0x01)))!.Bytes);
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(4, Frame(4, "APIC", [7, .. SyncSafe(apic.Length), .. apic], format: 0x41)))!.Bytes);
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", [7, .. apic], format: 0x20)))!.Bytes);
    }

    [Fact]
    public void ACompressedOrEncryptedFrameIsNotRead()
    {
        Assert.Null(LocalFileArt.Embedded(Id3(4, Frame(4, "APIC", Apic(0, 3, Jpeg), format: 0x08))));
        Assert.Null(LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 3, Jpeg), format: 0x80))));
        // a picture after it still is
        Assert.Equal(Png, LocalFileArt.Embedded(Id3(4, Frame(4, "APIC", Apic(0, 3, Jpeg), format: 0x04), Frame(4, "APIC", Apic(0, 4, Png))))!.Bytes);
    }

    [Fact]
    public void AnOversizeLengthEndsTheTagWithoutAnError()
    {
        // a frame claiming more than the tag holds, a tag claiming more than the file, a tag past the size limit
        byte[] frame = [.. "APIC"u8, .. Be32(int.MaxValue), 0, 0, .. Apic(0, 3, Jpeg)];
        Assert.Null(LocalFileArt.Embedded(Id3(3, 0, frame)));
        Assert.Null(LocalFileArt.Embedded([.. "ID3"u8, 4, 0, 0, 0x7f, 0x7f, 0x7f, 0x7f, .. Frame(4, "APIC", Apic(0, 3, Jpeg))]));
        Assert.Null(LocalFileArt.Embedded([.. "ID3"u8, 3, 0, 0, .. SyncSafe(LocalFileArt.MaxTagBytes + 1), .. Frame(3, "APIC", Apic(0, 3, Jpeg))]));
    }

    [Fact]
    public void APictureLargerThanTheArtworkLimitIsNotTaken()
    {
        byte[] big = [.. Jpeg, .. new byte[MediaMonitor.MaxArtBytes]];
        Assert.Null(LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 3, big)))));
    }

    [Fact]
    public void TruncatedFlacAndMp4FilesHaveNone()
    {
        byte[] Len(int n) => [(byte)(n >> 16), (byte)(n >> 8), (byte)n];
        byte[] picture = [.. Be32(3), .. Be32(10), .. "image/jpeg"u8, .. Be32(0), .. new byte[16], .. Be32(Jpeg.Length), .. Jpeg];
        byte[] flac = [.. "fLaC"u8, 0x86, .. Len(picture.Length), .. picture];
        Assert.Null(LocalFileArt.Embedded(flac[..^3]));               // the block runs past the end
        byte[] lying = [.. picture[..^(Jpeg.Length + 4)], .. Be32(int.MaxValue), .. Jpeg];
        Assert.Null(LocalFileArt.Embedded([.. "fLaC"u8, 0x86, .. Len(lying.Length), .. lying])); // a picture longer than its block
        Assert.Null(LocalFileArt.Embedded([.. "fLaC"u8, 0x86, .. Len(8), .. Be32(3), .. Be32(int.MaxValue)])); // a MIME length past it

        byte[] mp4 = [.. Atom("ftyp", "M4A "u8.ToArray()), .. Atom("moov", Atom("udta", Atom("meta", new byte[4],
            Atom("ilst", Atom("covr", Atom("data", new byte[8], Jpeg))))))];
        Assert.Equal(Jpeg, LocalFileArt.Embedded(mp4)!.Bytes);
        Assert.Null(LocalFileArt.Embedded(mp4[..^2]));
        byte[] huge = [.. Atom("ftyp", "M4A "u8.ToArray()), .. Be32(1), .. "moov"u8, .. new byte[] { 0x7f, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff }];
        Assert.Null(LocalFileArt.Embedded(huge));
    }

    [Fact]
    public void TheFirstFoundFileWithAPictureIsUsedAndCloudFoldersAreSkipped()
    {
        var home = Directory.CreateTempSubdirectory("pb-localart-").FullName;
        try
        {
            var cloud = Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs");
            Directory.CreateDirectory(cloud);
            var inCloud = Path.Combine(cloud, "c.mp3"); File.WriteAllBytes(inCloud, Id3(3, Frame(3, "APIC", Apic(0, 3, Png))));
            var none = Path.Combine(home, "a.mp3"); File.WriteAllBytes(none, Id3(3));
            var with = Path.Combine(home, "b.mp3"); File.WriteAllBytes(with, Id3(3, Frame(3, "APIC", Apic(0, 3, Jpeg))));
            string? asked = null;
            var art = LocalFileArt.Find("505", "Arctic Monkeys", "", CancellationToken.None,
                (q, _) => { asked = q; return [inCloud, Path.Combine(home, "missing.mp3"), none, with]; }, home);
            Assert.Equal(Jpeg, art!.Bytes);
            Assert.Contains("505", asked);
            Assert.Null(LocalFileArt.Find("", "x", "y", CancellationToken.None, (_, _) => throw new InvalidOperationException("not asked"), home));
            Assert.True(LocalFileArt.InCloudFolder(Path.Combine(home, "Library", "CloudStorage", "Dropbox", "x.mp3"), home));
            Assert.False(LocalFileArt.InCloudFolder(Path.Combine(home, "Music", "x.mp3"), home));
        }
        finally { Directory.Delete(home, true); }
    }

    [Fact]
    public void ALookupPastItsDeadlineGivesUp()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => LocalFileArt.Find("505", "", "", cts.Token, (_, _) => ["/nonexistent.mp3"], "/tmp"));
    }

    private static MediaMonitor Monitor(Func<string, string, AlbumArt?> find, Action? asked = null) => new(NullLogger<MediaMonitor>.Instance)
    {
        AppPosition = _ => 0,
        LocalArtWanted = () => true,
        FindLocalArt = (title, artist, _, _) => { asked?.Invoke(); return find(title, artist); },
    };

    /// <summary>A reading of the stream, then one after the background lookup it started is done.</summary>
    private static async Task<MediaSnapshot> ReadSettled(MediaMonitor monitor, string json, DateTimeOffset at)
    {
        monitor.ReadMacSystemMedia(json, at);
        if (monitor.LocalArtLookup is { } lookup) await lookup.WaitAsync(TimeSpan.FromSeconds(5));
        return monitor.ReadMacSystemMedia(json, at).Item1!;
    }

    private const string Local505 = """{"title":"505","artist":"Arctic Monkeys","album":"Mix","bundleIdentifier":"com.spotify.client","duration":200,"elapsedTime":0,"playbackRate":1,"playing":true}""";

    [Fact]
    public async Task SpotifyWithoutArtworkShowsTheLocalFilesCoverOncePerTrack()
    {
        var asked = 0;
        var monitor = Monitor((title, artist) => title == "505" && artist == "Arctic Monkeys" ? new AlbumArt(Jpeg, "image/jpeg") : null, () => asked++);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(0, monitor.ReadMacSystemMedia(Local505, now).Item1!.ArtId); // a streamed song's cover may still come
        Assert.Null(monitor.LocalArtLookup);
        var first = await ReadSettled(monitor, Local505, now.AddSeconds(3));
        var again = monitor.ReadMacSystemMedia(Local505, now.AddSeconds(30)).Item1!;
        Assert.NotEqual(0, first.ArtId);
        Assert.Equal(first.ArtId, again.ArtId); // the same cover: the phone does not load it again
        Assert.Equal(Jpeg, monitor.Art!.Bytes);
        Assert.Equal(1, asked);

        // another song without a local file: no cover, and not the previous one's
        var other = await ReadSettled(monitor, Local505.Replace("505", "Other"), now.AddSeconds(31));
        Assert.Equal(0, other.ArtId);
        await ReadSettled(monitor, Local505.Replace("505", "Other"), now.AddSeconds(35));
        Assert.Null(monitor.Art);
    }

    [Fact]
    public void AStreamedSongWhoseCoverComesWithinTheGraceIsNeverSearchedFor()
    {
        var asked = 0;
        var monitor = Monitor((_, _) => new AlbumArt(Jpeg, "image/jpeg"), () => asked++);
        var now = DateTimeOffset.UtcNow;
        monitor.ReadMacSystemMedia(Local505, now);
        var withArt = monitor.ReadMacSystemMedia(Local505.Replace("\"playing\":true", "\"playing\":true,\"artworkData\":\"" + Convert.ToBase64String(Png) + "\""), now.AddSeconds(1)).Item1!;
        Assert.Equal(Png, monitor.Art!.Bytes);
        Assert.NotEqual(0, withArt.ArtId);
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task WithTheOptionOffNothingIsSearched()
    {
        var asked = 0;
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance) { AppPosition = _ => 0, FindLocalArt = (_, _, _, _) => { asked++; return null; } };
        var now = DateTimeOffset.UtcNow;
        monitor.ReadMacSystemMedia(Local505, now);
        await ReadSettled(monitor, Local505, now.AddSeconds(5));
        Assert.Equal(0, asked);
        Assert.Null(monitor.LocalArtLookup);
    }

    [Fact]
    public void TheOptionIsReadFromANowPlayingWidgetOnAnEnabledPage()
    {
        if (!OperatingSystem.IsMacOS()) return; // the lookup is macOS only
        AgentConfig Config(bool on, bool enabled) => new()
        {
            Pages = [new PageConfig { Id = "p", Enabled = enabled, Widgets = [new WidgetConfig { Id = "m", Type = "media", Options = new() { ["localFileArt"] = System.Text.Json.JsonSerializer.SerializeToElement(on) } }] }],
        };
        Assert.True(MediaMonitor.LocalArtWantedBy(Config(true, true)));
        Assert.False(MediaMonitor.LocalArtWantedBy(Config(false, true)));
        Assert.False(MediaMonitor.LocalArtWantedBy(Config(true, false)));
        Assert.False(MediaMonitor.LocalArtWantedBy(null));
    }

    [Fact]
    public async Task ANewTitleShownWithTheOldArtistForAMomentStillGetsItsCover()
    {
        var monitor = Monitor((title, artist) => title == "Blame" && artist == "Calvin Harris" ? new AlbumArt(Jpeg, "image/jpeg") : null);
        var mixed = Local505.Replace("505", "Blame");
        var now = DateTimeOffset.UtcNow;
        monitor.ReadMacSystemMedia(mixed, now);
        Assert.Equal(0, (await ReadSettled(monitor, mixed, now.AddSeconds(3))).ArtId);
        var right = mixed.Replace("Arctic Monkeys", "Calvin Harris");
        monitor.ReadMacSystemMedia(right, now.AddSeconds(4));
        Assert.NotEqual(0, (await ReadSettled(monitor, right, now.AddSeconds(7))).ArtId);
    }

    [Fact]
    public async Task TheAppleScriptReaderShowsEachLocalSongsOwnCover()
    {
        if (!OperatingSystem.IsMacOS()) return; // the AppleScript reader is macOS only
        var title = "505";
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ActivePollInterval = TimeSpan.FromMilliseconds(20),
            IdlePollInterval = TimeSpan.FromMilliseconds(20),
            LocalArtWanted = () => true,
            // Spotify through AppleScript: no artwork url for a local file
            ReadPlatform = () => (new MediaSnapshot("Spotify", Volatile.Read(ref title), "A", "B", true, 0, 1000, 0, true), ""),
            FindLocalArt = (t, _, _, _) => t == "505" ? new AlbumArt(Jpeg, "image/jpeg") : t == "Blame" ? new AlbumArt(Png, "image/png") : null,
        };
        // the published reading of this title, with this cover: not a count of polls (a poll may not have published yet)
        async Task WaitFor(string expected, byte[]? cover)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until)
            {
                if (monitor.Snapshot() is { } s && s.Title == expected && (cover is null ? monitor.Art is null : monitor.Art?.Bytes.SequenceEqual(cover) == true)) return;
                await Task.Delay(10);
            }
            Assert.Fail($"no reading of {expected} with the expected cover");
        }
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await WaitFor("505", Jpeg);
            Volatile.Write(ref title, "Blame"); // the next song, also without an url
            await WaitFor("Blame", Png);
            Volatile.Write(ref title, "No file");
            await WaitFor("No file", null);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public void OnlySpotifyWithoutArtworkLooksForALocalFile()
    {
        var asked = 0;
        var monitor = Monitor((_, _) => new AlbumArt(Jpeg, "image/jpeg"), () => asked++);
        var now = DateTimeOffset.UtcNow;
        monitor.ReadMacSystemMedia("""{"title":"T","bundleIdentifier":"com.apple.Safari","duration":200,"elapsedTime":0,"playbackRate":1}""", now);
        monitor.ReadMacSystemMedia("""{"title":"T","bundleIdentifier":"com.apple.Safari","duration":200,"elapsedTime":0,"playbackRate":1}""", now.AddSeconds(5));
        var published = Convert.ToBase64String(Png);
        var withArt = monitor.ReadMacSystemMedia("""{"title":"U","bundleIdentifier":"com.spotify.client","duration":200,"elapsedTime":0,"playbackRate":1,"artworkData":"%"}""".Replace("%", published), now);
        Assert.Equal(0, asked);
        Assert.Equal(Png, monitor.Art!.Bytes);
        Assert.NotEqual(0, withArt.Item1!.ArtId);
    }

    [Fact]
    public void AnUnusablePictureDoesNotHideAGoodOne()
    {
        byte[] junk = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
        // a front cover that is no image, then another picture: the other one
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 3, junk)), Frame(3, "APIC", Apic(0, 4, Jpeg))))!.Bytes);
        Assert.Equal(Jpeg, LocalFileArt.Embedded(Id3(3, Frame(3, "APIC", Apic(0, 4, junk)), Frame(3, "APIC", Apic(0, 4, Jpeg))))!.Bytes);
        byte[] Len(int n) => [(byte)(n >> 16), (byte)(n >> 8), (byte)n];
        byte[] Picture(int kind, byte[] data) => [.. Be32(kind), .. Be32(10), .. "image/jpeg"u8, .. Be32(0), .. new byte[16], .. Be32(data.Length), .. data];
        byte[] bad = Picture(3, junk), good = Picture(4, Png);
        byte[] flac = [.. "fLaC"u8, 0x06, .. Len(bad.Length), .. bad, 0x86, .. Len(good.Length), .. good];
        Assert.Equal(Png, LocalFileArt.Embedded(flac)!.Bytes);
    }

    [Fact]
    public async Task TheAppleScriptReaderFollowsTheOptionDuringASong()
    {
        if (!OperatingSystem.IsMacOS()) return; // the AppleScript reader is macOS only
        var wanted = false;
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance)
        {
            ActivePollInterval = TimeSpan.FromMilliseconds(20),
            IdlePollInterval = TimeSpan.FromMilliseconds(20),
            LocalArtWanted = () => Volatile.Read(ref wanted),
            ReadPlatform = () => (new MediaSnapshot("Spotify", "505", "A", "B", true, 0, 1000, 0, true), ""),
            FindLocalArt = (_, _, _, _) => new AlbumArt(Jpeg, "image/jpeg"),
        };
        async Task WaitFor(bool cover)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until)
            {
                if (monitor.Snapshot() is { Title: "505" } && (monitor.Art is not null) == cover) return;
                await Task.Delay(10);
            }
            Assert.Fail(cover ? "no cover after the option was turned on" : "a cover with the option off");
        }
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await WaitFor(false);
            await Task.Delay(100); // several polls with the option off: still none
            Assert.Null(monitor.Art);
            Volatile.Write(ref wanted, true);
            await WaitFor(true);
            Volatile.Write(ref wanted, false);
            await WaitFor(false);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }
}
