using System.Runtime.InteropServices;

namespace DaBtDynamicLock.Platform;

/// <summary>
/// Whether something fills the screen, and which check said so.
///
/// <see cref="Source"/> goes to the log: the answer comes either from Windows
/// itself or from measuring the window in front, and when the guard holds the
/// lock off with nobody there, the log has to tell which of the two was wrong.
/// </summary>
public readonly record struct FullScreenAnswer(bool Running, string? Source = null);

/// <summary>
/// Is something filling the whole screen right now - a video, a presentation,
/// a game?
///
/// Used by the guard that refuses to lock while the person is plainly at the
/// computer but not touching anything. Watching a film is the case the typing
/// guard cannot cover: nobody moves the mouse for twenty minutes, and the
/// phone in a pocket across the room is not proof that the chair is empty.
///
/// ⚠ A FAILED READING MEANS "no, nothing is full screen", so a broken check
/// can only ever lead to MORE locking, never to a computer left open. Same way
/// round as the idle time and the Wi-Fi network.
/// </summary>
public static class FullScreenApp
{
    public static Reading<FullScreenAnswer> Running()
    {
        // Windows already answers this for its own notifications, and it is the
        // answer that matches what the user means: it covers exclusive
        // full-screen games (D3D), presentation mode, and an ordinary window
        // blown up to fill the screen.
        int result = SHQueryUserNotificationState(out QUNS state);
        if (result != 0)
            return Reading<FullScreenAnswer>.Failed(new FullScreenAnswer(false),
                $"SHQueryUserNotificationState failed (0x{result:X8}) - "
                + "assuming nothing is full screen");

        switch (state)
        {
            case QUNS.Busy:
                return Said("Windows reports a full-screen app or presentation settings");
            case QUNS.RunningD3DFullScreen:
                return Said("Windows reports a full-screen game (D3D)");
            case QUNS.PresentationMode:
                return Said("Windows reports presentation mode");
            case QUNS.App:
                return Said("Windows reports a Store app in front");

            // The screen is locked or a screen saver is on. Not full screen,
            // and the loop pauses on a locked screen anyway.
            case QUNS.NotPresent:
                return new Reading<FullScreenAnswer>(new FullScreenAnswer(false));
        }

        // Windows says notifications are fine, which is not quite the same
        // question: a browser playing a video full screen has been seen to
        // answer that way. So the foreground window is measured against the
        // screen it is on.
        string? covering = ForegroundCoveringItsScreen();
        return covering is null
            ? new Reading<FullScreenAnswer>(new FullScreenAnswer(false))
            : Said($"the window in front (class {covering}) covers its screen");
    }

    private static Reading<FullScreenAnswer> Said(string source) =>
        new(new FullScreenAnswer(true, source));

    /// <summary>
    /// The class name of the window in front when it covers the whole of its
    /// monitor, otherwise null. The class name, not the title: it says which
    /// program it was, and the title can be anything the user has open.
    ///
    /// The desktop itself always covers the screen, so it is ruled out by class
    /// name - it is the one window that is full screen and means the opposite.
    /// </summary>
    private static string? ForegroundCoveringItsScreen()
    {
        nint window = GetForegroundWindow();
        if (window == 0)
            return null;

        var className = new System.Text.StringBuilder(64);
        string name = GetClassNameW(window, className, className.Capacity) > 0
            ? className.ToString() : "unknown";
        // Progman and WorkerW are the desktop; Shell_TrayWnd is the task
        // bar. All three fill a screen and none of them is somebody
        // watching something.
        if (name is "Progman" or "WorkerW" or "Shell_TrayWnd")
            return null;

        return ShapeOf(window) is WindowShape shape && CountsAsFullScreen(shape)
            ? name : null;
    }

    /// <summary>
    /// What the check needs to know about a window, read from Windows - or null
    /// when any part of it cannot be read, which then means "not full screen".
    /// Public so a test can read a window it made itself.
    /// </summary>
    public static WindowShape? ShapeOf(nint window)
    {
        if (!GetWindowRect(window, out Rect rect))
            return null;

        nint monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
        var info = new MonitorInfo { cbSize = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
            return null;

        // Every window carries some style - a caption, a border, WS_POPUP - so a
        // style of 0 can only be a failed reading (the window went in the
        // meantime), and a failed reading means "not full screen", as
        // everywhere in this class.
        int style = GetWindowLongW(window, GwlStyle);
        if (style == 0)
            return null;
        bool resizableFrame = (style & WsThickFrame) != 0;
        return new WindowShape(
            rect.Left, rect.Top, rect.Right, rect.Bottom,
            info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom,
            resizableFrame);
    }

    /// <summary>What the check needs to know about the window in front.</summary>
    public readonly record struct WindowShape(
        int Left, int Top, int Right, int Bottom,
        int MonitorLeft, int MonitorTop, int MonitorRight, int MonitorBottom,
        bool ResizableFrame);

    /// <summary>
    /// The decision itself, without asking Windows, so it can be tested over
    /// the shapes of windows measured on a real machine.
    /// </summary>
    public static bool CountsAsFullScreen(WindowShape w)
    {
        // ⚠ A window with a resizable frame is not full screen, maximised or not.
        // Comparing with the monitor alone was not enough: a monitor without a
        // task bar has a work area as big as the monitor, so a maximised editor
        // there covered it and held the lock off with nobody at the desk.
        // Measured: every maximised window tried (an editor, two browsers, a
        // word processor, a chat app) kept the frame; both browsers in full
        // screen had none. A window without the frame that is merely maximised
        // still counts - none was found, but it was not looked for everywhere.
        // Edge gone full screen from a maximised window still reports
        // "maximised", so that flag would not do.
        if (w.ResizableFrame)
            return false;

        // The MONITOR rectangle, not the work area: a window that merely fills
        // the space above the task bar is an ordinary maximised window, and a
        // maximised text editor is not something anybody is watching.
        return w.Left <= w.MonitorLeft
            && w.Top <= w.MonitorTop
            && w.Right >= w.MonitorRight
            && w.Bottom >= w.MonitorBottom;
    }

    private const int GwlStyle = -16;
    private const int WsThickFrame = 0x00040000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint hWnd, int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>What Windows thinks the user is doing.</summary>
    private enum QUNS
    {
        NotPresent = 1,
        Busy = 2,
        RunningD3DFullScreen = 3,
        PresentationMode = 4,
        AcceptsNotifications = 5,
        QuietTime = 6,
        App = 7,
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUNS state);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd,
        System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out Rect rect);

    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hWnd, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo info);
}
