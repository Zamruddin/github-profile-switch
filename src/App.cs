using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

[assembly: AssemblyTitle("GitHub Profile Switch")]
[assembly: AssemblyVersion("1.2.0.0")]

public class App
{
    const string Title = "GitHub Profile Switch";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const int RowHeight = 56;
    static readonly MediaColor[] Accents = new[] { "#1F8A4C", "#2563C9", "#B4481E", "#7A3FB0", "#0F7C86" }
        .Select(c => (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(c)).ToArray();

    readonly Window win = (Window)LoadXaml("main.xaml");
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon { Text = Title, Visible = true };
    readonly DispatcherTimer settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
    readonly TranslateTransform slide = new TranslateTransform();
    readonly SoundPlayer click = new SoundPlayer(ClickSound());
    List<Profile> profiles;
    readonly DispatcherTimer updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
    Update update;
    bool updating;
    string activeLogin, folderError;
    string switchError; // stays on screen until the next attempt
    const string NoSound = "no-sound", NoShortcut = "no-shortcut";
    IntPtr window;
    int selected, wheel;
    bool busy, dialogOpen, exiting, trayHintShown;

    T Get<T>(string name) { return (T)win.FindName(name); }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--unlink-folders")) // run by the uninstaller
        {
            try { Folders.Sync(new List<Profile>()); } catch (CommandException) { Environment.ExitCode = 1; }
            return;
        }
        bool first;
        // Tests use their own data folder, so give them their own instance too.
        var id = "GitHubProfileSwitch" + (Environment.GetEnvironmentVariable("GHSWITCH_HOME") ?? "").Replace('\\', '/');
        using (var mutex = new Mutex(true, id, out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Show"))
        {
            if (!first) { show.Set(); return; }
            var wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            wpf.Resources = (ResourceDictionary)LoadXaml("theme.xaml");
            try
            {
                var app = new App();
                ThreadPool.RegisterWaitForSingleObject(show,
                    (s, t) => wpf.Dispatcher.BeginInvoke(new Action(app.ShowWindow)), null, -1, false);
                if (!args.Contains("--tray")) app.ShowWindow();
                wpf.Run();
                app.tray.Dispose();
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show("Could not read your saved profiles in\n" + Store.FilePath + "\n\n" + ex.Message, Title);
            }
        }
    }

    public static object LoadXaml(string name)
    {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s);
    }

    App()
    {
        try { profiles = File.Exists(Store.FilePath) ? Store.Load() : ImportCurrent(); }
        catch (CommandException) { profiles = new List<Profile>(); } // Refresh shows the reason

        using (var icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
            win.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        Get<StackPanel>("Strip").RenderTransform = slide;
        Get<Button>("Up").Click += (s, e) => Move(-1);
        Get<Button>("Down").Click += (s, e) => Move(1);
        Get<Grid>("Roller").MouseLeftButtonUp += (s, e) => SwitchToSelected();
        win.MouseWheel += OnWheel;
        win.PreviewKeyDown += (s, e) =>
        {
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            Move(e.Key == Key.Up ? -1 : 1);
            e.Handled = true;
        };
        settle.Tick += (s, e) => SwitchToSelected();
        Get<Button>("Add").Click += (s, e) => AddProfile();
        Get<Button>("Edit").Click += (s, e) => EditProfile();
        Get<Button>("Folders").Click += (s, e) => EditFolders();
        Get<Button>("Remove").Click += (s, e) => RemoveProfile();

        var startup = Get<CheckBox>("Startup");
        startup.IsChecked = OpensAtStartup;
        startup.Checked += (s, e) => OpensAtStartup = true;
        startup.Unchecked += (s, e) => OpensAtStartup = false;

        var sound = Get<CheckBox>("Sound");
        sound.IsChecked = !Store.GetFlag(NoSound);
        sound.Checked += (s, e) => { Store.SetFlag(NoSound, false); click.Play(); };
        sound.Unchecked += (s, e) => Store.SetFlag(NoSound, true);

        // The shortcut needs a window handle even while the window has never been shown.
        window = new WindowInteropHelper(win).EnsureHandle();
        HwndSource.FromHwnd(window).AddHook(OnMessage);
        var shortcut = Get<CheckBox>("Shortcut");
        shortcut.IsChecked = !Store.GetFlag(NoShortcut) && RegisterShortcut();
        shortcut.Checked += (s, e) =>
        {
            if (RegisterShortcut()) { Store.SetFlag(NoShortcut, false); return; }
            shortcut.IsChecked = false;
            SetStatus("Another app is already using Ctrl+Alt+G.", true);
        };
        shortcut.Unchecked += (s, e) => { UnregisterHotKey(window, 1); Store.SetFlag(NoShortcut, true); };

        Get<Button>("Update").Click += (s, e) => { if (update != null) InstallUpdate(); else CheckForUpdate(true); };
        updateTimer.Tick += (s, e) => CheckForUpdate(false);
        updateTimer.Start();
        tray.BalloonTipClicked += (s, e) => ShowWindow();
        Updater.CleanUp();
        CheckForUpdate(false);

        win.Closing += OnClosing;
        win.Activated += (s, e) => Refresh(); // the account may have been changed in a terminal
        tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
        tray.ContextMenuStrip = new Forms.ContextMenuStrip();

        Rebuild();
        SetTray(-1);
        SetStatus("Checking…", false);
        if (profiles.Any(p => p.Folders.Count > 0)) SyncFolders(); // a reinstall removed the links from Git
        else Refresh();
    }

    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window, int id);

    bool RegisterShortcut() { return RegisterHotKey(window, 1, 0x4003, 0x47); } // no repeat + Ctrl + Alt, G

    IntPtr OnMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0312 && !dialogOpen && profiles.Count > 1) // WM_HOTKEY
            Move((selected + 1) % profiles.Count - selected);
        return IntPtr.Zero;
    }

    async void CheckForUpdate(bool asked)
    {
        if (updating || update != null) return;
        updating = true;
        var button = Get<Button>("Update");
        if (asked) button.Content = "Checking…";
        try
        {
            var current = Assembly.GetExecutingAssembly().GetName().Version;
            update = await Task.Run(() => Updater.Find(current));
            if (update != null)
            {
                button.Content = "Update to " + update.Version;
                button.Background = new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xD9, 0x66));
                if (!win.IsVisible) tray.ShowBalloonTip(5000, "Version " + update.Version + " is ready", "Click to open the app, then choose Update.", Forms.ToolTipIcon.None);
            }
            else if (asked) button.Content = "Up to date";
        }
        catch (WebException)
        {
            if (asked) button.Content = "Could not check"; // when not asked, stay quiet and try again in an hour
        }
        updating = false;
    }

    async void InstallUpdate()
    {
        if (updating || busy) return;
        updating = true;
        var button = Get<Button>("Update");
        button.IsEnabled = false;
        button.Content = "Downloading…";
        try
        {
            var setup = await Task.Run(() => Updater.Download(update));
            // Leave the user's shortcut and startup choices as they are, then open the new version.
            System.Diagnostics.Process.Start(setup, "/SILENT /NORESTART /RELAUNCH=1 /MERGETASKS=\"!startup,!desktop,!git,!gh\"");
            exiting = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            if (!(ex is WebException || ex is IOException || ex is Win32Exception || ex is UnauthorizedAccessException)) throw;
            button.Content = "Try update again";
            button.IsEnabled = true;
            SetStatus("Could not update. " + ex.Message, true);
            updating = false;
        }
    }

    static List<Profile> ImportCurrent()
    {
        var list = new List<Profile>();
        var login = GitHub.ActiveLogin();
        if (login != null)
        {
            list.Add(new Profile
            {
                Label = login,
                Login = login,
                Name = GitHub.GitValue("user.name") ?? login,
                Email = GitHub.GitValue("user.email") ?? login + "@users.noreply.github.com"
            });
            Store.Save(list);
        }
        return list;
    }

    void ShowWindow()
    {
        win.Show();
        if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
        win.Activate();
    }

    void OnClosing(object sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true;
        win.Hide();
        if (trayHintShown) return;
        trayHintShown = true;
        tray.ShowBalloonTip(3000, Title, "Still running here. Right-click this icon to switch or exit.", Forms.ToolTipIcon.None);
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        wheel += e.Delta; // touchpads send many small deltas
        while (Math.Abs(wheel) >= 120)
        {
            var step = Math.Sign(wheel);
            wheel -= step * 120;
            Move(-step);
        }
    }

    void Move(int step)
    {
        var to = selected + step;
        if (to < 0 || to >= profiles.Count) return;
        selected = to;
        if (Get<CheckBox>("Sound").IsChecked == true) click.Play();
        ShowSelected(true);
        SetStatus("Switching…", false);
        settle.Stop();
        settle.Start(); // switch once the roller stops, not at every notch
    }

    async void SwitchToSelected()
    {
        settle.Stop();
        if (busy || profiles.Count == 0) return;
        busy = true;
        switchError = null;
        folderError = null;
        Profile target;
        do
        {
            target = profiles[selected];
            SetStatus("Switching…", false);
            try { await Task.Run(() => GitHub.Apply(target, profiles)); }
            catch (CommandException ex) { switchError = ex.Message; break; }
        } while (selected < profiles.Count && target != profiles[selected]);
        settle.Stop();
        busy = false;
        if (!win.IsVisible)
            tray.ShowBalloonTip(3000, switchError == null ? "Now using " + target.Label : "Could not switch",
                switchError ?? "@" + target.Login, switchError == null ? Forms.ToolTipIcon.None : Forms.ToolTipIcon.Error);
        if (switchError == null) ShowState(target); // every step succeeded, so there is no need to ask gh again
        else Refresh();
    }

    async void SyncFolders()
    {
        busy = true;
        switchError = null;
        folderError = null;
        try { await Task.Run(() => Folders.Sync(profiles)); }
        catch (CommandException ex) { folderError = ex.Message; }
        busy = false;
        Refresh();
    }

    // Shows what is really active, not what was last clicked.
    async void Refresh()
    {
        if (busy || dialogOpen || settle.IsEnabled) return;
        Profile now = null;
        string error = null;
        try { now = await Task.Run(() => GitHub.Current()); }
        catch (CommandException ex) { error = ex.Message; }
        if (busy || dialogOpen || settle.IsEnabled) return; // the user moved on while this was reading
        if (error != null) { SetStatus(error, true); return; }

        ShowState(now);
    }

    void ShowState(Profile now)
    {
        var login = activeLogin = now.Login;
        var i = profiles.FindIndex(p => p.Login == login);
        if (i >= 0) selected = i;
        ShowSelected(false);
        SetTray(i);
        if (switchError != null) SetStatus("Could not switch. " + switchError, true);
        else if (folderError != null) SetStatus("Could not update folders. " + folderError, true);
        else if (profiles.Count == 0) SetStatus("Add a profile to start.", false);
        else if (i < 0) SetStatus((login == null ? "Not signed in." : "Signed in as @" + login + ".") + " Click the roller to use this profile.", true);
        else if (profiles[i].Name != now.Name || profiles[i].Email != now.Email)
            SetStatus("Git has a different name or email. Click the roller to fix it.", true);
        else SetStatus("Active", false);
    }

    void SetStatus(string text, bool problem)
    {
        var s = Get<TextBlock>("Status");
        s.Text = text;
        s.Foreground = problem ? new SolidColorBrush(MediaColor.FromRgb(0xA8, 0x32, 0x1C)) : (System.Windows.Media.Brush)win.FindResource("Ink");
    }

    static MediaColor Accent(int i) { return Accents[i % Accents.Length]; }

    static string InitialOf(Profile p) { return System.Globalization.StringInfo.GetNextTextElement(p.Label).ToUpper(); }

    void ShowSelected(bool animate)
    {
        var has = profiles.Count > 0;
        var p = has ? profiles[selected] : new Profile { Label = "No profiles", Login = "", Name = "", Email = "" };
        var accent = new SolidColorBrush(has ? Accent(selected) : Colors.Gray);
        Get<Border>("Badge").Background = accent;
        Get<Border>("Marker").BorderBrush = accent;
        Get<TextBlock>("Initial").Text = has ? InitialOf(p) : "";
        Get<TextBlock>("Label").Text = p.Label;
        Get<TextBlock>("Login").Text = has ? "@" + p.Login : "";
        Get<TextBlock>("Person").Text = p.Name;
        Get<TextBlock>("Email").Text = p.Email;
        Get<Button>("Up").IsEnabled = selected > 0;
        Get<Button>("Down").IsEnabled = selected < profiles.Count - 1;
        Get<TextBlock>("Linked").Text = p.Folders.Count == 0 ? ""
            : "Always used in " + (p.Folders.Count == 1 ? p.Folders[0] : p.Folders.Count + " folders");
        Get<TextBlock>("Linked").ToolTip = p.Folders.Count == 0 ? null : string.Join("\n", p.Folders);
        Get<Button>("Folders").IsEnabled = Get<Button>("Edit").IsEnabled = Get<Button>("Remove").IsEnabled = has;

        // Two blank rows sit above the first profile; the roller shows one row above and below the middle.
        var y = -(selected + 1) * RowHeight - 5;
        var time = TimeSpan.FromMilliseconds(animate && SystemParameters.ClientAreaAnimation ? 170 : 0);
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(y, time) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
    }

    void Rebuild()
    {
        selected = Math.Max(0, Math.Min(selected, profiles.Count - 1));
        var strip = Get<StackPanel>("Strip");
        strip.Children.Clear();
        for (var i = -2; i < profiles.Count + 2; i++)
            strip.Children.Add(Row(i >= 0 && i < profiles.Count ? profiles[i].Label : ""));

        var menu = tray.ContextMenuStrip.Items;
        menu.Clear();
        for (var i = 0; i < profiles.Count; i++)
        {
            var index = i;
            menu.Add(new Forms.ToolStripMenuItem(profiles[i].Label.Replace("&", "&&"), null, (s, e) =>
            {
                if (dialogOpen) return;
                if (index != selected) Move(index - selected);
                else SwitchToSelected();
            }));
        }
        menu.Add(new Forms.ToolStripSeparator());
        menu.Add("Open", null, (s, e) => ShowWindow());
        menu.Add("Exit", null, (s, e) => { exiting = true; Application.Current.Shutdown(); });
        ShowSelected(false);
    }

    static UIElement Row(string text)
    {
        var row = new Grid { Height = RowHeight };
        // Grooves divide the row height evenly, so they run on without a seam as the roller turns.
        var groove = new DrawingBrush(new GeometryDrawing(new SolidColorBrush(MediaColor.FromRgb(0x0C, 0x0F, 0x11)), null,
            new RectangleGeometry(new Rect(0, 0, 14, 3))))
        {
            TileMode = TileMode.Tile,
            Viewbox = new Rect(0, 0, 14, 8), ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 14, 8), ViewportUnits = BrushMappingMode.Absolute
        };
        foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            row.Children.Add(new System.Windows.Shapes.Rectangle { Width = 14, HorizontalAlignment = side, Fill = groove });
        row.Children.Add(new TextBlock
        {
            Text = text,
            Margin = new Thickness(20, 0, 20, 0),
            FontFamily = new System.Windows.Media.FontFamily("Bahnschrift"),
            FontSize = 20,
            Foreground = System.Windows.Media.Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return row;
    }

    void AddProfile()
    {
        if (busy) return;
        string before;
        try { before = GitHub.ActiveLogin(); }
        catch (CommandException ex) { SetStatus(ex.Message, true); return; }
        var added = OpenDialog(null);
        if (added == null)
        {
            // Signing in makes the new account active, so cancelling afterwards must put the old one back.
            try { if (before != null && GitHub.ActiveLogin() != before) GitHub.SwitchLogin(before); }
            catch (CommandException) { } // Refresh shows the real state
            Refresh();
            return;
        }
        profiles.Add(added);
        Store.Save(profiles);
        selected = profiles.Count - 1;
        Rebuild();
        SwitchToSelected();
    }

    void EditProfile()
    {
        if (busy) return;
        var edited = OpenDialog(profiles[selected]);
        if (edited == null) return;
        profiles[selected] = edited;
        Store.Save(profiles);
        Rebuild();
        if (activeLogin == edited.Login) SwitchToSelected();
        else SyncFolders();
    }

    void EditFolders()
    {
        if (busy) return;
        settle.Stop();
        dialogOpen = true;
        bool changed;
        try { changed = FoldersDialog.Show(win, profiles, profiles[selected]); }
        finally { dialogOpen = false; }
        if (!changed) { Refresh(); return; }
        Store.Save(profiles);
        SyncFolders();
    }

    void RemoveProfile()
    {
        if (busy) return;
        settle.Stop();
        var p = profiles[selected];
        if (profiles.Count > 1 && activeLogin == p.Login)
        {
            // Removing the active one would leave the roller pointing at an account that is not in use.
            var other = profiles[selected == 0 ? 1 : selected - 1];
            if (!Confirm("Remove " + p.Label + " and switch to " + other.Label + "?")) return;
            profiles.Remove(p);
            selected = profiles.IndexOf(other);
            Store.Save(profiles);
            Rebuild();
            SwitchToSelected();
            return;
        }
        if (!Confirm("Remove " + p.Label + " from this app?")) return;
        profiles.Remove(p);
        Store.Save(profiles);
        Rebuild();
        SyncFolders();
    }

    bool Confirm(string question)
    {
        dialogOpen = true;
        try
        {
            return MessageBox.Show(win, question + "\n\nNothing on GitHub is deleted.", Title,
                MessageBoxButton.OKCancel) == MessageBoxResult.OK;
        }
        finally { dialogOpen = false; }
    }

    Profile OpenDialog(Profile edit)
    {
        settle.Stop();
        dialogOpen = true;
        try { return ProfileDialog.Show(win, profiles, edit); }
        finally { dialogOpen = false; }
    }

    static string StartupCommand { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"; } }

    static bool OpensAtStartup
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue("GitHubProfileSwitch") as string) == StartupCommand; }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) k.SetValue("GitHubProfileSwitch", StartupCommand);
                else k.DeleteValue("GitHubProfileSwitch", false);
        }
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    void SetTray(int active)
    {
        for (var i = 0; i < profiles.Count; i++)
            ((Forms.ToolStripMenuItem)tray.ContextMenuStrip.Items[i]).Checked = i == active;
        var c = active >= 0 ? Accent(active) : Colors.Gray;
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        using (var fill = new SolidBrush(System.Drawing.Color.FromArgb(c.R, c.G, c.B)))
        using (var font = new Font("Segoe UI", 20, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillEllipse(fill, 0, 0, 31, 31);
            g.DrawString(active >= 0 ? InitialOf(profiles[active]) : "?", font, System.Drawing.Brushes.White, new RectangleF(0, 0, 32, 32), center);
            var handle = bmp.GetHicon();
            var old = tray.Icon;
            using (var icon = Icon.FromHandle(handle)) tray.Icon = (Icon)icon.Clone();
            DestroyIcon(handle);
            if (old != null) old.Dispose();
        }
        var text = active >= 0 ? "GitHub: " + profiles[active].Label : Title;
        tray.Text = text;
    }

    // A short mechanical tick: a falling tone plus noise that dies away within 35 ms.
    static Stream ClickSound()
    {
        const int rate = 44100, count = rate * 35 / 1000;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF".ToCharArray()); w.Write(36 + count * 2); w.Write("WAVEfmt ".ToCharArray());
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data".ToCharArray()); w.Write(count * 2);
        var noise = new Random(1);
        for (var i = 0; i < count; i++)
        {
            var t = (double)i / rate;
            var v = Math.Sin(2 * Math.PI * (1900 - 20000 * t) * t) * 0.6 + (noise.NextDouble() * 2 - 1) * 0.4;
            w.Write((short)(v * Math.Exp(-t * 160) * 14000));
        }
        ms.Position = 0;
        return ms;
    }
}
