using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

public class Profile
{
    public string Label { get; set; }
    public string Login { get; set; }
    public string Name { get; set; }
    public string Email { get; set; }
}

public static class Store
{
    // GHSWITCH_HOME lets the tests run without touching real profiles.
    static readonly string Dir = Environment.GetEnvironmentVariable("GHSWITCH_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitHubProfileSwitch");
    public static readonly string FilePath = Path.Combine(Dir, "profiles.xml");
    static readonly XmlSerializer Xml = new XmlSerializer(typeof(List<Profile>));

    public static List<Profile> Load()
    {
        using (var f = File.OpenRead(FilePath)) return (List<Profile>)Xml.Deserialize(f);
    }

    public static void Save(List<Profile> profiles)
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        using (var f = File.Create(tmp)) Xml.Serialize(f, profiles);
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
        else File.Move(tmp, FilePath);
    }
}

public class CommandException : Exception
{
    public CommandException(string message) : base(message) { }
}

public static class GitHub
{
    public static string ActiveLogin()
    {
        string login;
        return Try(out login, "gh", "config", "get", "user", "-h", "github.com") ? login : null;
    }

    public static string GitValue(string key)
    {
        string value;
        return Try(out value, "git", "config", "--global", "--get", key) ? value : null;
    }

    public static void SwitchLogin(string login)
    {
        Run("gh", "auth", "switch", "--hostname", "github.com", "--user", login);
    }

    // All or nothing: a half-done switch would push as one person and commit as another.
    public static void Apply(Profile p)
    {
        string login = ActiveLogin(), name = GitValue("user.name"), email = GitValue("user.email");
        try
        {
            if (login != p.Login) SwitchLogin(p.Login);
            Run("gh", "auth", "setup-git", "--hostname", "github.com");
            SetGitValue("user.name", p.Name);
            SetGitValue("user.email", p.Email);
        }
        catch
        {
            Undo(() => { if (login != null && login != ActiveLogin()) SwitchLogin(login); });
            Undo(() => SetGitValue("user.name", name));
            Undo(() => SetGitValue("user.email", email));
            throw;
        }
    }

    static void Undo(Action step)
    {
        try { step(); } catch (CommandException) { } // the original error is the one worth showing
    }

    static void SetGitValue(string key, string value)
    {
        if (value != null) Run("git", "config", "--global", "--replace-all", key, value);
        else if (GitValue(key) != null) Run("git", "config", "--global", "--unset-all", key);
    }

    // Suggested commit details for the signed-in account.
    public static Profile Describe(string login)
    {
        var f = Run("gh", "api", "user", "--jq",
            "[.name // .login, .email // \"\", (.id | tostring)] | @tsv").Split('\t');
        return new Profile
        {
            Label = "",
            Login = login,
            Name = f[0],
            Email = f[1] != "" ? f[1] : f[2] + "+" + login + "@users.noreply.github.com"
        };
    }

    public static Process StartLogin(Action<string> onCode, Action<string> onLine)
    {
        var p = new Process { StartInfo = Info("gh", new[] { "auth", "login", "--hostname", "github.com",
            "--git-protocol", "https", "--skip-ssh-key", "--web" }), EnableRaisingEvents = true };
        DataReceivedEventHandler read = (s, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            onLine(e.Data);
            var m = Regex.Match(e.Data, @"\b[A-Z0-9]{4}-[A-Z0-9]{4}\b");
            if (m.Success) onCode(m.Value);
        };
        p.OutputDataReceived += read;
        p.ErrorDataReceived += read;
        Start(p);
        p.StandardInput.Close();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    static string Run(string exe, params string[] args)
    {
        string output;
        if (!Try(out output, exe, args)) throw new CommandException(output == "" ? exe + " failed." : output);
        return output;
    }

    // On failure, output holds the error text. No timeout: killing gh mid-refresh can lose a sign-in.
    static bool Try(out string output, string exe, params string[] args)
    {
        using (var p = new Process { StartInfo = Info(exe, args) })
        {
            Start(p);
            p.StandardInput.Close();
            var err = p.StandardError.ReadToEndAsync();
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            output = (p.ExitCode == 0 ? text : err.Result).Trim();
            return p.ExitCode == 0;
        }
    }

    static void Start(Process p)
    {
        try { p.Start(); }
        catch (Win32Exception)
        {
            throw new CommandException(p.StartInfo.FileName == "gh"
                ? "GitHub CLI is not installed. Get it from https://cli.github.com, then open this app again."
                : "Git is not installed. Get it from https://git-scm.com, then open this app again.");
        }
    }

    static ProcessStartInfo Info(string exe, string[] args)
    {
        return new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
    }

    // Windows argument rules: double the backslashes that sit before a quote, then escape the quote.
    public static string Quote(string arg)
    {
        return "\"" + Regex.Replace(Regex.Replace(arg, "(\\\\*)\"", "$1$1\\\""), @"(\\+)$", "$1$1") + "\"";
    }
}
