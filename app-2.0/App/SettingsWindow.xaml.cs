using DaBtDynamicLock.Core;
using DaBtDynamicLock.Engine;
using DaBtDynamicLock.Platform;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using WinRT.Interop;

namespace DaBtDynamicLock.App;

/// <summary>
/// The settings window: one page per topic, the signal monitor first.
///
/// Everything is saved the moment it is flipped, the way the shipped version
/// does it - there is no OK button to forget to press. The values offered are
/// the same ones 1.5 offers, so a settings file written by either version still
/// makes sense to the other.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    // Asked for in DIPs and scaled by the monitor DPI, like every other window
    // here. The minimum comes from what the window HOLDS - 212 for the
    // navigation, 640 for the widest page, and the padding around both - rather
    // than from a guess, so the content cannot end up cut off with no way to
    // reach it.
    // 920 = 212 for the navigation + 640 for the widest a page ever gets + the
    // padding around both. Wider than that only adds empty space to the right,
    // because the pages stop growing at 640.
    private const int WidthDip = 920;
    private const int HeightDip = 700;

    // The smallest it may be shrunk to. 900 DIP, because
    // the chart is the page that matters and a narrow one says nothing, so the
    // window is not allowed to be squeezed below a width that can show it.
    private const int MinWidthDip = 900;
    private const int MinHeightDip = 520;

    /// <summary>
    /// The widest a settings page gets - the "640" in the sums above. A line of
    /// text stretched across a wide monitor is hard to read; the chart page
    /// has no such ceiling.
    /// </summary>
    private const double SettingsColumnDip = 640;

    // The values themselves live in Choices, because the tray menu offers the
    // same settings and two lists of the same numbers would drift apart.
    // They are the ones 1.5 offered, value for value (its settings cards): a settings file one version writes and the other
    // cannot show would be the price of inventing new ones.
    private static double[] SilenceChoices => Choices.Silence;
    private static double[] RangeChoices => Choices.Range;
    private static int[] CountdownChoices => Choices.Countdown;
    private static int[] PositionChoices => Choices.Position;
    private static int[] WarnChoices => Choices.Warn;

    private static readonly TimeSpan ShortPause = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LongPause = TimeSpan.FromHours(1);

    /// <summary>One entry of a drop-down: what it says and what it means.</summary>
    private sealed record Choice(string Label, double? Value);

    private readonly IAppHost _host;

    /// <summary>
    /// True while the window is filling its own controls in. Every control
    /// raises its change event when it is set from code exactly as it does when
    /// a person moves it, and acting on that would save settings nobody touched.
    /// </summary>
    private bool _filling;

    public nint Handle { get; }
    public bool IsShown { get; private set; }

    public SettingsWindow(IAppHost host)
    {
        _host = host;
        InitializeComponent();

        // Every settings page as wide as the space there is, up to one column
        // width - decided here, once, for all of them. A ceiling on each page
        // (MaxWidth with Left) let the page shrink to its own content, so the
        // cards came out 594, 603 and 629 DIP wide on the three pages and
        // jumped at every switch.
        Pages.SizeChanged += (_, e) =>
        {
            double width = Math.Min(e.NewSize.Width, SettingsColumnDip);
            foreach (var page in new FrameworkElement[] { PagePhone, PageLocking, PageApp })
                page.Width = width;
        };

        Handle = WindowNative.GetWindowHandle(this);
        Title = AppInfo.Name;

        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.IsResizable = true;
        presenter.IsMaximizable = true;
        presenter.PreferredMinimumWidth = MinWidthDip;
        presenter.PreferredMinimumHeight = MinHeightDip;

        PaintTitleBar();
        WindowLayout.SetWindowIcon(Handle);

        // Hidden rather than destroyed, so reopening is instant and the page
        // last looked at is still the one showing.
        AppWindow.Closing += (_, e) => { e.Cancel = true; HideWindow(); };

        // Filled once: the languages on offer do not change while running, and
        // their names are never translated.
        LanguageChoice.ItemsSource = Texts.Languages;

        ApplyTexts();
        Nav.SelectedIndex = 0;
    }

    private void PaintTitleBar() => WindowLayout.PaintTitleBar(AppWindow, Root);

    // ------------------------------------------------------------- showing

    /// <summary>Shows the window, centred on the primary screen, filled in.</summary>
    public void ShowWindow()
    {
        Refresh();

        if (!IsShown)
        {
            var (x, y, w, h) = Placement();
            AppWindow.MoveAndResize(new RectInt32(x, y, w, h));

            // Maximised AFTER the size is set, not instead of it: the size
            // above is what the window goes back to when it is un-maximised.
            // Never in a picture run - see Placement.
            if (_host.Settings.WindowMaximized && !_host.TakingPictures
                && AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.Maximize();
        }

        AppWindow.Show(true);
        // Without this it can open behind whatever had focus.
        Native.SetForegroundWindow(Handle);
        IsShown = true;
    }

    public void HideWindow()
    {
        RememberSize();
        IsShown = false;
        AppWindow.Hide();
    }

    /// <summary>
    /// Keeps the size the window was left at, so reopening it does not undo
    /// what the person did to it.
    ///
    /// ⚠ A MAXIMISED window's size is never stored as the ordinary one. Windows
    /// reports the full screen while it is maximised, and storing that would
    /// make the restored window fill the screen too - the maximise button would
    /// then do nothing visible. Only the flag is kept, and the last size the
    /// window had before it was maximised stays as it was.
    /// </summary>
    private void RememberSize()
    {
        // ⚠ Never from a run with nobody at the keyboard. The picture run
        // opens and closes this window a dozen times, and on 20.09.2026 it
        // saved "maximised" - so the NEXT picture run opened maximised and
        // PrintWindow drew all nine screenshots black. A size is only a size
        // the user chose when a user was there to choose it.
        if (_host.TakingPictures)
            return;

        if (AppWindow.Presenter is not OverlappedPresenter presenter)
            return;

        var state = presenter.State;
        // Minimised says nothing about how big the window should open: it is
        // not a size the person chose.
        if (state == OverlappedPresenterState.Minimized)
            return;

        var cfg = _host.Settings;
        bool maximised = state == OverlappedPresenterState.Maximized;
        cfg.WindowMaximized = maximised;

        if (!maximised)
        {
            // Back into DIPs, the unit the stored numbers and the minimum are
            // in - AppWindow counts in physical pixels, so a window sized on a
            // 150 % display would otherwise reopen half as big again.
            double scale = WindowLayout.ScaleOf(Handle);
            cfg.WindowWidth = (int)Math.Round(AppWindow.Size.Width / scale);
            cfg.WindowHeight = (int)Math.Round(AppWindow.Size.Height / scale);
        }

        _host.SaveSettings();
    }

    /// <summary>
    /// The language changed - every fixed label has to be written again.
    ///
    /// Refresh() alone is NOT enough: it fills in values, not labels, so the
    /// window would keep the language it was built in. Measured, and it showed
    /// up as an English picture of an entirely Czech window.
    /// </summary>
    public void LanguageChanged()
    {
        ApplyTexts();
        Refresh();
    }

    /// <summary>Refreshes only when somebody is actually looking at it.</summary>
    public void RefreshIfShown()
    {
        if (IsShown)
            Refresh();
    }

    /// <summary>How many pages there are - what the picture run walks through.</summary>
    internal int PageCount => Nav.Items.Count;

    /// <summary>Switches to a page by position, for the picture run.</summary>
    internal void ShowPage(int index) => Nav.SelectedIndex = index;

    /// <summary>
    /// Whether this page is taller than the window. A page that only gets
    /// photographed down to the bottom edge is a page whose lower half nobody
    /// ever looks at - which is how a card added at the end escapes review.
    /// </summary>
    internal bool PageScrolls => PagesScroller.ScrollableHeight > 1;

    /// <summary>Scrolls the page for the picture run, and back again.</summary>
    internal void ScrollPage(bool toBottom) => PagesScroller.ChangeView(
        null, toBottom ? PagesScroller.ScrollableHeight : 0, null, true);

    /// <summary>
    /// The page showing, by its key rather than its label - so the picture
    /// files are named the same in both languages and can be compared.
    /// </summary>
    internal string PageName =>
        (Nav.SelectedItem as FrameworkElement)?.Tag as string ?? "page";

    /// <summary>
    /// How wide the settings page on show is, in DIP; null on the chart page,
    /// which takes the whole width on purpose. The picture run compares it
    /// across the pages: the cards came out a different width on every page
    /// twice, each time because the width followed the page's own content.
    /// </summary>
    internal double? SettingsPageWidth =>
        new FrameworkElement[] { PagePhone, PageLocking, PageApp }
            .FirstOrDefault(p => p.Visibility == Visibility.Visible)?.ActualWidth;

    /// <summary>
    /// Where and how big the window opens: the size it was left at, or the one
    /// it was designed for when nobody has resized it yet.
    ///
    /// Never smaller than the minimum, whatever the settings file says - a
    /// hand-edited or older file must not be able to produce a window that
    /// cannot show its own content.
    /// </summary>
    private (int X, int Y, int W, int H) Placement()
    {
        // The pictures are taken at the designed size, always: a screenshot
        // run that inherited whatever size somebody left the window at would
        // give a different image every time, and the whole point of the
        // fingerprints is that an unchanged screen looks unchanged.
        if (_host.TakingPictures)
            return WindowLayout.Centred(WidthDip, HeightDip);

        var cfg = _host.Settings;
        int w = cfg.WindowWidth > 0 ? Math.Max(cfg.WindowWidth, MinWidthDip) : WidthDip;
        int h = cfg.WindowHeight > 0 ? Math.Max(cfg.WindowHeight, MinHeightDip) : HeightDip;
        return WindowLayout.Centred(w, h);
    }

    // --------------------------------------------------------------- texts

    /// <summary>
    /// Every fixed label in the window, in one place.
    ///
    /// The XAML deliberately carries no text at all: with one place to fill
    /// them all in, a label that gets forgotten shows up EMPTY in the pictures
    /// instead of quietly staying in the language it was written in. The
    /// shipped version rebuilds its entire window on a language switch for the
    /// same reason - it could not trust itself to remember every label.
    /// </summary>
    private void ApplyTexts()
    {
        _filling = true;
        try
        {
            AppName.Text = AppInfo.Name;
            NavFoot.Text = Texts.Get("app_version", AppInfo.Version);

            NavSignal.Text = Texts.Get("nav_signal");
            NavPhone.Text = Texts.Get("nav_phone");
            NavLocking.Text = Texts.Get("nav_locking");
            NavApp.Text = Texts.Get("nav_app");

            TitleSignal.Text = Texts.Get("nav_signal");
            TitlePhone.Text = Texts.Get("nav_phone");
            ChartTitle.Text = Texts.Get("chart_title");
            // The legend is drawn, not written: BuildLegend() puts it together
            // from the chart's own brushes, and DrawChart() calls it. Setting
            // the language rebuilds it there.
            BuildRangeButtons();
            TitleLocking.Text = Texts.Get("nav_locking");
            TitleApp.Text = Texts.Get("nav_app");

            // phone
            CardPhone.Text = Texts.Get("card_phone");
            CardPhoneHint.Text = Texts.Get("card_phone_hint");
            CardGone.Text = Texts.Get("card_gone");
            CardGoneHint.Text = Texts.Get("card_gone_hint");

            // locking
            SwActive.Text = Texts.Get("sw_active");
            SwActiveHint.Text = Texts.Get("sw_active_hint");
            GroupWhen.Text = Texts.Get("group_when");
            LblSilence.Text = Texts.Get("lbl_silence");
            LblRange.Text = Texts.Get("lbl_range");
            LblRangeHint.Text = Texts.Get("lbl_range_hint");
            CardHoldOff.Text = Texts.Get("card_hold_off");
            SwIdleGuard.Text = Texts.Get("sw_idle_guard");
            SwFullScreen.Text = Texts.Get("sw_fullscreen");
            GroupCountdown.Text = Texts.Get("group_countdown");
            LblCountdown.Text = Texts.Get("lbl_countdown");
            LblCountdownHint.Text = Texts.Get("lbl_countdown_hint");
            LblPosition.Text = Texts.Get("lbl_position");
            SwPrimaryOnly.Text = Texts.Get("sw_primary_only");
            SwPrimaryOnlyHint.Text = Texts.Get("sw_primary_only_hint");
            CardPause.Text = Texts.Get("card_pause");
            CardPauseHint.Text = Texts.Get("card_pause_hint");

            // networks
            SwTrusted.Text = Texts.Get("sw_trusted");
            SwTrustedHint.Text = Texts.Get("sw_trusted_hint");
            CardNetworks.Text = Texts.Get("card_networks");
            CardNetworksHint.Text = Texts.Get("card_networks_hint");

            // app
            LblLanguage.Text = Texts.Get("lbl_language");
            SwAutostart.Text = Texts.Get("sw_autostart");
            SwAutostartHint.Text = Texts.Get("sw_autostart_hint");
            SwLog.Text = Texts.Get("sw_log");
            SwLogHint.Text = Texts.Get("sw_log_hint");
            LblFolder.Text = Texts.Get("lbl_folder");
            FolderPath.Text = _host.DataFolder;
            OpenFolder.Content = Texts.Get("act_open_folder");
            LblVersion.Text = Texts.Get("lbl_version", AppInfo.Version);
            UpdatesLink.Content = Texts.Get("link_updates");
            ProjectLink.Content = Texts.Get("link_project");
            ManualLink.Content = Texts.Get("link_manual");
            PhoneAppLink.Content = Texts.Get("link_phone_app");
            QuitButton.Content = Texts.Get("btn_quit");

            FillChoices();
        }
        finally
        {
            _filling = false;
        }

        // The lists carry translated text, so what is drawn no longer matches
        // the language: they are forced to redraw rather than left waiting for
        // their contents to change.
        DeviceList.Tag = null;
        NetworkList.Tag = null;
    }

    /// <summary>
    /// Rebuilds the drop-downs. Their entries are translated, so this runs
    /// again on a language switch; the selected VALUE is put back by Refresh().
    /// </summary>
    private void FillChoices()
    {
        Silence.ItemsSource = SilenceChoices
            .Select(s => new Choice(Choices.SilenceLabel(s), s)).ToList();

        Range.ItemsSource = new[] { new Choice(Texts.Get("opt_range_max"), (double?)null) }
            .Concat(RangeChoices.Select(v => new Choice(RangeLabel(v), v))).ToList();

        CountdownFrom.ItemsSource = CountdownChoices
            .Select(s => new Choice(Choices.CountdownLabel(s), (double?)s)).ToList();

        Position.ItemsSource = PositionChoices
            .Select(p => new Choice(Texts.Get("opt_from_top", p), (double?)p)).ToList();

        WarnAfter.ItemsSource = WarnChoices
            .Select(m => new Choice(Choices.WarnLabel(m), (double?)m)).ToList();

        Pause.ItemsSource = PauseChoices
            .Select(m => new Choice(Choices.PauseLabel(m), (double?)m)).ToList();
    }

    private static double[] PauseChoices => Choices.Pause;

    private static string RangeLabel(double v) => Choices.RangeLabel(v);

    // -------------------------------------------------------------- filling

    /// <summary>Puts the live state and the saved settings into the controls.</summary>
    public void Refresh()
    {
        _filling = true;
        try
        {
            var cfg = _host.Settings;

            Select(Silence, cfg.SilenceSeconds);
            Select(Range, cfg.RssiThreshold);
            Select(CountdownFrom, cfg.Countdown ? cfg.CountdownFromSeconds : 0);
            Select(Position, Math.Round(cfg.CountdownVertical * 100));
            Select(WarnAfter, cfg.AlertNoSignalMinutes);
            FillPause();

            Active.IsOn = cfg.Active;
            IdleGuard.IsOn = cfg.IdleGuard;
            FullScreenGuard.IsOn = cfg.FullScreenGuard;
            PrimaryOnly.IsOn = cfg.CountdownPrimaryOnly;
            TrustedOn.IsOn = cfg.TrustedNetworkPause;
            LogOn.IsOn = cfg.Log;
            // Read from Windows, not from the settings file: the logon task can
            // be removed in Task Scheduler, and a remembered "on" would then be
            // a promise the app cannot keep. The answer is cached for half a
            // minute inside Autostart, so this costs nothing per tick.
            AutostartOn.IsOn = _host.AutostartOn();

            MarkLanguage();
            FillDevices(cfg);
            FillNetworks(cfg);

            // Only while its page is showing: redrawing a chart nobody is
            // looking at is work for nothing. And not on every tick - see
            // ChartDue.
            if (PageSignal.Visibility == Visibility.Visible && ChartDue())
                DrawChart();
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>
    /// The pause card. The drop-down keeps what was CHOSEN; the line under it
    /// says what is actually left, which is a different question - the pause
    /// runs down by itself and can also be started from the tray.
    /// </summary>
    private void FillPause()
    {
        double left = _host.Watch.PauseLeft;

        // Whole minutes and never rounded up: "1 min left" with forty seconds
        // to go is a promise the app cannot keep, so under a minute says so in
        // words instead.
        PauseLeft.Text = left > 60
            ? Texts.Get("lbl_pause_left", (int)(left / 60))
            : left > 0 ? Texts.Get("lbl_pause_last") : "";

        if (left <= 0)
        {
            // Also when nothing is chosen yet: an empty box says nothing at
            // all, and the honest answer to "how long is it paused for" when
            // it is not paused is "not paused".
            Select(Pause, 0);
            return;
        }

        // Paused, but from the tray menu rather than from here - so the
        // list has nothing chosen. The shortest offered length that covers what
        // is left is the closest true thing it can say.
        if (Chosen(Pause) is not double chosen || chosen <= 0)
            Select(Pause, PauseChoices.FirstOrDefault(m => m > 0 && m * 60 >= left,
                PauseChoices[^1]));
    }


    private static bool IsTrusted(Settings cfg, WifiConnection here) =>
        cfg.TrustedNetworks.Any(n => n.Ssid == here.Ssid && n.Bssid == here.Bssid);

    /// <summary>Shows which language is in use in the drop-down.</summary>
    private void MarkLanguage() =>
        LanguageChoice.SelectedItem =
            Texts.Languages.FirstOrDefault(l => l.Code == Texts.Language)
            ?? Texts.Languages[0];

    // ------------------------------------------------------- device list

    /// <summary>
    /// The devices heard recently, with the watched one ticked.
    ///
    /// Redrawn only when the list actually changes - it refreshes twice a
    /// second, and rebuilding it every time would fight anybody trying to click
    /// it. WHAT IS DRAWN is remembered ON the panel: a signature kept in a
    /// field beside it once outlived the rows it described, and the list then
    /// never redrew again.
    /// </summary>
    private void FillDevices(Settings cfg)
    {
        var rows = _host.NearbyDevices()
            .Select(d => (d.Name, Label: DeviceLabel(d))).ToList();

        // The watched device belongs on the list even when it cannot be heard
        // right now - otherwise the one row that matters disappears the moment
        // the phone goes quiet, which is exactly when somebody comes looking.
        if (cfg.Target.Length > 0 && !rows.Any(r => r.Name == cfg.Target))
            rows.Insert(0, (cfg.Target, Texts.Get("dev_not_heard", cfg.Target)));

        string signature = string.Join("\n", rows.Select(r => r.Label));
        if ((string?)DeviceList.Tag == signature)
        {
            // Nothing changed on screen, but the tick still has to follow the
            // settings: the target can be changed from somewhere else.
            foreach (var button in DeviceList.Children.OfType<RadioButton>())
                button.IsChecked = (string?)button.Tag == cfg.Target;
            return;
        }
        DeviceList.Tag = signature;

        DeviceList.Children.Clear();
        if (rows.Count == 0)
        {
            DeviceList.Children.Add(Note("dev_none_heard"));
            return;
        }

        foreach (var (name, label) in rows)
        {
            var button = new RadioButton
            {
                Content = label,
                Tag = name,
                IsChecked = name == cfg.Target,
                GroupName = "watched",
                MinWidth = 0,
            };
            button.Checked += OnDeviceChosen;
            DeviceList.Children.Add(button);
        }
    }

    private static string DeviceLabel(NearbyDevice d) =>
        // A reading a minute old shown as a plain number reads as "the phone is
        // right here" when the phone is actually off. It carries its age.
        d.AgeSeconds >= 5
            ? Texts.Get("dev_last_heard", d.Name, (int)d.AgeSeconds)
            : Texts.Get("dev_dbm", d.Name, d.Rssi);

    // ------------------------------------------------------ network list

    /// <summary>
    /// The saved networks plus the one in use, each its own row - a mesh then
    /// reads as several rows of one name and every access point can be ticked
    /// on its own. Built like the device list above, which is the pattern this
    /// project already had for exactly this job.
    /// </summary>
    private void FillNetworks(Settings cfg)
    {
        var here = _host.CurrentNetwork();
        var rows = cfg.TrustedNetworks
            .Select(n => new TrustedNetwork { Ssid = n.Ssid, Bssid = n.Bssid })
            .ToList();

        if (here is not null && !rows.Any(n => n.Ssid == here.Ssid && n.Bssid == here.Bssid))
            rows.Insert(0, new TrustedNetwork { Ssid = here.Ssid, Bssid = here.Bssid });

        string signature = string.Join("\n",
            rows.Select(n => $"{n.Ssid}\t{n.Bssid}\t{Same(n, here)}"));
        if ((string?)NetworkList.Tag == signature)
        {
            foreach (var box in NetworkList.Children.OfType<CheckBox>())
                if (box.Tag is TrustedNetwork known)
                    box.IsChecked = cfg.TrustedNetworks
                        .Any(n => n.Ssid == known.Ssid && n.Bssid == known.Bssid);
            return;
        }
        NetworkList.Tag = signature;

        NetworkList.Children.Clear();
        if (rows.Count == 0)
        {
            NetworkList.Children.Add(Note("net_none_connected"));
            return;
        }

        foreach (var network in rows)
        {
            var box = new CheckBox
            {
                // The MAC is always on show: it is half of what a network is
                // recognised by, and without it two access points of one mesh
                // are two identical-looking rows.
                Content = Texts.Get(Same(network, here) ? "net_here" : "net_row",
                    network.Ssid, network.Bssid),
                // The network ITSELF in the tag, not a joined-up string: a
                // separator in a name would otherwise split the wrong way and
                // untick somebody else's network.
                Tag = network,
                IsChecked = cfg.TrustedNetworks
                    .Any(n => n.Ssid == network.Ssid && n.Bssid == network.Bssid),
                MinWidth = 0,
            };
            box.Checked += OnNetworkTicked;
            box.Unchecked += OnNetworkTicked;
            NetworkList.Children.Add(box);
        }
    }

    private static bool Same(TrustedNetwork n, WifiConnection? here) =>
        here is not null && n.Ssid == here.Ssid && n.Bssid == here.Bssid;

    private static TextBlock Note(string key) => new()
    {
        Text = Texts.Get(key),
        FontSize = 13,
        Opacity = 0.95,
        TextWrapping = TextWrapping.Wrap,
    };

    // ------------------------------------------------------------ handlers

    private void OnPageChosen(object sender, SelectionChangedEventArgs e)
    {
        // Read from the Tag, never from the label on screen: branching on
        // displayed text breaks the moment the language changes.
        string page = (Nav.SelectedItem as FrameworkElement)?.Tag as string ?? "signal";

        PageSignal.Visibility = Shown(page == "signal");
        PagePhone.Visibility = Shown(page == "phone");
        PageLocking.Visibility = Shown(page == "locking");
        PageApp.Visibility = Shown(page == "app");

        if (page == "signal")
            DrawChart();
    }

    // Not called Visible: Window already has a member by that name, and hiding
    // it compiles into a warning that TreatWarningsAsErrors turns into a stop.
    private static Visibility Shown(bool yes) =>
        yes ? Visibility.Visible : Visibility.Collapsed;

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e)
    {
        // Set from code while the window fills itself in, not by a person.
        if (_filling)
            return;
        if (LanguageChoice.SelectedItem is not Texts.LanguageOption picked
            || picked.Code == Texts.Language)
            return;

        string language = picked.Code;
        Texts.Language = language;
        _host.Settings.Language = language;
        _host.SaveSettings();

        // Everything that carries text is redrawn from ONE place - the tray
        // tooltip and this window included. Redrawing this window
        // here as well would be a second path doing the same job, and the two
        // would drift.
        _host.LanguageChanged();
    }

    private void OnActiveToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.Active = Active.IsOn;
        _host.SaveSettings();
        Refresh();
    }

    private void OnIdleGuardToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.IdleGuard = IdleGuard.IsOn;
        _host.SaveSettings();
    }

    private void OnFullScreenGuardToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.FullScreenGuard = FullScreenGuard.IsOn;
        _host.SaveSettings();
    }

    private void OnPrimaryOnlyToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.CountdownPrimaryOnly = PrimaryOnly.IsOn;
        _host.SaveSettings();
    }

    private void OnTrustedToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.TrustedNetworkPause = TrustedOn.IsOn;
        _host.SaveSettings();
        Refresh();
    }

    private void OnLogToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _host.Settings.Log = LogOn.IsOn;
        _host.SaveSettings();
    }

    /// <summary>
    /// Start at logon. The switch is NOT a setting in the file - it shows what
    /// Windows has, and the answer comes back from a fresh look rather than
    /// from what was asked for. The shipped version announced "enabled" on a
    /// return code, and after a restart nothing came up.
    /// </summary>
    private void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (_filling) return;

        bool wanted = AutostartOn.IsOn;
        var actual = _host.SetAutostart(wanted);
        if (actual.Ok)
            return;

        // Put the switch where reality is, and say why out loud: a switch that
        // stays on while nothing was registered is the app lying to the user.
        _host.Report($"Start at logon: {actual.Problem}");
        _filling = true;
        try
        {
            AutostartOn.IsOn = actual.Value;
        }
        finally
        {
            _filling = false;
        }
        SwAutostartHint.Text = Texts.Get("sw_autostart_failed");
    }

    private void OnSilenceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Chosen(Silence) is not double seconds) return;
        _host.Settings.SilenceSeconds = seconds;
        _host.SaveSettings();
        Refresh();
    }

    private void OnRangeChanged(object sender, SelectionChangedEventArgs e)
    {
        // No value check here: "as far as possible" IS null, and that is a
        // legitimate choice rather than a missing one.
        if (_filling) return;
        _host.Settings.RssiThreshold = Chosen(Range);
        _host.SaveSettings();
    }

    private void OnCountdownChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Chosen(CountdownFrom) is not double seconds) return;
        // One list, not a switch plus a list: "do not show" is simply another
        // entry, the way the shipped version does it. Both settings behind it
        // stay as they are, so a file written here still reads in 1.5.
        _host.Settings.Countdown = seconds > 0;
        if (seconds > 0)
            _host.Settings.CountdownFromSeconds = (int)seconds;
        _host.SaveSettings();
    }

    private void OnPositionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Chosen(Position) is not double percent) return;
        _host.Settings.CountdownVertical = percent / 100.0;
        _host.SaveSettings();
    }

    private void OnPauseChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Chosen(Pause) is not double minutes) return;

        // Not saved to the settings file on purpose: a pause is a state of this
        // run, not a preference. One that survived a restart would leave the
        // screen unguarded after a reboot with nothing on screen saying so.
        if (minutes <= 0)
            _host.ResumePausing();
        else
            _host.PauseFor(TimeSpan.FromMinutes(minutes));
        Refresh();
    }

    private void OnWarnAfterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Chosen(WarnAfter) is not double minutes) return;
        _host.Settings.AlertNoSignalMinutes = minutes;
        _host.SaveSettings();
    }

    private void OnDeviceChosen(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        string name = (sender as FrameworkElement)?.Tag as string ?? "";
        if (name == _host.Settings.Target)
            return;

        _host.Settings.Target = name;
        _host.SaveSettings();
        // The readings so far belong to a different device. Without this the
        // silence measured against the old phone carries over and can lock the
        // screen seconds after the choice is made.
        _host.Watch.TargetChanged();
        Refresh();
    }

    private void OnNetworkTicked(object sender, RoutedEventArgs e)
    {
        if (_filling || sender is not CheckBox box || box.Tag is not TrustedNetwork network)
            return;

        var cfg = _host.Settings;
        if (box.IsChecked == true)
        {
            if (!cfg.TrustedNetworks.Any(n => n.Ssid == network.Ssid && n.Bssid == network.Bssid))
                cfg.TrustedNetworks.Add(network);
        }
        else
        {
            cfg.TrustedNetworks.RemoveAll(n =>
                n.Ssid == network.Ssid && n.Bssid == network.Bssid);
        }
        _host.SaveSettings();
        Refresh();
    }

    private void OnPause15(object sender, RoutedEventArgs e) => StartPause(ShortPause);

    private void OnPause60(object sender, RoutedEventArgs e) => StartPause(LongPause);

    // StartPause, not Pause: "Pause" is the drop-down on the locking page, and
    // a method sharing a name with a control is a compile error at best and a
    // silent shadowing at worst.
    private void StartPause(TimeSpan how)
    {
        _host.PauseFor(how);
        Refresh();
    }

    /// <summary>
    /// Ends a pause, switches watching off, or switches it back on - whichever
    /// of the three the current state calls for.
    /// </summary>
    private void OnEndPause(object sender, RoutedEventArgs e)
    {
        if (_host.Watch.PauseLeft > 0)
        {
            _host.ResumePausing();
        }
        else
        {
            _host.Settings.Active = !_host.Settings.Active;
            _host.SaveSettings();
        }
        Refresh();
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e) => Open(_host.DataFolder);

    private void OnOpenReleases(object sender, RoutedEventArgs e) =>
        Open(AppInfo.ProjectUrl + "/releases/latest");

    private void OnOpenProject(object sender, RoutedEventArgs e) => Open(AppInfo.ProjectUrl);

    /// <summary>
    /// The manual, in the language the window is in.
    ///
    /// On GitHub rather than beside the program: 2.0 installs a single
    /// executable and ships no documents at all, so a local copy would be one
    /// more thing to keep in step. This way the manual always matches the
    /// newest release. As with every other link here, the address is handed to
    /// the browser - nothing in this application talks to the network.
    /// </summary>
    private void OnOpenManual(object sender, RoutedEventArgs e) => Open(ManualUrl());

    /// <summary>The manual for the language in use. Apart, so a check can read it.</summary>
    internal static string ManualUrl() => AppInfo.ProjectUrl + "/blob/main/docs/"
        + (Texts.Language == "en" ? "___INFO-READ.txt" : "___INFO-CTI.txt");

    private void OnQuit(object sender, RoutedEventArgs e)
    {
        HideWindow();
        _host.QuitApp();
    }

    /// <summary>
    /// Hands a folder or an address to whatever opens it. Nothing here talks to
    /// the network itself - the address is passed to the browser, which is a
    /// different program.
    /// </summary>
    private void Open(string what)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = what,
                UseShellExecute = true,
            });
        }
        catch (Exception problem)
        {
            // Said out loud rather than swallowed: a link that silently does
            // nothing is a fault this project already had to fix once.
            _host.Report($"{what} could not be opened ({problem.Message}).");
        }
    }

    // ---------------------------------------------------------- drop-downs

    /// <summary>The value behind what is picked, or null for "none".</summary>
    private static double? Chosen(ComboBox box) => (box.SelectedItem as Choice)?.Value;

    /// <summary>
    /// Picks the entry for a saved value, snapping to the nearest one offered.
    ///
    /// Snapping matters: a value typed into config.json by hand - or written by
    /// a version with a different list - would otherwise leave the drop-down
    /// blank while the app happily went on using it. The shipped version snaps
    /// the countdown position for the very same reason.
    /// </summary>
    private static void Select(ComboBox box, double? value)
    {
        var items = (List<Choice>)box.ItemsSource;

        if (value is not double wanted)
        {
            box.SelectedItem = items.FirstOrDefault(c => c.Value is null)
                ?? items.FirstOrDefault();
            return;
        }

        Choice? best = null;
        double bestGap = double.MaxValue;
        foreach (var item in items)
        {
            if (item.Value is not double v)
                continue;
            double gap = Math.Abs(v - wanted);
            if (gap < bestGap)
            {
                bestGap = gap;
                best = item;
            }
        }
        box.SelectedItem = best ?? items.FirstOrDefault();
    }
}
