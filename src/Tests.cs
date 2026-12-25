using System;
using System.Collections.Generic;
using System.IO;

// Run through test.ps1, which points gh, git and the app at a throwaway folder.
static class Tests
{
    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) Environment.ExitCode = 1;
    }

    static bool IdentityMatches(Profile p)
    {
        return GitHub.GitValue("user.name") == p.Name && GitHub.GitValue("user.email") == p.Email;
    }

    static string Ask(string folder, string input, params string[] args)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git",
            "-C " + GitHub.Quote(folder) + " " + string.Join(" ", args)) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true });
        p.StandardInput.Write(input);
        p.StandardInput.Close();
        return p.StandardOutput.ReadToEnd().Trim();
    }

    // Who Git would commit and push as in this folder.
    static string Who(string folder)
    {
        var login = System.Text.RegularExpressions.Regex.Match(
            Ask(folder, "protocol=https\nhost=github.com\n\n", "credential", "fill"), "password=(.*)").Groups[1].Value.Trim();
        return Ask(folder, "", "config", "user.email") + " " + login;
    }

    static string Repo(string path)
    {
        Directory.CreateDirectory(path);
        Ask(path, "", "init", "-q");
        return path;
    }

    static void FolderTests(Profile a, Profile b)
    {
        const string A = "a@example.com fake-a", B = "b@example.com fake-b";
        var all = new List<Profile> { a, b };
        var root = Path.Combine(Store.Dir, "My Work [2026]");
        string inside = Repo(root + @"\one"), nested = Repo(root + @"\mine\two"), similar = Repo(root + " old"), outside = Repo(Store.Dir + @"\other");

        Folders.Link(all, b, root);
        Folders.Sync(all); // before any switch, so Git has no GitHub sign-in settings yet
        Check(Ask(inside, "", "config", "user.email") == b.Email, "folder can be linked before the first switch");
        GitHub.Apply(a, all);
        Check(Who(inside) == B, "linked folder keeps its profile while another is active");
        Check(Who(outside) == A && Who(similar) == A, "other folders follow the roller");

        Folders.Link(all, a, root + @"\mine");
        GitHub.Apply(b, all);
        Check(Who(nested) == A && Who(inside) == B && Who(outside) == B, "deeper folder wins over the one around it");

        Check(Folders.Link(all, a, root.ToUpper()) == b && b.Folders.Count == 0 && a.Folders.Count == 2, "linking again moves the folder");
        Folders.Sync(all);
        Check(Who(inside) == A, "moved folder uses its new profile");

        a.Folders.Clear();
        Folders.Sync(all);
        Check(Who(inside) == B && !File.ReadAllText(Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL")).Contains("includeIf"),
            "unlinking leaves nothing in the Git config");
    }

    static void UpdateTests()
    {
        const string Json = "{\"tag_name\":\"v1.10.0\",\"assets\":[{\"name\":\"Setup.exe\",\"digest\":\"sha256:AB\",\"browser_download_url\":\"https://github.com/Zamruddin/github-profile-switch/releases/download/v1.10.0/Setup.exe\"}]}";
        Check(Updater.Parse(Json, new Version("1.9.0.0")) != null, "1.10 is newer than 1.9");
        Check(Updater.Parse(Json, new Version("1.10.0.0")) == null, "same version is not an update");
        Check(Updater.Parse(Json.Replace("github.com/Zam", "example.com/Zam"), new Version("1.0")) == null, "download from another site is refused");
        Check(Updater.Parse(Json.Replace("\"sha256:AB\"", "null"), new Version("1.0")) == null, "release without a checksum is refused");

        var real = Updater.Find(new Version("1.0.0.0")); // needs internet
        var file = Updater.Download(real);
        Check(new FileInfo(file).Length > 1000000, "real release downloads and matches its checksum");
        real.Sha256 = new string('0', 64);
        var refused = false;
        try { Updater.Download(real); } catch (System.Net.WebException) { refused = true; }
        Check(refused && !File.Exists(file), "download with a wrong checksum is deleted");
    }

    static void Main()
    {
        if (Environment.GetEnvironmentVariable("GHSWITCH_HOME") == null) throw new Exception("Use test.ps1");
        var a = new Profile { Label = "Personal", Login = "alice-test", Name = "Alice \"Al\" O'Neil", Email = "a@example.com" };
        var b = new Profile { Label = "Official", Login = "bob-test", Name = "बॉब C:\\x\\", Email = "b@example.com" };

        var all = new List<Profile> { a, b };
        FolderTests(a, b);

        GitHub.Apply(a, all);
        Check(GitHub.ActiveLogin() == a.Login && IdentityMatches(a), "switch to first, name with quotes");
        GitHub.Apply(b, all);
        Check(GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "switch to second, unicode and trailing backslash");

        var failed = false;
        try { GitHub.Apply(new Profile { Login = "nobody", Name = "N", Email = "n@example.com" }, all); }
        catch (CommandException) { failed = true; }
        Check(failed && GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "unknown account changes nothing");

        // A leftover lock file makes git refuse to write, after gh has already switched.
        var gitLock = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL") + ".lock";
        File.WriteAllText(gitLock, "");
        failed = false;
        try { GitHub.Apply(a, all); } catch (CommandException) { failed = true; }
        File.Delete(gitLock);
        Check(failed && GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "git failure puts the account back");

        Store.Save(new List<Profile> { a });
        Store.Save(new List<Profile> { a, b });
        UpdateTests();
        var loaded = Store.Load();
        File.WriteAllText(Store.FilePath, "<ArrayOfProfile><Profile><Label>L</Label><Login>x</Login></Profile></ArrayOfProfile>");
        Check(Store.Load()[0].Folders.Count == 0, "profiles saved by version 1.0 still load");
        Check(loaded.Count == 2 && loaded[0].Name == a.Name && loaded[1].Name == b.Name, "profiles save and load");
    }
}
