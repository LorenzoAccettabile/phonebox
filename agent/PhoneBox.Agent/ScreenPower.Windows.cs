#if WINDOWS
using System.Windows.Forms;

namespace PhoneBox.Agent;

internal sealed class WindowsScreenNative : IScreenNative
{
    private readonly CoverRounds<Form> _rounds = new();

    public IReadOnlyList<(string Monitor, string Screen, bool Ddc)> Power(bool on) =>
        Screen.AllScreens.SelectMany(s => WindowsDeckNative.Power(s, on) is { Length: > 0 } results
            ? results.Select((ok, i) => ($"{s.DeviceName}#{i}", s.DeviceName, ok))
            : [(s.DeviceName, s.DeviceName, false)]).ToArray();

    // a black window stands in for a monitor without DDC/CI, which stays lit but shows nothing
    public void Cover(IReadOnlyList<string> devices)
    {
        var round = _rounds.Begin(out var old);
        Exit(old);
        var screens = Screen.AllScreens.Where(s => devices.Contains(s.DeviceName)).ToArray();
        if (screens.Length == 0) return;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var forms = screens.Select(s => new Form
            {
                FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black, TopMost = true, ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Bounds = s.Bounds,
            }).ToArray();
            if (!_rounds.Claim(round, forms[0], () => { foreach (var form in forms) form.Show(); }))
            {
                foreach (var form in forms) form.Dispose();
                ready.Set();
                return;
            }
            ready.Set();
            Application.Run();
            foreach (var form in forms) form.Dispose();
        }) { IsBackground = true, Name = "screen covers" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    public void Uncover()
    {
        _rounds.Begin(out var old);
        Exit(old);
    }

    private static void Exit(Form? host)
    {
        if (host is not null)
            try { host.BeginInvoke(Application.ExitThread); } catch (InvalidOperationException) { }
    }

    public void DisplayOff() => Shortcuts.MonitorPower(2);

    public void DisplayOn()
    {
        Shortcuts.MonitorPower(-1);
        // SC_MONITORPOWER -1 is ignored on some PCs; input always wakes the display
        KeySender.NudgeInput();
    }
}
#endif
