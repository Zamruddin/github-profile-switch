using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

// Adds a profile (browser sign-in, then details) or edits one (details only).
public class ProfileDialog
{
    readonly Window win = (Window)App.LoadXaml("dialog.xaml");
    readonly List<Profile> existing;
    Process login;
    string lastLine = "";
    bool closed;
    Profile result;

    T Get<T>(string name) { return (T)win.FindName(name); }

    ProfileDialog(Window owner, List<Profile> existing, Profile edit)
    {
        this.existing = existing;
        win.Owner = owner;
        win.Title = edit == null ? "Add profile" : "Edit profile";
        win.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) win.Close(); };
        win.Closed += (s, e) =>
        {
            closed = true;
            if (login != null && !login.HasExited) login.Kill();
        };
        if (edit != null) ShowDetails(edit);
        else win.Loaded += (s, e) => SignIn();
    }

    public static Profile Show(Window owner, List<Profile> existing, Profile edit)
    {
        var d = new ProfileDialog(owner, existing, edit);
        d.win.ShowDialog();
        return d.result;
    }

    async void SignIn()
    {
        var message = Get<TextBlock>("Message");
        var open = Get<Button>("Open");
        string code = null;
        open.Click += (s, e) =>
        {
            try { Clipboard.SetText(code); }
            catch (System.Runtime.InteropServices.COMException) { } // clipboard busy: the code is still on screen
            Process.Start("https://github.com/login/device");
            message.Text = "Waiting for you to finish on GitHub…";
        };
        try
        {
            var before = await Task.Run(() => GitHub.ActiveLogin());
            if (closed) return;
            login = GitHub.StartLogin(
                c => win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    code = c;
                    Get<TextBox>("Code").Text = c;
                    open.IsEnabled = true;
                })),
                line => lastLine = line);
            await Task.Run(() => login.WaitForExit());
            if (closed) return;
            if (login.ExitCode != 0) throw new CommandException("Sign-in did not finish. " + lastLine);

            var now = await Task.Run(() => GitHub.ActiveLogin());
            if (existing.Any(p => p.Login == now))
            {
                if (before != null && before != now) await Task.Run(() => GitHub.SwitchLogin(before));
                throw new CommandException("@" + now + " is already added. Switch to the other account on github.com, then try Add profile again.");
            }
            var found = await Task.Run(() => GitHub.Describe(now));
            if (!closed) ShowDetails(found);
        }
        catch (CommandException ex)
        {
            Get<TextBox>("Code").Text = "";
            open.IsEnabled = false;
            message.Text = ex.Message;
        }
    }

    void ShowDetails(Profile p)
    {
        Get<StackPanel>("SignIn").Visibility = Visibility.Collapsed;
        Get<StackPanel>("Details").Visibility = Visibility.Visible;
        Get<TextBlock>("Account").Text = "GitHub account: @" + p.Login;
        TextBox label = Get<TextBox>("Label"), name = Get<TextBox>("Person"), email = Get<TextBox>("Email");
        var save = Get<Button>("Save");
        save.IsDefault = true;
        TextChangedEventHandler check = (s, e) => save.IsEnabled =
            label.Text.Trim() != "" && name.Text.Trim() != "" && email.Text.Trim().IndexOf('@') > 0;
        label.TextChanged += check;
        name.TextChanged += check;
        email.TextChanged += check;
        label.Text = p.Label;
        name.Text = p.Name;
        email.Text = p.Email;
        label.Focus();
        var hide = Get<Button>("Private");
        hide.Click += async (s, e) =>
        {
            hide.IsEnabled = false;
            try { email.Text = await Task.Run(() => GitHub.PrivateEmail(p.Login)); }
            catch (CommandException ex) { Get<TextBlock>("PrivateNote").Text = "Could not get it. " + ex.Message; }
            hide.IsEnabled = true;
        };
        save.Click += (s, e) =>
        {
            result = new Profile { Login = p.Login, Label = label.Text.Trim(), Name = name.Text.Trim(), Email = email.Text.Trim(), Folders = p.Folders };
            win.Close();
        };
    }
}
