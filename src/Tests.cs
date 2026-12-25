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

    static void Main()
    {
        if (Environment.GetEnvironmentVariable("GHSWITCH_HOME") == null) throw new Exception("Use test.ps1");
        var a = new Profile { Label = "Personal", Login = "alice-test", Name = "Alice \"Al\" O'Neil", Email = "a@example.com" };
        var b = new Profile { Label = "Official", Login = "bob-test", Name = "बॉब C:\\x\\", Email = "b@example.com" };

        GitHub.Apply(a);
        Check(GitHub.ActiveLogin() == a.Login && IdentityMatches(a), "switch to first, name with quotes");
        GitHub.Apply(b);
        Check(GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "switch to second, unicode and trailing backslash");

        var failed = false;
        try { GitHub.Apply(new Profile { Login = "nobody", Name = "N", Email = "n@example.com" }); }
        catch (CommandException) { failed = true; }
        Check(failed && GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "unknown account changes nothing");

        // A leftover lock file makes git refuse to write, after gh has already switched.
        var gitLock = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL") + ".lock";
        File.WriteAllText(gitLock, "");
        failed = false;
        try { GitHub.Apply(a); } catch (CommandException) { failed = true; }
        File.Delete(gitLock);
        Check(failed && GitHub.ActiveLogin() == b.Login && IdentityMatches(b), "git failure puts the account back");

        Store.Save(new List<Profile> { a });
        Store.Save(new List<Profile> { a, b });
        var loaded = Store.Load();
        Check(loaded.Count == 2 && loaded[0].Name == a.Name && loaded[1].Name == b.Name, "profiles save and load");
    }
}
