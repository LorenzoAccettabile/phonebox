using PhoneBox.Agent;
using Xunit;

/// <summary>builtin:screens with one, two, three and more monitors, with and without DDC/CI.</summary>
public sealed class ScreenPowerTests
{
    private sealed class Native : IScreenNative
    {
        private readonly (string Monitor, string Screen, bool Ddc)[] _monitors;
        public readonly List<string> Calls = [];
        // monitors that refuse the next "on" writes
        public readonly HashSet<string> StayDark = [];
        // the physical monitors could not be looked up on the next "on": each screen answers under its own name
        public bool LookupFails;
        public readonly HashSet<string> Unplugged = [];
        public TimeSpan OffDelay, OnDelay;
        // the next "on" write only: these monitors refuse it, and it takes this long
        public readonly HashSet<string> DarkOnce = [];
        public TimeSpan OnDelayOnce;

        // one physical monitor per screen
        public Native(params bool[] ddc) : this(ddc.Select((ok, i) => (M(i + 1), S(i + 1), ok)).ToArray()) { }
        public Native((string Monitor, string Screen, bool Ddc)[] monitors) => _monitors = monitors;

        public IReadOnlyList<(string Monitor, string Screen, bool Ddc)> Power(bool on)
        {
            string[] dark = [];
            var delay = on ? OnDelay : OffDelay;
            if (on)
                lock (Calls)
                {
                    (dark, delay) = ([.. DarkOnce], OnDelayOnce > TimeSpan.Zero ? OnDelayOnce : delay);
                    DarkOnce.Clear();
                    OnDelayOnce = TimeSpan.Zero;
                }
            Thread.Sleep(delay);
            lock (Calls)
            {
                Calls.Add(on ? "power on" : "power off");
                if (on && LookupFails) return _monitors.Select(m => m.Screen).Distinct().Select(sc => (sc, sc, false)).ToArray();
                return _monitors.Where(m => !Unplugged.Contains(m.Screen))
                    .Select(m => (m.Monitor, m.Screen, m.Ddc && !(on && (StayDark.Contains(m.Monitor) || dark.Contains(m.Monitor))))).ToArray();
            }
        }
        public void Cover(IReadOnlyList<string> devices) { lock (Calls) Calls.Add("cover " + string.Join(",", devices.Select(d => d[^1]))); }
        public void Uncover() { lock (Calls) Calls.Add("uncover"); }
        public void DisplayOff() { lock (Calls) Calls.Add("display off"); }
        public void DisplayOn() { lock (Calls) Calls.Add("display on"); }
        public string[] Seen() { lock (Calls) return [.. Calls]; }
    }

    private static string S(int screen) => $@"\\.\DISPLAY{screen}";
    private static string M(int screen, int monitor = 0) => $"{S(screen)}#{monitor}";

    // the user never touches the computer unless a test says so
    private static ScreenPower Screens(Native native, Func<double>? idle = null) =>
        new(native, idle ?? (() => 3600), TimeSpan.FromMilliseconds(10));

    [Theory]
    [InlineData(new[] { true })]
    [InlineData(new[] { true, true })]
    [InlineData(new[] { true, true, true })]
    [InlineData(new[] { true, true, true, true, true })]
    public void MonitorsWithDdcAreSwitchedAtTheMonitorOnly(bool[] ddc)
    {
        var native = new Native(ddc);
        var screens = Screens(native);

        screens.Toggle();
        Assert.True(screens.Off);
        screens.Toggle();

        Assert.False(screens.Off);
        Assert.Equal(["power off", "power on"], native.Seen());
    }

    [Theory]
    [InlineData(new[] { true, false }, "cover 2")]
    [InlineData(new[] { false, true, true }, "cover 1")]
    [InlineData(new[] { true, false, false }, "cover 2,3")]
    [InlineData(new[] { false, true, false, true }, "cover 1,3")]
    public void MonitorsWithoutDdcAreCoveredWhenAnotherTookIt(bool[] ddc, string cover)
    {
        var native = new Native(ddc);
        var screens = Screens(native);

        screens.Toggle();
        screens.Toggle();

        Assert.Equal(["power off", cover, "power on", "uncover"], native.Seen());
    }

    [Theory]
    [InlineData(new bool[0])]
    [InlineData(new[] { false })]
    [InlineData(new[] { false, false })]
    [InlineData(new[] { false, false, false })]
    public void WithoutAnyDdcWindowsTurnsTheDisplaysOff(bool[] ddc)
    {
        var native = new Native(ddc);
        var screens = Screens(native);

        screens.Toggle();
        screens.Toggle();

        Assert.Equal(["power off", "display off", "power on", "display on"], native.Seen());
    }

    [Fact]
    public async Task InputOnTheComputerTurnsThemBackOn()
    {
        var native = new Native(true, false);
        var idle = 3600.0;
        var screens = Screens(native, () => Volatile.Read(ref idle));

        screens.Toggle();
        await Task.Delay(1300);
        Volatile.Write(ref idle, 0);
        await Until(() => !screens.Off);

        Assert.Equal(["power off", "cover 2", "power on", "uncover"], native.Seen());
    }

    [Fact]
    public async Task InputRightAfterTheKeyIsNotTheUserComingBack()
    {
        var native = new Native(true);
        var screens = Screens(native, () => 0);

        var started = System.Diagnostics.Stopwatch.StartNew();
        screens.Toggle();
        await Task.Delay(300);

        // input inside the 1 s slack must not wake them; a runner that stalled past it proves nothing either way
        if (started.Elapsed < TimeSpan.FromSeconds(0.9)) Assert.True(screens.Off);
    }

    [Fact]
    public async Task WindowsWokeTheDisplaysItselfSoTheyAreNotWokenAgain()
    {
        var native = new Native(false, false);
        var idle = 3600.0;
        var screens = Screens(native, () => Volatile.Read(ref idle));

        screens.Toggle();
        await Task.Delay(1300);
        Volatile.Write(ref idle, 0);
        await Until(() => !screens.Off);

        Assert.Equal(["power off", "display off", "power on"], native.Seen());
    }

    [Fact]
    public async Task AfterTheKeyTurnsThemOnInputChangesNothing()
    {
        var native = new Native(true);
        var idle = 3600.0;
        var screens = Screens(native, () => Volatile.Read(ref idle));

        screens.Toggle();
        screens.Toggle();
        Volatile.Write(ref idle, 0);
        await Task.Delay(1300);

        Assert.False(screens.Off);
        Assert.Equal(["power off", "power on"], native.Seen());
    }

    [Fact]
    public void AMonitorThatDoesNotWakeKeepsTheScreensOffForTheNextTap()
    {
        var native = new Native(true, true, false);
        var screens = Screens(native);
        screens.Toggle();
        native.StayDark.Add(M(2));

        var error = Assert.Throws<InvalidOperationException>(screens.Toggle).Message;
        Assert.Contains("DISPLAY2", error);
        Assert.DoesNotContain("DISPLAY3", error); // never switched by DDC/CI, so not expected to answer
        Assert.True(screens.Off);

        native.StayDark.Clear();
        screens.Toggle();
        Assert.False(screens.Off);
        Assert.Equal(["power off", "cover 3", "power on", "uncover", "power on"], native.Seen());
    }

    [Fact]
    public async Task AMonitorThatDoesNotWakeOnInputIsTriedAgainAtTheNextInput()
    {
        var native = new Native(true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var inputAt = double.MaxValue;
        double Idle() => clock.Elapsed.TotalSeconds > Volatile.Read(ref inputAt) ? clock.Elapsed.TotalSeconds - Volatile.Read(ref inputAt) : 3600;
        void Input() => Volatile.Write(ref inputAt, clock.Elapsed.TotalSeconds);
        var screens = Screens(native, Idle);
        screens.Toggle();
        native.StayDark.Add(M(1));
        await Task.Delay(1300);
        Input();
        await Until(() => native.Seen().Length == 2);
        await Task.Delay(300);
        // the input that led to the failed try is not used again
        Assert.True(screens.Off);
        Assert.Equal(2, native.Seen().Length);

        native.StayDark.Clear();
        Input();
        await Until(() => !screens.Off);
        Assert.Equal(["power off", "power on", "power on"], native.Seen());
    }

    [Fact]
    public async Task TheGracePeriodCountsFromTheTapNotFromTheEndOfTheSlowWrites()
    {
        var tap = System.Diagnostics.Stopwatch.StartNew();
        // the user comes back 1.2 s after the tap, while the writes take 1.5 s
        double Idle() => tap.Elapsed.TotalSeconds > 1.2 ? tap.Elapsed.TotalSeconds - 1.2 : 3600;
        var screens = new ScreenPower(new Native(true) { OffDelay = TimeSpan.FromMilliseconds(1500) }, Idle, TimeSpan.FromMilliseconds(10));

        screens.Toggle();
        await Until(() => !screens.Off);
    }

    [Fact]
    public async Task InputDuringAFailedWakeIsUsedForTheNextTry()
    {
        var native = new Native(true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var inputAt = double.MaxValue;
        double Idle() => clock.Elapsed.TotalSeconds > Volatile.Read(ref inputAt) ? clock.Elapsed.TotalSeconds - Volatile.Read(ref inputAt) : 3600;
        var screens = new ScreenPower(native, Idle, TimeSpan.FromMilliseconds(10));
        screens.Toggle();

        // the tap on takes 1.5 s and fails; the user moves the mouse 0.6 s into it, and the next try works
        native.DarkOnce.Add(M(1));
        native.OnDelayOnce = TimeSpan.FromMilliseconds(1500);
        Volatile.Write(ref inputAt, clock.Elapsed.TotalSeconds + 0.6);
        Assert.Throws<InvalidOperationException>(screens.Toggle);

        await Until(() => !screens.Off);
        Assert.Equal(["power off", "power on", "power on"], native.Seen());
    }

    [Fact]
    public void AMonitorThatCouldNotBeLookedUpOnWakeIsStillOff()
    {
        var native = new Native(true, true);
        var screens = Screens(native);
        screens.Toggle();
        native.LookupFails = true;

        var error = Assert.Throws<InvalidOperationException>(screens.Toggle).Message;
        Assert.Contains("DISPLAY1", error);
        Assert.Contains("DISPLAY2", error);
        Assert.True(screens.Off);

        native.LookupFails = false;
        screens.Toggle();
        Assert.False(screens.Off);
    }

    [Fact]
    public void AScreenUnpluggedWhileOffDoesNotKeepTheKeyOff()
    {
        var native = new Native(true, true);
        var screens = Screens(native);
        screens.Toggle();
        native.Unplugged.Add(S(2));

        screens.Toggle();
        Assert.False(screens.Off);
    }

    [Fact]
    public void AMirroredScreenIsCoveredAndItsMonitorThatTookDdcIsCheckedOnWake()
    {
        // DISPLAY1 shows on two monitors, only the first answers DDC/CI; DISPLAY2 answers
        var native = new Native([(M(1, 0), S(1), true), (M(1, 1), S(1), false), (M(2), S(2), true)]);
        var screens = Screens(native);
        screens.Toggle();
        native.StayDark.Add(M(1, 0));

        Assert.Contains("DISPLAY1", Assert.Throws<InvalidOperationException>(screens.Toggle).Message);
        Assert.True(screens.Off);
        Assert.Equal(["power off", "cover 1", "power on", "uncover"], native.Seen());
    }

    [Theory]
    [InlineData("builtin:screens")]
    [InlineData("builtin:mute")]
    [InlineData("builtin:phone-mic")]
    public void SavingDropsAStateKeyOrOffActionLeftFromAnotherCommand(string cmd)
    {
        var dir = Directory.CreateTempSubdirectory("pb-screens-").FullName;
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            Assert.Null(store.Save($$"""{ "shortcuts": [ { "id": "s", "label": "Key", "cmd": "{{cmd}}", "toggle": true, "stateKey": "lamp", "offCmd": "notepad.exe", "offArgs": "x" } ] }"""));
            var key = store.Get().Shortcuts.Single();
            Assert.Null(key.StateKey);
            Assert.Null(key.OffCmd);
            Assert.Null(key.OffArgs);
            Assert.True(Shortcuts.HasOwnState(key.Cmd));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ElsewhereTheKeySaysSo()
    {
        var screens = new ScreenPower(null);
        Assert.False(screens.Supported);
        Assert.Contains("Windows", Assert.Throws<InvalidOperationException>(screens.Toggle).Message);
    }

    [Fact]
    public void TheKeyIsAnOnOffKeyLitWhileTheScreensAreOn()
    {
        var before = Shortcuts.Screens;
        try
        {
            var screens = Shortcuts.Screens = Screens(new Native(true));
            var key = new Shortcut { Id = "screens", Label = "Screens", Cmd = "builtin:screens" };
            Assert.True(Shortcuts.State(key, null, null));
            screens.Toggle();
            Assert.False(Shortcuts.State(key, null, null));
            screens.Toggle();

            Shortcuts.Screens = new ScreenPower(null);
            Assert.Null(Shortcuts.State(key, null, null));
        }
        finally { Shortcuts.Screens = before; }
    }

    [Fact]
    public void AnUncoverBeforeTheCoversAreMadeKeepsThemHidden()
    {
        var rounds = new CoverRounds<object>();
        var round = rounds.Begin(out _);
        rounds.Begin(out var host);
        Assert.Null(host);

        var shown = false;
        Assert.False(rounds.Claim(round, new object(), () => shown = true));
        Assert.False(shown);
        rounds.Begin(out host);
        Assert.Null(host);
    }

    [Fact]
    public void ShownCoversAreClosedByTheNextCoverOrUncover()
    {
        var rounds = new CoverRounds<object>();
        var first = new object();
        Assert.True(rounds.Claim(rounds.Begin(out _), first, () => { }));

        var second = rounds.Begin(out var old);
        Assert.Same(first, old);
        // the first round's thread can no longer show anything
        Assert.False(rounds.Claim(second - 1, new object(), () => { }));
        Assert.True(rounds.Claim(second, new object(), () => { }));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
