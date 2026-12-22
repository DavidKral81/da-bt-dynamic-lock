using DaBtDynamicLock.Core;
using DaBtDynamicLock.Engine;
using DaBtDynamicLock.Platform;

// Checks the loop, the settings and the log. The loop is run for real - with a
// clock, a screen and a radio the test supplies itself, because a test that
// quietly depends on the machine around it once sent an hour after a regression
// that did not exist. Nothing here touches the running app's settings or log:
// files go to a temporary folder that is deleted at the end.

internal static class EngineChecks
{
    static readonly List<string> Failures = new();

    static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string scratch = Path.Combine(Path.GetTempPath(),
            "ddl-engine-checks-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(scratch);
        try
        {
            CheckSettings(scratch);
            CheckLog(scratch);
            CheckSleepGap(scratch);
            CheckLockScreenPause(scratch);
            CheckReturnFromNotWatching(scratch);
            CheckLockIsConfirmed(scratch);
            CheckDeafRadio(scratch);
            CheckFailedLock(scratch);
            CheckNoSignalWarning(scratch);
            CheckTrustedNetwork(scratch);
            CheckHistoryStore(scratch);
            CheckQuitMarker(scratch);
            CheckFullScreenGuard(scratch);
            CheckSilenceLimitChange(scratch);
            CheckCrashReport(scratch);
        }
        finally
        {
            // Always, even after a failure: a test that leaves rubbish behind
            // on every run is its own kind of fault.
            try { Directory.Delete(scratch, recursive: true); }
            catch (IOException) { Console.WriteLine($"\n(could not clean up {scratch})"); }
        }

        Console.WriteLine();
        if (Failures.Count == 0)
        {
            Console.WriteLine("ALL OK");
            return 0;
        }
        Console.WriteLine($"FAILED: {Failures.Count}");
        foreach (var f in Failures) Console.WriteLine($"  - {f}");
        return 1;
    }

    static void Check(string what, object? expected, object? actual)
    {
        bool ok = Equals(expected, actual);
        Console.WriteLine($"  {(ok ? "OK  " : "FAIL")}  {what}: {actual ?? "null"}"
            + (ok ? "" : $"  (expected {expected ?? "null"})"));
        if (!ok) Failures.Add(what);
    }

    // ------------------------------------------------------------ settings

    static void CheckSettings(string scratch)
    {
        Console.WriteLine("Settings:");
        string path = Path.Combine(scratch, "config.json");

        var (fresh, problem) = Settings.Load(path);
        Check("a missing file gives the defaults, quietly", null, problem);
        Check("...with the shipped silence threshold", 45.0, fresh.SilenceSeconds);

        // The "_name" lines are what explains the file to whoever opens it. A
        // save that dropped them would leave the user with a bare list of keys.
        File.WriteAllText(path, """
            {
              "_about": "documentation that must survive a save",
              "target": "Work",
              "silence_s": 30,
              "trusted_networks": [{"ssid": "Home", "bssid": "AA:BB:CC:DD:EE:FF"}],
              "something_a_newer_version_added": 7
            }
            """);
        var (loaded, ok) = Settings.Load(path);
        Check("a saved file reads back", null, ok);
        Check("...the target", "Work", loaded.Target);
        Check("...the threshold", 30.0, loaded.SilenceSeconds);
        Check("...and a saved network, both halves", "Home:AA:BB:CC:DD:EE:FF",
            $"{loaded.TrustedNetworks[0].Ssid}:{loaded.TrustedNetworks[0].Bssid}");

        loaded.SilenceSeconds = 60;
        Check("saving succeeds", null, loaded.Save(path));
        string written = File.ReadAllText(path);
        Check("the documentation lines survive", true, written.Contains("_about"));
        Check("...and so does a key this version does not know", true,
            written.Contains("something_a_newer_version_added"));
        Check("the change itself landed", 60.0, Settings.Load(path).Value.SilenceSeconds);
        // Written beside the file and moved over it, so a reader never meets
        // half a file; the stand-in must not be left lying there.
        Check("...and nothing is left beside it", false, File.Exists(path + ".new"));

        // Something else holding the file for a moment - an antivirus scan, a
        // sync client - makes moving over it fail with "access denied". Seen
        // when the self-check's settings sat in a folder mirrored
        // to the cloud: one switch was not saved. The save has to outlast a
        // brief hold, not give up on the first refusal.
        var held = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite);
        // The hold has to block a move over the file for real - one that
        // blocked nothing would let the save pass without a single retry.
        File.WriteAllText(path + ".probe", "{}");
        bool holdBlocks;
        try { File.Move(path + ".probe", path, overwrite: true); holdBlocks = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { holdBlocks = true; }
        File.Delete(path + ".probe");
        Check("a file held open refuses to be moved over", true, holdBlocks);
        var release = Task.Run(async () =>
        {
            await Task.Delay(300);
            held.Dispose();
        });
        loaded.SilenceSeconds = 90;
        // Read at the call, not assumed: on a slow machine the hold could be
        // over before the save starts, and the check below would prove nothing.
        bool heldWhenSaving = !release.IsCompleted;
        string? saved = loaded.Save(path);
        release.Wait();
        Check("...the hold is still on when saving starts", true, heldWhenSaving);
        Check("saving outlasts a file held open for a moment", null, saved);
        Check("...and the value landed", 90.0, Settings.Load(path).Value.SilenceSeconds);

        // A hold that outlasts the retries: the save has to say so, leave the
        // file as it was, and not leave its stand-in beside it.
        string before = File.ReadAllText(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            loaded.SilenceSeconds = 120;
            string? refused = loaded.Save(path);
            Check("a hold that outlasts the retries is reported", true,
                refused is not null && refused.Contains("could not be saved"));
        }
        Check("...the file is left as it was", before, File.ReadAllText(path));
        Check("...and no stand-in is left either", false, File.Exists(path + ".new"));

        // The stand-in can be the one held - a scanner looking at the last one
        // written - and that is waited out the same way.
        File.WriteAllText(path + ".new", "{}");
        var heldStandIn = new FileStream(path + ".new", FileMode.Open, FileAccess.Read,
            FileShare.Read);
        var letGo = Task.Run(async () =>
        {
            await Task.Delay(300);
            heldStandIn.Dispose();
        });
        loaded.SilenceSeconds = 150;
        bool standInHeld = !letGo.IsCompleted;
        string? throughStandIn = loaded.Save(path);
        letGo.Wait();
        Check("...a held stand-in is still held when saving starts", true, standInHeld);
        Check("saving outlasts a held stand-in too", null, throughStandIn);
        Check("...and the value landed", 150.0, Settings.Load(path).Value.SilenceSeconds);

        // Only a file somebody else holds is worth waiting for. A full disk or
        // a name Windows refuses stays what it is, and waiting two seconds for
        // it froze whatever had asked for the save. A name with "?" in it is a
        // fault of that kind that a test can produce.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string? unfixable = loaded.Save(Path.Combine(scratch, "no?such.json"));
        clock.Stop();
        Check("a fault that waiting cannot fix is reported", true,
            unfixable is not null && unfixable.Contains("could not be saved"));
        Check("...at once, without waiting it out", true, clock.ElapsedMilliseconds < 500);

        CheckSettingsWriter(scratch);

        File.WriteAllText(path, "{ this is not json");
        var (broken, complaint) = Settings.Load(path);
        Check("a damaged file does not stop the app", 45.0, broken.SilenceSeconds);
        Check("...but says so", true, complaint is not null && complaint.Contains("unreadable"));
    }

    /// <summary>
    /// Saving off the caller's thread. Waiting out a held file takes up to two
    /// seconds, and the caller is the window: each switch flipped while the file
    /// was held froze it for that long.
    /// </summary>
    static void CheckSettingsWriter(string scratch)
    {
        Console.WriteLine("\nSaving off the window's thread:");
        string path = Path.Combine(scratch, "writer", "config.json");
        var reports = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        var writer = new SettingsWriter(path, reports.Enqueue);
        var settings = new Settings { SilenceSeconds = 60 };

        writer.Save(settings);
        writer.Flush();
        Check("a save lands once it is waited for", 60.0, Settings.Load(path).Value.SilenceSeconds);
        Check("...and reports that it went through", "null",
            reports.TryDequeue(out var first) ? first ?? "null" : "nothing reported");

        // Held for longer than the caller may be kept waiting.
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var release = Task.Run(async () =>
        {
            await Task.Delay(600);
            held.Dispose();
        });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        settings.SilenceSeconds = 90;
        writer.Save(settings);
        // Changed again straight away, the way a person runs through a list:
        // what is on disk at the end has to be the LAST value, not one between.
        settings.SilenceSeconds = 120;
        writer.Save(settings);
        settings.SilenceSeconds = 150;
        writer.Save(settings);
        clock.Stop();
        bool stillHeld = !release.IsCompleted;
        // The snapshot is taken at the call: a change made after it must not
        // slip into a write that was asked for before.
        settings.SilenceSeconds = 999;
        writer.Flush();
        release.Wait();
        Check("...the file was still held when the saves were asked for", true, stillHeld);
        Check("saving a held file does not keep the caller waiting", true,
            clock.ElapsedMilliseconds < 200);
        Check("...the last value asked for is the one on disk", 150.0,
            Settings.Load(path).Value.SilenceSeconds);
        Check("...and every write reported success", true,
            reports.Count > 0 && reports.All(r => r is null));
        reports.Clear();

        // One that cannot go through is reported - to whoever can show it.
        var refusing = new SettingsWriter(Path.Combine(scratch, "no?such.json"), reports.Enqueue);
        refusing.Save(settings);
        refusing.Flush();
        Check("a save that fails is reported to the caller", true,
            reports.TryDequeue(out var failed) && failed is not null
                && failed.Contains("could not be saved"));

        // ...and the writer that failed is not left stuck by it: its next save
        // still runs. The SAME writer - a second, healthy one proves nothing.
        // Its folder is a file at first, so the first save fails; once the file
        // is gone, the next one can go through.
        string blockedFolder = Path.Combine(scratch, "writer-blocked");
        File.WriteAllText(blockedFolder, "");
        string blockedPath = Path.Combine(blockedFolder, "config.json");
        var recovering = new SettingsWriter(blockedPath, reports.Enqueue);
        settings.SilenceSeconds = 45;
        recovering.Save(settings);
        recovering.Flush();
        Check("...a writer whose save failed", true,
            reports.TryDequeue(out var blockedReport) && blockedReport is not null);
        File.Delete(blockedFolder);
        settings.SilenceSeconds = 60;
        recovering.Save(settings);
        recovering.Flush();
        Check("...still saves the next time it is asked", 60.0,
            Settings.Load(blockedPath).Value.SilenceSeconds);
    }

    // ------------------------------------------------------------ log

    static void CheckLog(string scratch)
    {
        Console.WriteLine("\nThe log:");
        string path = Path.Combine(scratch, "log", "dyn_lock.log");
        var log = new Log(path, () => true);
        log.Write("hello");
        Check("the folder is made and the line written", true,
            File.ReadAllText(path).Contains("hello"));
        Check("...with a date in front", true,
            File.ReadAllText(path).StartsWith(DateTime.Now.ToString("dd.MM.yyyy")));

        var off = new Log(Path.Combine(scratch, "log", "off.log"), () => false);
        off.Write("not wanted");
        Check("logging switched off writes no file", false,
            File.Exists(Path.Combine(scratch, "log", "off.log")));

        // Writing into a folder that is really a file cannot work - and must
        // not throw, because the loop calls this and an exception used to stop
        // the loop being scheduled ever again.
        string blocked = Path.Combine(scratch, "afile");
        File.WriteAllText(blocked, "");
        var hopeless = new Log(Path.Combine(blocked, "nested", "x.log"), () => true);
        bool threw = false;
        try { hopeless.Write("this cannot be written anywhere"); }
        catch (Exception) { threw = true; }
        Check("a log that cannot be written does not throw", false, threw);

        // The uninstaller removes the settings folder and then goes on logging.
        // Each line used to make the folder again, so "remove the settings as
        // well" left a folder with a log in it.
        string removed = Path.Combine(scratch, "removed");
        var leaving = new Log(Path.Combine(removed, "dyn_lock.log"), () => true);
        leaving.Write("before the folder goes");
        Directory.Delete(removed, true);
        leaving.StopWritingFile();
        leaving.Write("after the folder has gone");
        Check("a log told to stop writing does not bring its folder back", false,
            Directory.Exists(removed));

        // The log gets attached to bug reports, and an exception's message
        // carries the whole path - under the user's profile, so with the
        // user's name in it. Whatever line brings one, the file must not.
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var masked = new Log(Path.Combine(scratch, "log", "masked.log"), () => true);
        masked.Write($"Could not find file '{profile.ToUpperInvariant()}\\AppData\\Local\\Temp\\x.dll'.");
        string maskedText = File.ReadAllText(Path.Combine(scratch, "log", "masked.log"));
        Check("a path under the user's profile reaches the log without the profile", false,
            maskedText.Contains(profile, StringComparison.OrdinalIgnoreCase));
        Check("...the rest of the path stays readable", true,
            maskedText.Contains(@"%USERPROFILE%\AppData\Local\Temp\x.dll"));
    }

    // ------------------------------------------------------------ the loop

    /// <summary>One loop wired up to a clock, a screen and a radio we control.</summary>
    sealed class Rig
    {
        public double Clock;
        public readonly FakeSystem System = new();
        public readonly FakeView View = new();
        public readonly Settings Cfg = new() { Target = "Phone", SilenceSeconds = 20,
            Countdown = true, CountdownFromSeconds = 5, AlertNoSignalMinutes = 0 };
        public readonly PhoneWatch Watch;
        public readonly Watcher Loop;
        public readonly List<string> Lines = new();

        /// <param name="dryRun">
        /// True by default so a test can never lock the screen of whoever runs
        /// it. Turned off only where the point IS what the lock returns - the
        /// fake system answers instead of Windows, so still nothing locks.
        /// </param>
        public Rig(string scratch, string name, bool dryRun = true)
        {
            Watch = new PhoneWatch(() => Clock);
            LogPath = Path.Combine(scratch, name + ".log");
            var log = new Log(LogPath, () => true);
            Loop = new Watcher(Watch, () => Cfg, System, View, log, () => Clock)
            {
                DryRun = dryRun,
            };
            // The log also goes to the console, so the lines are collected here
            // for the checks to look at.
            LogTap = log;
        }

        public Log LogTap { get; }

        /// <summary>What this rig has written to its log file so far.</summary>
        public string LogText => File.Exists(LogPath) ? File.ReadAllText(LogPath) : "";

        public string LogPath { get; private set; } = "";

        /// <summary>
        /// Other devices in the room keep chattering, so the radio is
        /// demonstrably alive on every tick.
        ///
        /// WITHOUT THIS NO TEST CAN EVER SEE A LOCK. A test rig hears nothing
        /// at all, which is the signature of a scanner gone deaf, so the guard
        /// holds every lock off and the test quietly measures the hold-off
        /// instead of the lock. The Python side has the same trap written down.
        /// </summary>
        public bool RoomKeepsChattering;

        /// <summary>Advances the clock and ticks, the way the real loop runs.</summary>
        public void Tick(double seconds = 0.5)
        {
            Clock += seconds;
            if (RoomKeepsChattering)
                RoomIsNoisy();
            Loop.Tick();
        }

        /// <summary>An advertisement from the watched device arrives.</summary>
        public void Hear(int rssi = -60)
        {
            Watch.RecordHeard("AA:BB:CC:DD:EE:FF");
            Watch.Record(rssi, Cfg.ForWatching());
        }

        /// <summary>Other devices chattering, so the radio is demonstrably alive.</summary>
        public void RoomIsNoisy(int devices = 5)
        {
            for (int i = 0; i < devices; i++)
                for (int n = 0; n < 6; n++)
                    Watch.RecordHeard($"00:00:00:00:00:{i:X2}");
        }
    }

    sealed class FakeSystem : IWatcherSystem
    {
        public bool ScreenLocked;
        public double Idle = 999;
        public bool FullScreen;
        public string? FullScreenProblem;
        public int FullScreenAsked;
        public WifiConnection? Network;
        public string? NetworkProblem;
        public bool LockFails;
        public int LocksAttempted;
        public int ScannerRestarts;

        public Reading<bool> IsScreenLocked() => new(ScreenLocked);
        public Reading<double> IdleSeconds() => new(Idle);

        /// <summary>Which check said so - Windows itself or the window in front.</summary>
        public string FullScreenSource = "Windows reports presentation mode";

        public Reading<FullScreenAnswer> FullScreenAppRunning()
        {
            FullScreenAsked++;
            return FullScreenProblem is null
                ? new Reading<FullScreenAnswer>(new FullScreenAnswer(FullScreen,
                    FullScreen ? FullScreenSource : null))
                : Reading<FullScreenAnswer>.Failed(new FullScreenAnswer(false), FullScreenProblem);
        }

        public Reading<WifiConnection?> CurrentNetwork() =>
            NetworkProblem is null
                ? new Reading<WifiConnection?>(Network)
                : Reading<WifiConnection?>.Failed(null, NetworkProblem);

        public Reading<bool> LockScreen()
        {
            LocksAttempted++;
            return LockFails
                ? Reading<bool>.Failed(false, "LockWorkStation failed (error 5)")
                : new Reading<bool>(true);
        }

        public void RestartScanner() => ScannerRestarts++;
    }

    sealed class FakeView : IWatcherView
    {
        public int CountdownShown;
        public int? LastCountdown;
        public bool CountdownVisible;
        public readonly List<string> Statuses = new();
        public int Warnings;

        public void ShowCountdown(int secondsLeft)
        {
            CountdownShown++;
            LastCountdown = secondsLeft;
            CountdownVisible = true;
        }

        public void HideCountdown() => CountdownVisible = false;

        public void ShowStatus(WatchIcon icon, Decision decision, int? rssi) =>
            Statuses.Add($"{icon}/{decision.LabelKey}");

        public void WarnNoSignal(int minutes) => Warnings++;

        /// <summary>
        /// Runs while the loop is between deciding to lock and locking - which
        /// is where a Windows notification and the menu rebuild really sit, and
        /// once they took six seconds. Used to let the phone come back
        /// in that gap.
        /// </summary>
        public Action? DuringRefresh;

        public void RefreshMenu()
        {
            var once = DuringRefresh;
            DuringRefresh = null;
            once?.Invoke();
        }

        public string Last => Statuses.Count > 0 ? Statuses[^1] : "none";
    }

    static void CheckSleepGap(string scratch)
    {
        Console.WriteLine("\nA gap in the loop (the machine slept):");
        var r = new Rig(scratch, "sleep") { RoomKeepsChattering = true };
        r.Hear();
        r.Tick();
        Check("watching, phone at the desk", "Ok/st_at_desk", r.View.Last);

        // Hibernation: no tick for eleven minutes. The silence that piled up
        // says nothing about where the phone is - measured: this
        // produced "Locking (silence 0 s)" the moment the lid opened.
        //
        // The room is kept noisy ACROSS the gap on purpose. Without it the
        // deaf-radio guard would hold the lock off and restart the measurement
        // all by itself, so the test would pass with the stall check ripped out
        // - which is exactly what a sabotage run showed.
        r.Clock += 660;
        r.RoomIsNoisy();
        r.Loop.Tick();
        Check("the gap is recognised as such", true,
            r.LogText.Contains("The loop stood still"));
        Check("...nothing was locked", false,
            r.View.Statuses.Any(s => s.Contains("st_locked")));
        Check("...and the measurement starts over", 0.0, r.Watch.Silence());

        // And a phone that really is gone still locks - after the full delay,
        // with a countdown. A full reset would have switched watching off
        // instead, leaving the machine open.
        for (int i = 0; i < 48; i++) r.Tick();      // 24 s, past the 20 s threshold
        Check("a countdown came first", true, r.View.CountdownShown > 0);
        Check("...and then it locked", true,
            r.View.Statuses.Any(s => s.Contains("st_locked")));
        Check("...without really locking anyone's screen", 0, r.System.LocksAttempted);
    }

    static void CheckLockScreenPause(string scratch)
    {
        Console.WriteLine("\nBehind the lock screen:");
        var r = new Rig(scratch, "locked");
        r.Hear();
        r.Tick();

        r.System.ScreenLocked = true;
        for (int i = 0; i < 100; i++) r.Tick();     // 50 s of silence
        Check("nothing is locked behind a locked screen", false,
            r.View.Statuses.Skip(1).Any(s => s.Contains("st_locked")));
        Check("...and the status says why", "Off/st_screen_locked", r.View.Last);

        // Unlocking must restart the measurement, or the screen would lock
        // again the moment the user finished typing the PIN.
        r.System.ScreenLocked = false;
        r.Tick();
        Check("unlocking starts the silence over", true, r.Watch.Silence() < 1);
        Check("...so it does not lock straight away", "Ok/st_at_desk", r.View.Last);
    }

    static void CheckReturnFromNotWatching(string scratch)
    {
        Console.WriteLine("\nComing back from 'not watching':");
        var r = new Rig(scratch, "notwatching");
        r.Hear();
        r.Tick();

        r.Cfg.Active = false;
        for (int i = 0; i < 100; i++) r.Tick();     // 50 s with the switch off
        Check("switched off, nothing happens", "Off/st_off", r.View.Last);

        // Found in use: the silence kept counting while nothing
        // was watched, so the first tick after switching back on found it long
        // past the threshold and locked at once, with no countdown.
        r.Cfg.Active = true;
        r.Tick();
        Check("switching back on starts the silence over", true, r.Watch.Silence() < 1);
        Check("...so there is no instant lock", "Ok/st_at_desk", r.View.Last);

        // The log has to say when watching STOPPED, not only when it resumed: a
        // computer that never locked on a saved network left nothing in the log
        // to explain it, and the reason had to be guessed from what was missing.
        const string stopped = "Watching stopped - ";
        static int Lines(Rig rig, string text) => rig.LogText.Split(text).Length - 1;
        Check("the log says it was switched off, once", 1, Lines(r, stopped + "switched off"));

        var home = new Rig(scratch, "stopped-wifi", dryRun: false) { RoomKeepsChattering = true };
        home.Cfg.TrustedNetworkPause = true;
        home.Cfg.TrustedNetworks.Add(new TrustedNetwork
            { Ssid = "HomeNetName", Bssid = "AA:BB:CC:DD:EE:FF" });
        home.Hear();
        home.Tick();
        Check("while watching, no such line", 0, Lines(home, stopped));
        home.System.Network = new WifiConnection("HomeNetName", "AA:BB:CC:DD:EE:FF");
        for (int i = 0; i < 100; i++) home.Tick();
        Check("arriving on a saved network is logged, once", 1,
            Lines(home, stopped + "connected to a saved Wi-Fi network"));
        Check("...without its name or address", false,
            home.LogText.Contains("HomeNetName") || home.LogText.Contains("AA:BB:CC"));

        // Behind the lock screen nothing is watched anyway. After unlocking the
        // log says "the silence is measured again from now", which on its own
        // reads as if watching went on.
        home.System.ScreenLocked = true;
        for (int i = 0; i < 10; i++) home.Tick();
        Check("locking the screen adds no line", 1, Lines(home, stopped));
        home.System.ScreenLocked = false;
        for (int i = 0; i < 10; i++) home.Tick();
        Check("unlocking on the saved network says it again, once", 2, Lines(home, stopped));

        // One reason taking over from another is a new line; the later one is
        // what explains the hours that follow.
        home.Watch.PauseFor(15 * 60);
        for (int i = 0; i < 10; i++) home.Tick();
        Check("a pause is logged with its length", 1, Lines(home, stopped + "paused for 15 min"));

        // The guards have their own line and must not be reported twice.
        var film = new Rig(scratch, "stopped-guard", dryRun: false) { RoomKeepsChattering = true };
        film.Cfg.FullScreenGuard = true;
        film.System.FullScreen = true;
        film.Hear();
        for (int i = 0; i < 100; i++) film.Tick();
        Check("a guard holding the lock off is not 'stopped'", 0, Lines(film, stopped));
    }

    static void CheckLockIsConfirmed(string scratch)
    {
        Console.WriteLine("\nThe decision is checked again just before locking:");
        var r = new Rig(scratch, "confirm") { RoomKeepsChattering = true };
        r.Hear();
        for (int i = 0; i < 60; i++) r.Tick();      // 30 s: past the threshold
        Check("it locked", true, r.View.Statuses.Any(s => s.Contains("st_locked")));

        // Between the first decision and the lock sit a notification and the
        // menu rebuild; once that took six seconds and the phone was
        // back before the screen locked. The log read "Locking (silence 0 s)".
        var again = new Rig(scratch, "confirm2") { RoomKeepsChattering = true };
        again.Hear();
        for (int i = 0; i < 39; i++) again.Tick();  // just short of locking
        again.View.Statuses.Clear();

        // The phone speaks up DURING the tick that decided to lock, not before
        // it - that is the whole point, and the only way this branch is ever
        // reached. Handing it to the tick beforehand would just be an ordinary
        // decision, which a sabotage run showed passes with the second decision
        // ripped out entirely.
        again.View.DuringRefresh = () => again.Hear();
        again.Tick();
        Check("a phone that came back is not locked out", false,
            again.View.Statuses.Any(s => s.Contains("st_locked")));
        Check("...and the log says the lock was called off", true,
            again.LogText.Contains("Locking called off"));
    }

    static void CheckDeafRadio(string scratch)
    {
        Console.WriteLine("\nA silence the radio cannot vouch for:");
        var r = new Rig(scratch, "deaf");
        r.Hear();                                   // heard once, then nothing
        for (int i = 0; i < 60; i++) r.Tick();

        // The radio heard nothing from anyone, which is a deaf scanner rather
        // than a phone that walked away.
        Check("the lock is held off", false,
            r.View.Statuses.Any(s => s.Contains("st_locked")));
        Check("...and the scanner is restarted", true, r.System.ScannerRestarts >= 1);

        // But not for ever: a room really can be empty.
        for (int i = 0; i < 300; i++) r.Tick();
        Check("after the allowance runs out it locks anyway", true,
            r.View.Statuses.Any(s => s.Contains("st_locked")));
        Check("...having held off no more than twice", true,
            r.System.ScannerRestarts <= DeafRadioGuard.HoldOffMax);
    }

    static void CheckFailedLock(string scratch)
    {
        Console.WriteLine("\nWhen locking fails:");
        // Not a dry run here - the point is what happens when the lock is
        // refused, and it is the fake system that refuses it, so no real screen
        // is touched either way.
        var r = new Rig(scratch, "lockfail", dryRun: false) { RoomKeepsChattering = true };
        r.System.LockFails = true;
        r.Hear();
        for (int i = 0; i < 60; i++) r.Tick();

        Check("it tried to lock", true, r.System.LocksAttempted >= 1);
        Check("...said so", "Off/st_lock_failed", r.View.Last);
        // Left armed on purpose, so the next tick tries again. In 1.4 the app
        // recorded the lock, disarmed itself, and sat waiting for the phone
        // with the desktop in plain view.
        Check("...and stayed armed, so it tries again", true, r.Watch.Armed);
        Check("...which it did", true, r.System.LocksAttempted > 1);
        // The attempt repeats every tick; the complaint must not. Two lines a
        // second would bury the very log this gets diagnosed from.
        int complaints = r.LogText.Split("LockWorkStation failed").Length - 1;
        Check("...but complained only once in the first minute", 1, complaints);
    }

    static void CheckNoSignalWarning(string scratch)
    {
        Console.WriteLine("\nWarning that the phone has gone missing:");
        var r = new Rig(scratch, "warn");
        r.Cfg.AlertNoSignalMinutes = 1;
        r.Cfg.SilenceSeconds = 3600;        // do not let it lock during this
        r.Hear();
        for (int i = 0; i < 130; i++) r.Tick();     // 65 s of silence
        Check("warned once", 1, r.View.Warnings);
        for (int i = 0; i < 60; i++) r.Tick();
        Check("...and only once", 1, r.View.Warnings);

        r.Hear();
        r.Tick();
        for (int i = 0; i < 130; i++) r.Tick();
        Check("a phone that goes missing again warns again", 2, r.View.Warnings);

        // The warning says "watching is not working". On a saved network and
        // during a manual pause nothing is meant to be watched, so it would be
        // untrue there - and a warning that comes for no reason teaches people
        // to ignore it. Nothing is lost: leaving that state measures the
        // silence afresh, so a silent phone still locks the screen after the
        // usual threshold and countdown.
        var home = new Rig(scratch, "warn-wifi");
        home.Cfg.AlertNoSignalMinutes = 1;
        home.Cfg.TrustedNetworkPause = true;
        home.Cfg.TrustedNetworks.Add(new TrustedNetwork
            { Ssid = "Home", Bssid = "AA:BB:CC:DD:EE:FF" });
        home.System.Network = new WifiConnection("Home", "AA:BB:CC:DD:EE:FF");
        home.Hear();
        for (int i = 0; i < 260; i++) home.Tick();  // 130 s of silence
        Check("no warning on a saved network", 0, home.View.Warnings);

        // Leaving the network starts the silence over, so the warning comes
        // only after the full delay of real watching - not at once.
        home.System.Network = null;
        home.Cfg.SilenceSeconds = 3600;             // do not let it lock during this
        home.Tick();
        Check("...nor the moment the network is left", 0, home.View.Warnings);
        for (int i = 0; i < 130; i++) home.Tick();  // 65 s of real watching
        Check("...but after the delay off that network it warns", 1, home.View.Warnings);

        var paused = new Rig(scratch, "warn-pause");
        paused.Cfg.AlertNoSignalMinutes = 1;
        paused.Hear();
        paused.Watch.PauseFor(3600);
        for (int i = 0; i < 260; i++) paused.Tick();
        Check("no warning during a manual pause", 0, paused.View.Warnings);

        // The guards keep the warning on purpose: watching runs, only the lock
        // is held back while someone is using the machine, and a phone that is
        // silent then means the screen will lock as soon as they stop.
        var typing = new Rig(scratch, "warn-guard");
        typing.Cfg.AlertNoSignalMinutes = 1;
        typing.Cfg.IdleGuard = true;
        typing.Cfg.IdleGuardSeconds = 15;
        typing.System.Idle = 0;
        typing.RoomKeepsChattering = true;
        typing.Hear();
        for (int i = 0; i < 130; i++) typing.Tick();
        Check("the guard for someone at the keyboard still warns", 1, typing.View.Warnings);
    }

    static void CheckTrustedNetwork(string scratch)
    {
        Console.WriteLine("\nNetworks where nothing is locked:");
        var r = new Rig(scratch, "wifi");
        r.Cfg.TrustedNetworkPause = true;
        r.Cfg.TrustedNetworks.Add(new TrustedNetwork
            { Ssid = "Home", Bssid = "AA:BB:CC:DD:EE:FF" });
        r.RoomIsNoisy();
        r.Hear();

        r.System.Network = new WifiConnection("Home", "AA:BB:CC:DD:EE:FF");
        for (int i = 0; i < 60; i++) r.Tick();
        Check("on a saved network nothing locks", "Off/st_trusted_network", r.View.Last);

        // The name on its own is trivially forged - call a hotspot after the
        // user's home network and protection would switch itself off. This is
        // the case that must NOT pass.
        r.System.Network = new WifiConnection("Home", "11:22:33:44:55:66");
        r.Tick();
        Check("the same name from another access point is not the same network",
            true, r.View.Last != "Off/st_trusted_network");

        // A network that cannot be read is not trusted, so a failure can only
        // ever lead to more locking.
        r.System.Network = new WifiConnection("Home", "AA:BB:CC:DD:EE:FF");
        r.System.NetworkProblem = "wlanapi is not present";
        r.Tick();
        Check("an unreadable network is not trusted either", true,
            r.View.Last != "Off/st_trusted_network");
    }

    // --------------------------------------------------- the chart's history

    static void CheckHistoryStore(string scratch)
    {
        Console.WriteLine("\nThe chart history on disk:");
        string path = Path.Combine(scratch, "history.json");

        // The history works in monotonic seconds - seconds since the machine
        // started - while the file keeps wall clock times. Both clocks are
        // supplied here, so the conversion can be checked rather than hoped for.
        double mono = 5_000;
        double wall = 1_700_000_000;

        var history = new SignalHistory();
        history.Add(mono - 120, -70);
        history.Add(mono - 60, -55);
        history.Locked(mono - 30);
        history.NotRunning(mono - 600, mono - 500);

        Check("saving reports no problem", null,
            HistoryStore.Save(history, path, mono, wall));
        Check("...and the file is there", true, File.Exists(path));

        // Read back into a DIFFERENT run: the machine has been up longer, so
        // the same moments are different monotonic seconds now. The readings
        // must keep their distance from "now", not their raw numbers.
        var reread = new SignalHistory();
        double laterMono = 900_000;             // a much longer uptime
        double laterWall = wall + 60;           // one minute later by the clock
        var (notRunning, problem) = HistoryStore.Load(reread, path, laterMono, laterWall);

        Check("reading it back reports no problem", null, problem);
        Check("...with both readings", 2, reread.Count);
        Check("...and the lock", 1, reread.Locks().Count);
        Check("a reading keeps its age, not its number", 180.0,
            Math.Round(laterMono - reread.Samples()[0].At));
        Check("...and its strength", -70, reread.Samples()[0].Rssi);
        Check("the minute the app was not running is noticed", 1.0,
            notRunning is double m ? Math.Round(m) : null);
        Check("...and drawn as a gap", 2, reread.Downtimes().Count);

        // A history older than the window the chart covers is not worth
        // restoring - it would draw a day that is already off the left edge.
        var ancient = new SignalHistory();
        var (_, stale) = HistoryStore.Load(ancient, path, laterMono,
            wall + SignalHistory.LengthSeconds + 60);
        Check("everything past the window is left behind", 0, ancient.Count);
        Check("...quietly, because that is not a fault", null, stale);

        // Valid JSON of the wrong shape. 1.5 unpacked it outside its guard and
        // then would not start at all - a lost chart is worth losing, a program
        // that will not run is not.
        File.WriteAllText(path, """
            {"until": 1, "samples": [[1], "nonsense", [2, 3]], "locks": "not a list"}
            """);
        var damaged = new SignalHistory();
        var (_, complaint) = HistoryStore.Load(damaged, path, laterMono, laterWall);
        Check("a damaged file is reported, not thrown", true, complaint is not null);
        Check("...and the app carries on with an empty chart", 0, damaged.Count);
    }

    /// <summary>
    /// The note that says the USER switched the app off, which a scheduled
    /// start has to respect. The scheduled task exists to undo crashes, and it
    /// would otherwise switch the app back on a few minutes after every
    /// deliberate quit.
    /// </summary>
    static void CheckQuitMarker(string scratch)
    {
        Console.WriteLine("\nThe note left when the user switches the app off");
        string folder = Path.Combine(scratch, "quit-marker");

        // The sign-in is handed in, so a new one can be played without signing
        // out. Sleep, locking and the passing of hours do not appear here at
        // all: they do not change the sign-in, which is the whole point.
        var quitAt = new DateTime(2026, 9, 19, 22, 0, 0);
        var signedIn = new DateTime(2026, 9, 19, 7, 58, 12, DateTimeKind.Utc);
        var signedInAgain = new DateTime(2026, 9, 20, 6, 41, 3, DateTimeKind.Utc);

        Check("no note, so a scheduled start may run", false,
            QuitMarker.Applies(folder, signedIn));

        Check("writing the note reports no problem", null,
            QuitMarker.Write(folder, quitAt, signedIn));

        Check("a scheduled start in the same sign-in stays away", true,
            QuitMarker.Applies(folder, signedIn));

        // The task knocks every five minutes for as long as the note lasts -
        // 288 times a day. The log is told once, not 288 times.
        Check("the first scheduled start turned away is reported", true,
            QuitMarker.FirstRefusal(folder));
        Check("...the ones after it are not", false,
            QuitMarker.FirstRefusal(folder));
        Check("...and marking it does not spoil the note", true,
            QuitMarker.Applies(folder, signedIn));
        QuitMarker.Write(folder, quitAt, signedIn);
        Check("a new quit is reported again", true,
            QuitMarker.FirstRefusal(folder));

        // ⚠ A NEW SIGN-IN ends the note - after signing out, a restart, or a
        // "Shut down" with fast startup. Found in review: the
        // note used to hang on the uptime, which neither signing out nor fast
        // startup resets, so the app did not start the next morning.
        // Nothing in the comparison grows with time, so it also stays expired
        // however long the new sign-in lasts - the fault an earlier,
        // uptime-only version of this note had.
        Check("after signing in again the note has expired", false,
            QuitMarker.Applies(folder, signedInAgain));

        // Not knowing the sign-in reads as "no note": watching more than asked
        // is a nuisance, watching less is the failure that matters.
        Check("an unknown sign-in never lets the note hold", false,
            QuitMarker.Applies(folder, null));
        Check("...and a note cannot be written without one, loudly", true,
            QuitMarker.Write(folder, quitAt, null) is not null);

        // The zone must not matter: the note is compared in UTC. A local-time
        // comparison expired it when the clocks went back.
        Check("the same sign-in given in local time still matches", true,
            QuitMarker.Applies(folder, signedIn.ToLocalTime()));

        // Starting the app by hand means what it says.
        QuitMarker.Clear(folder);
        Check("starting by hand tears the note up", false,
            QuitMarker.Applies(folder, signedIn));
        Check("...and tearing up a note that is not there is quiet", true,
            Quiet(() => QuitMarker.Clear(folder)));

        // Rubbish reads as "no note" too.
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, QuitMarker.FileName), "not a note at all");
        Check("a note that makes no sense is ignored", false,
            QuitMarker.Applies(folder, signedIn));
    }

    /// <summary>
    /// Shortening the silence before locking below the silence already measured
    /// locked the screen that instant, with no countdown. Whoever changes the
    /// setting is sitting at the computer, so the measured silence says nothing
    /// any more - it starts over, as after sleep.
    /// </summary>
    static void CheckSilenceLimitChange(string scratch)
    {
        Console.WriteLine("\nChanging the silence before locking:");
        var r = new Rig(scratch, "silence-change", dryRun: false);
        r.Cfg.SilenceSeconds = 60;
        r.Hear();
        r.Tick();
        r.RoomKeepsChattering = true;
        for (int i = 0; i < 60; i++) r.Tick();      // 30 s of silence, limit 60
        Check("no lock while under the old limit", 0, r.System.LocksAttempted);

        r.Cfg.SilenceSeconds = 20;                  // now under what was measured
        r.Tick();
        Check("the first tick after shortening does NOT lock", 0, r.System.LocksAttempted);
        Check("...because the silence starts over", true, r.Watch.Silence() < 1);
        Check("...and the log says why", true,
            r.LogText.Contains("The silence before locking changed from 60 s to 20 s"));

        for (int i = 0; i < 44; i++) r.Tick();      // 22 s
        Check("the countdown comes", true, r.View.CountdownShown > 0);
        Check("...and then it locks", true, r.System.LocksAttempted > 0);

        // Ticks without a change must not restart anything, or the phone that
        // really left would never be locked out.
        var still = new Rig(scratch, "silence-same", dryRun: false);
        still.Hear();
        still.Tick();
        still.RoomKeepsChattering = true;
        for (int i = 0; i < 50; i++) still.Tick();  // 25 s, limit 20
        Check("an unchanged limit still locks", true, still.System.LocksAttempted > 0);
        Check("...and logs no change", false,
            still.LogText.Contains("The silence before locking changed"));

        // Changed while the countdown is on screen: the box goes, and the full
        // new time runs before the next one - lengthening counts as a change too.
        var mid = new Rig(scratch, "silence-mid-countdown", dryRun: false);
        mid.Hear();
        mid.Tick();
        mid.RoomKeepsChattering = true;
        for (int i = 0; i < 34; i++) mid.Tick();    // 17 s of 20: countdown
        Check("the countdown is on screen", true, mid.View.CountdownVisible);
        mid.Cfg.SilenceSeconds = 30;
        mid.Tick();
        Check("a change takes the countdown box down", false, mid.View.CountdownVisible);
        for (int i = 0; i < 40; i++) mid.Tick();    // 20 s, under the new 30
        Check("...and nothing locks before the new time", 0, mid.System.LocksAttempted);

        // Changed during a manual pause: the pause must go on - the restart
        // is of the measured silence, not of the user's own choice to pause -
        // and once it runs out, a countdown comes first, not an instant lock.
        var paused = new Rig(scratch, "silence-in-pause", dryRun: false);
        paused.Hear();
        paused.Tick();
        paused.RoomKeepsChattering = true;
        paused.Watch.PauseFor(60);
        for (int i = 0; i < 60; i++) paused.Tick();     // 30 s into the pause
        paused.Cfg.SilenceSeconds = 10;
        paused.Tick();
        Check("a change during a pause keeps the pause", true,
            paused.View.Last.EndsWith("/st_paused") && paused.Watch.PauseLeft > 0);
        while (paused.Watch.PauseLeft > 0) paused.Tick();   // the pause runs out
        Check("...nothing locked during it", 0, paused.System.LocksAttempted);
        paused.Tick();
        Check("...and the first ticks after it do NOT lock", 0, paused.System.LocksAttempted);
        for (int i = 0; i < 30; i++) paused.Tick();     // 15 s, limit 10
        Check("...then the countdown comes", true, paused.View.CountdownShown > 0);
        Check("...and the lock", true, paused.System.LocksAttempted > 0);

        // Changed on a saved network: nothing locks there, and leaving it
        // still starts the silence over.
        var home = new Rig(scratch, "silence-on-network", dryRun: false);
        home.Cfg.TrustedNetworkPause = true;
        home.Cfg.TrustedNetworks.Add(new TrustedNetwork
            { Ssid = "Home", Bssid = "AA:BB:CC:DD:EE:FF" });
        home.System.Network = new WifiConnection("Home", "AA:BB:CC:DD:EE:FF");
        home.Hear();
        home.Tick();
        home.RoomKeepsChattering = true;
        for (int i = 0; i < 60; i++) home.Tick();       // 30 s of silence
        home.Cfg.SilenceSeconds = 10;
        for (int i = 0; i < 20; i++) home.Tick();
        Check("a change on a saved network locks nothing", 0, home.System.LocksAttempted);
        Check("...and the network still holds", "Off/st_trusted_network", home.View.Last);
        home.System.Network = null;
        home.Tick();
        Check("...leaving it does NOT lock at once", 0, home.System.LocksAttempted);
        for (int i = 0; i < 30; i++) home.Tick();       // 15 s, limit 10
        Check("...then the countdown and the lock come", true,
            home.View.CountdownShown > 0 && home.System.LocksAttempted > 0);
    }

    /// <summary>
    /// The guard that holds the lock off while something fills the screen.
    ///
    /// Run through the loop rather than over Decide() alone: Core.Tests already
    /// proves the decision, and what breaks in practice is the wiring - a
    /// setting the loop never passes on, or a reading it never asks for.
    /// </summary>
    static void CheckFullScreenGuard(string scratch)
    {
        Console.WriteLine("\nThe guard for something filling the screen:");
        // dryRun: false, or the loop never calls LockScreen at all and every
        // count below would be zero for a reason that has nothing to do with
        // the guard being checked.
        var r = new Rig(scratch, "fullscreen", dryRun: false);
        r.Cfg.FullScreenGuard = true;
        r.System.FullScreen = true;
        r.Hear();
        r.Tick();

        // The room has to KEEP chattering, not just once: a single burst ages
        // out, the radio then looks deaf, and the deaf-radio guard holds the
        // lock off - so the check would pass for the wrong reason entirely.
        r.RoomKeepsChattering = true;
        for (int i = 0; i < 100; i++) r.Tick();     // 50 s of silence
        Check("a film playing holds the lock off", 0, r.System.LocksAttempted);
        Check("...and the loop really asked", true, r.System.FullScreenAsked > 0);

        // The log has to say WHICH guard holds the lock off, and when it
        // started. The log used to show only the end ("Watching resumed after
        // 'idle_guard'"), and which of the two guards it was had to be pieced
        // together from the settings file.
        Check("the log says the full-screen guard holds the lock off, once", 1,
            r.LogText.Split("Locking held off - something fills the screen").Length - 1);
        // ...and which check said so: Windows itself, or the measured window in
        // front. When the guard holds the lock off with nobody there, that is
        // the one thing the log has to tell - which of the two was wrong.
        Check("...and which check said something fills it", true,
            r.LogText.Contains("something fills the screen: Windows reports presentation mode"));

        var typing = new Rig(scratch, "typing-guard", dryRun: false);
        typing.Cfg.IdleGuard = true;
        typing.System.Idle = 2;
        typing.Hear();
        typing.Tick();
        typing.RoomKeepsChattering = true;
        for (int i = 0; i < 100; i++) typing.Tick();
        Check("the typing guard holds the lock off too", 0, typing.System.LocksAttempted);
        Check("...and the log names that guard instead", 1,
            typing.LogText.Split("Locking held off - the mouse or keyboard is in use").Length - 1);

        // A second guard joining in is logged too: once the hands stop, it is
        // the one left holding the lock off, and the log must not go on
        // naming the keyboard. The typing guard letting go adds no line.
        var both = new Rig(scratch, "guard-handover", dryRun: false);
        both.Cfg.IdleGuard = true;
        both.Cfg.FullScreenGuard = true;
        both.System.Idle = 2;
        both.Hear();
        both.Tick();
        both.RoomKeepsChattering = true;
        for (int i = 0; i < 60; i++) both.Tick();       // typing holds it
        both.System.FullScreen = true;
        both.Tick();                                    // the screen joins in
        both.System.Idle = 999;
        for (int i = 0; i < 10; i++) both.Tick();       // the hands stop
        Check("a guard joining in is logged", 1,
            both.LogText.Split("Locking held off - the mouse or keyboard is in use and "
                + "something fills the screen").Length - 1);
        Check("...and one letting go is not", 2,
            both.LogText.Split("Locking held off").Length - 1);
        Check("...and the lock stays held", 0, both.System.LocksAttempted);

        // ⚠ THE FILM ENDS AND THE COUNTDOWN HAS TO START OVER. Found in
        // use: leaving full screen locked the screen THAT INSTANT,
        // with no countdown, because the silence had gone on piling up for the
        // whole film and was hours past the threshold. Same cause as unticking
        // a Wi-Fi network - a guard that holds the lock off is a
        // spell during which the silence says nothing about where the phone is.
        r.System.FullScreen = false;
        r.Tick();
        Check("the first tick after the film does NOT lock", 0, r.System.LocksAttempted);
        Check("...because the silence starts over", true, r.Watch.Silence() < 1);

        // ...and then it behaves as usual: the phone is still not heard, so
        // after the threshold there is a countdown and then the lock.
        for (int i = 0; i < 40; i++) r.Tick();     // 20 s
        Check("the countdown comes back", true, r.View.CountdownShown > 0);
        Check("...and then it locks", true, r.System.LocksAttempted > 0);

        // Switched off, the question is not even asked - the loop ticks twice a
        // second and an answer it would throw away is work for nothing.
        var off = new Rig(scratch, "fullscreen-off", dryRun: false);
        off.Cfg.FullScreenGuard = false;
        off.System.FullScreen = true;
        off.Hear();
        off.RoomKeepsChattering = true;
        for (int i = 0; i < 100; i++) off.Tick();
        Check("with the guard off, a film does not stop the lock", true,
            off.System.LocksAttempted > 0);
        Check("...and Windows is not asked at all", 0, off.System.FullScreenAsked);

        // ⚠ A reading that fails means "nothing is full screen", so the failure
        // can only ever lead to MORE locking - never to a computer left open.
        var broken = new Rig(scratch, "fullscreen-broken", dryRun: false);
        broken.Cfg.FullScreenGuard = true;
        broken.System.FullScreenProblem = "SHQueryUserNotificationState failed (0x80004005)";
        broken.Hear();
        broken.RoomKeepsChattering = true;
        for (int i = 0; i < 100; i++) broken.Tick();
        Check("a check that fails still locks", true, broken.System.LocksAttempted > 0);
        Check("...and says so once, not twice a second", 1,
            broken.LogText.Split("SHQueryUserNotificationState").Length - 1);
    }

    // ------------------------------------------------------------ crashes

    /// <summary>
    /// The note at start-up about a crash the log could not write down.
    ///
    /// A crash inside WinUI ends the process before any .NET handler runs - not
    /// one line in the log (measured). Windows writes it down in its
    /// own Application log, so the next start copies it over. Windows' answer
    /// is played here; Platform.Tests asks the real machine, and
    /// tools\check_crash_logged.ps1 crashes a real copy.
    /// </summary>
    static void CheckCrashReport(string scratch)
    {
        Console.WriteLine("\nA crash Windows recorded, copied into the log at the next start");
        string folder = Path.Combine(scratch, "crash-report");
        Directory.CreateDirectory(folder);
        string logPath = Path.Combine(folder, "dyn_lock.log");
        var log = new Log(logPath, () => true);
        const string program = @"C:\Program Files\Da BT Dynamic Lock\DaBtDynamicLock.exe";
        var now = new DateTime(2026, 11, 24, 21, 11, 8, DateTimeKind.Utc);

        // A crash as Windows recorded it - the module
        // path holds the user's name, which has no business in a log that
        // gets attached to bug reports.
        var crash = new CrashRecord(new DateTime(2026, 11, 24, 21, 8, 4, DateTimeKind.Utc),
            program, "2.0.2.0", "Microsoft.UI.Xaml.dll", "3.2.3.0", 0xC000027B, 12004,
            0x1dd79ebe474304b, "746c3765-df2e-4208-931c-3fb6cdf650b9");
        DateTime? askedSince = null;
        Reading<IReadOnlyList<CrashRecord>> Answer(DateTime since, params CrashRecord[] records)
        {
            askedSince = since;
            return new Reading<IReadOnlyList<CrashRecord>>(records);
        }

        // A file the code under test never wrote reads as empty, so a broken
        // build fails the cases one by one instead of dying on the first.
        static string Text(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, crash), now);
        string text = Text(logPath);
        Check("a crash Windows recorded is written to the log", true,
            text.Contains("Windows recorded a crash"));
        Check("...with the exception code", true, text.Contains("0xC000027B"));
        Check("...what the code means", true, text.Contains("WinUI"));
        Check("...the module it happened in", true, text.Contains("Microsoft.UI.Xaml.dll 3.2.3.0"));
        Check("...the process, to match it with its run", true, text.Contains("process 12004"));
        Check("...when it happened, in local time", true,
            text.Contains(crash.TimeUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")));
        Check("Windows is asked about the last two weeks", now - TimeSpan.FromDays(14),
            askedSince);

        // A copy that runs from under the user's profile - a build, a dry run,
        // the unpacked files: the line names the program by what it is, never
        // by its folder, which holds the user's name. The made-up profile is
        // not this machine's, so the log's own masking cannot hide a slip here.
        const string underProfile = @"C:\Users\someone\AppData\Local\build\DaBtDynamicLock.exe";
        var fromProfile = crash with { AppPath = underProfile, ReportId = "0e0e0e0e-0000-0000-0000-0000000000aa" };
        string fromProfileLog = Path.Combine(folder, "from-profile.log");
        CrashReport.WriteEarlierCrashes(new Log(fromProfileLog, () => true), fromProfileLog,
            underProfile, s => Answer(s, fromProfile), now);
        string fromProfileText = Text(fromProfileLog);
        Check("a crash of a copy under the user's profile is written too", true,
            fromProfileText.Contains(fromProfile.ReportId));
        Check("...without the folder, which holds the user's name", false,
            fromProfileText.Contains(@"C:\Users"));

        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, crash), now);
        Check("the next start does not write it again", 1,
            Text(logPath).Split(crash.ReportId).Length - 1);

        // The installed app, a dry run and a self-check are different files
        // with different logs; each owns only its own crashes.
        var other = crash with
        {
            AppPath = @"C:\Users\x\AppData\Local\da-bt-dynamic-lock-build\DaBtDynamicLock.exe",
            ReportId = "0e0e0e0e-0000-0000-0000-000000000001",
        };
        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, other), now);
        Check("a crash of another copy of the program is not ours", false,
            Text(logPath).Contains(other.ReportId));

        var shouted = crash with
        {
            AppPath = program.ToUpperInvariant(),
            ReportId = "0e0e0e0e-0000-0000-0000-000000000002",
        };
        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, shouted), now);
        Check("...but the same path in other letter case is", true,
            Text(logPath).Contains(shouted.ReportId));

        // The log keeps one rotated file; a crash told there is told.
        var rotated = crash with { ReportId = "0e0e0e0e-0000-0000-0000-000000000003" };
        File.WriteAllText(logPath + ".1", $"old line [report {rotated.ReportId}]\n");
        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, rotated), now);
        Check("a crash already told in the rotated log is not told again", 1,
            (File.ReadAllText(logPath + ".1") + Text(logPath))
                .Split(rotated.ReportId).Length - 1);

        // Some records have no report id. The process and its start time
        // still name the run.
        var noId = crash with { ProcessId = 777, ReportId = "" };
        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, noId), now);
        CrashReport.WriteEarlierCrashes(log, logPath, program, s => Answer(s, noId), now);
        Check("a record without a report id is told once too", 1,
            Text(logPath).Split("process 777").Length - 1);

        // A crash at every start, five minutes apart, all day: each start
        // tells only the new one. A first start after weeks of that must not
        // bury the log, but must not hide how many there were either.
        string loopLog = Path.Combine(folder, "loop.log");
        var loop = Enumerable.Range(0, CrashReport.MostLines + 5)
            .Select(i => crash with
            {
                TimeUtc = crash.TimeUtc.AddMinutes(-5 * i),
                ProcessId = 1000 + i,
                ReportId = $"loop-{i:D2}",
            })
            .ToArray();
        CrashReport.WriteEarlierCrashes(new Log(loopLog, () => true), loopLog, program,
            s => Answer(s, loop), now);
        string[] loopLines = Text(loopLog).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (loopLines.Length == 0)
            loopLines = new[] { "" };
        Check("many crashes are cut short", CrashReport.MostLines + 1, loopLines.Length);
        Check("...saying how many more there were", true,
            loopLines[^1].Contains("5 more"));
        Check("...and the newest are the ones told", true,
            loopLines.Any(l => l.Contains("[report loop-00]")));
        Check("...oldest of them first", true,
            loopLines[0].Contains($"[report loop-{CrashReport.MostLines - 1:D2}]"));

        // Not answering is said, never swallowed: a crash may have gone unnoted.
        string failLog = Path.Combine(folder, "fail.log");
        CrashReport.WriteEarlierCrashes(new Log(failLog, () => true), failLog, program,
            _ => Reading<IReadOnlyList<CrashRecord>>.Failed(Array.Empty<CrashRecord>(),
                "EvtQuery failed (error 5)"),
            now);
        string failText = File.Exists(failLog) ? File.ReadAllText(failLog) : "";
        Check("Windows not answering is written down", true,
            failText.Contains("could not be read") && failText.Contains("EvtQuery failed (error 5)"));

        // Half an answer: one record unreadable, one fine. Both are told.
        string halfLog = Path.Combine(folder, "half.log");
        CrashReport.WriteEarlierCrashes(new Log(halfLog, () => true), halfLog, program,
            _ => Reading<IReadOnlyList<CrashRecord>>.Failed(new[] { crash },
                "1 record(s) could not be read: EvtRender failed (error 13)"),
            now);
        string halfText = Text(halfLog);
        Check("a record that could not be read is said", true, halfText.Contains("EvtRender failed"));
        Check("...and the ones that could are told all the same", true,
            halfText.Contains(crash.ReportId));
    }

    /// <summary>Did this run without throwing?</summary>
    static bool Quiet(Action what)
    {
        try { what(); return true; }
        catch { return false; }
    }
}
