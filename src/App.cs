using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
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
[assembly: AssemblyVersion("1.0.0.0")]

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
    string activeLogin;
    string switchError; // stays on screen until the next attempt
    int selected, wheel;
    bool busy, dialogOpen, exiting, trayHintShown;

    T Get<T>(string name) { return (T)win.FindName(name); }

    [STAThread]
    static void Main(string[] args)
    {
        bool first;
        using (var mutex = new Mutex(true, "GitHubProfileSwitch", out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "GitHubProfileSwitch.Show"))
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
        Get<Button>("Remove").Click += (s, e) => RemoveProfile();

        var startup = Get<CheckBox>("Startup");
        startup.IsChecked = OpensAtStartup;
        startup.Checked += (s, e) => OpensAtStartup = true;
        startup.Unchecked += (s, e) => OpensAtStartup = false;

        win.Closing += OnClosing;
        win.Activated += (s, e) => Refresh(); // the account may have been changed in a terminal
        tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
        tray.ContextMenuStrip = new Forms.ContextMenuStrip();

        Rebuild();
        SetTray(-1);
        SetStatus("Checking…", false);
        Refresh();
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
        click.Play();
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
        Profile target;
        do
        {
            target = profiles[selected];
            SetStatus("Switching…", false);
            try { await Task.Run(() => GitHub.Apply(target)); }
            catch (CommandException ex) { switchError = ex.Message; break; }
        } while (selected < profiles.Count && target != profiles[selected]);
        settle.Stop();
        busy = false;
        Refresh();
    }

    // Shows what is really active, not what was last clicked.
    async void Refresh()
    {
        if (busy || dialogOpen || settle.IsEnabled) return;
        string login = null, name = null, email = null, error = null;
        try
        {
            await Task.Run(() =>
            {
                login = GitHub.ActiveLogin();
                name = GitHub.GitValue("user.name");
                email = GitHub.GitValue("user.email");
            });
        }
        catch (CommandException ex) { error = ex.Message; }
        if (busy || dialogOpen || settle.IsEnabled) return; // the user moved on while this was reading
        if (error != null) { SetStatus(error, true); return; }

        activeLogin = login;
        var i = profiles.FindIndex(p => p.Login == login);
        if (i >= 0) selected = i;
        ShowSelected(false);
        SetTray(i);
        if (switchError != null) SetStatus("Could not switch. " + switchError, true);
        else if (profiles.Count == 0) SetStatus("Add a profile to start.", false);
        else if (i < 0) SetStatus((login == null ? "Not signed in." : "Signed in as @" + login + ".") + " Click the roller to use this profile.", true);
        else if (profiles[i].Name != name || profiles[i].Email != email)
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
        Get<Button>("Edit").IsEnabled = Get<Button>("Remove").IsEnabled = has;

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
        else Refresh();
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
        Refresh();
    }

    bool Confirm(string question)
    {
        return MessageBox.Show(win, question + "\n\nNothing on GitHub is deleted.", Title,
            MessageBoxButton.OKCancel) == MessageBoxResult.OK;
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
