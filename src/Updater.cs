using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

public class Update
{
    public Version Version;
    public string Url, Sha256;
}

// Finds and downloads new releases of this app.
public static class Updater
{
    const string Repo = "Zamruddin/github-profile-switch";
    static readonly string Dir = Path.Combine(Store.Dir, "update");

    // Returns null when this version is the newest.
    public static Update Find(Version current)
    {
        string json;
        using (var web = Client()) json = web.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
        return Parse(json, current);
    }

    public static Update Parse(string json, Version current)
    {
        var release = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
        Version version;
        if (!Version.TryParse(((string)release["tag_name"]).TrimStart('v'), out version) || version <= current) return null;
        var setup = ((object[])release["assets"]).Cast<Dictionary<string, object>>()
            .FirstOrDefault(a => ((string)a["name"]).EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (setup == null) return null; // the release is still being uploaded
        var digest = setup["digest"] as string;
        var url = (string)setup["browser_download_url"];
        if (digest == null || !digest.StartsWith("sha256:") || !url.StartsWith("https://github.com/" + Repo + "/releases/download/")) return null;
        return new Update { Version = version, Url = url, Sha256 = digest.Substring(7) };
    }

    // The file is about to be run, so it must match the checksum GitHub published for it.
    public static string Download(Update update)
    {
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, "Setup-" + update.Version + ".exe");
        using (var web = Client()) web.DownloadFile(update.Url, file);
        string hash;
        using (var sha = SHA256.Create())
        using (var f = File.OpenRead(file)) hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
        if (hash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase)) return file;
        File.Delete(file);
        throw new WebException("The download was damaged. Try again.");
    }

    public static void CleanUp()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
        catch (IOException) { } // Setup may still be closing; the next start gets it
        catch (UnauthorizedAccessException) { }
    }

    static WebClient Client()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; // off by default for apps built this way
        var web = new WebClient();
        web.Headers["User-Agent"] = "GitHubProfileSwitch"; // GitHub rejects requests without one
        return web;
    }
}
