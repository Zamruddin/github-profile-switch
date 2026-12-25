using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Makes Git use a fixed profile inside linked folders, through Git's own conditional includes.
// The user's Git config gets one line pointing at our file; everything else lives in our folder.
public static class Folders
{
    // Matches every repository. A plain include.path could land in an [include] section above [user] and lose to it.
    const string Key = "includeIf.gitdir/i:**/.path";
    const string OurFiles = @"folders\.gitconfig$";
    static readonly string Index = Path.Combine(Store.Dir, "folders.gitconfig");

    // A folder belongs to one profile only. Returns the profile it was taken from, if any.
    public static Profile Link(List<Profile> all, Profile to, string folder)
    {
        folder = Path.GetFullPath(folder);
        Profile from = null;
        foreach (var p in all)
            if (p.Folders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)) > 0 && p != to) from = p;
        to.Folders.Add(folder);
        return from;
    }

    public static void Sync(List<Profile> all)
    {
        // Git uses the last match, so deeper folders go last and win over the folders around them.
        var links = all.SelectMany(p => p.Folders.Select(f => new { Profile = p, Folder = f })).OrderBy(l => l.Folder.Length).ToList();
        if (links.Count == 0)
        {
            if (GitHub.GitValue(Key) != null) GitHub.Run("git", "config", "--global", "--unset-all", Key, OurFiles);
            return;
        }

        var gh = GhPath();
        foreach (var p in links.Select(l => l.Profile).Distinct()) Write(ProfileFile(p), ProfileConfig(p, gh));
        Write(Index, string.Concat(links.Select(l =>
            "[includeIf " + Quote("gitdir/i:" + Pattern(l.Folder)) + "]\n\tpath = " + Quote(Slashes(ProfileFile(l.Profile))) + "\n")));

        if (IsLast()) return;
        if (GitHub.GitValue(Key) != null) GitHub.Run("git", "config", "--global", "--unset-all", Key, OurFiles);
        GitHub.Run("git", "config", "--global", "--add", Key, Slashes(Index));
    }

    // Our line must come after the settings it overrides.
    static bool IsLast()
    {
        if (GitHub.GitValue(Key) != Slashes(Index)) return false;
        var names = GitHub.Run("git", "config", "--global", "--no-includes", "--name-only", "--list").Split('\n').Select(n => n.Trim()).ToList();
        return !names.Skip(names.FindLastIndex(n => n.Equals(Key, StringComparison.OrdinalIgnoreCase)))
            .Any(n => n.StartsWith("user.") || n.StartsWith("credential."));
    }

    static string ProfileConfig(Profile p, string gh)
    {
        // This name goes into a shell command below.
        if (!Regex.IsMatch(p.Login, @"^[A-Za-z0-9_-]+$")) throw new CommandException("Unexpected GitHub username: " + p.Login);
        // gh's own Git helper only knows the active account, so ask for this account's token by name.
        var helper = "!f() { test \"$1\" = get || exit 0; t=$('" + Slashes(gh).Replace("'", "'\\''") +
            "' auth token --hostname github.com --user " + p.Login + ") || exit 1; echo username=" + p.Login + "; echo \"password=$t\"; }; f";
        return "[user]\n\tname = " + Quote(p.Name) + "\n\temail = " + Quote(p.Email) +
            "\n[credential \"https://github.com\"]\n\thelper = \"\"\n\thelper = " + Quote(helper) + "\n";
    }

    public static string GhPath()
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(d => d.Trim().Trim('"'))
            .Where(d => d != "").Select(d => d.TrimEnd('\\') + "\\gh.exe").FirstOrDefault(File.Exists);
        if (path == null) throw new CommandException("GitHub CLI is not installed. Get it from https://cli.github.com, then open this app again.");
        return path;
    }

    static string ProfileFile(Profile p) { return Path.Combine(Store.Dir, "profile-" + p.Login + ".gitconfig"); }

    static string Slashes(string path) { return path.Replace('\\', '/'); }

    // [ is allowed in Windows folder names but starts a character set in a Git pattern.
    static string Pattern(string folder) { return Slashes(folder).TrimEnd('/').Replace("[", "\\[") + "/"; }

    static string Quote(string value) { return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    static void Write(string file, string text)
    {
        Directory.CreateDirectory(Store.Dir);
        File.WriteAllText(file, text, new UTF8Encoding(false)); // Git rejects a byte order mark in some versions
    }
}
