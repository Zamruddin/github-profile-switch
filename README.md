# GitHub Profile Switch

A small Windows app for people with more than one GitHub account. Turn the roller to Personal or Official, and your next commits and pushes use that account.

![The app window: a roller set to Official on the left, and that profile's details on the right](docs/screenshot.png)

## Features

- **One-step switching:** changes the active GitHub account and the name and email on your commits together. If any part fails, it puts the previous profile back.
- **Linked folders:** choose a folder such as `D:\Work`, and projects inside it always use the profile you pick, even if you forget to switch.
- **Roller control:** scroll it, use the up/down buttons or press the arrow keys. It clicks as it turns, and you can turn the sound off.
- **Runs in the background:** switch with **Ctrl+Alt+G** or from the icon near the clock, without opening the window.
- **Private email:** one button fills in GitHub's no-reply address, so your own email stays out of public commits.
- **Updates itself:** when a new version is released here, the app tells you and installs it with one click.
- **Open at startup:** optional.
- **No passwords stored:** you sign in through your browser, and [GitHub CLI](https://cli.github.com) keeps the sign-ins.

## Install

1. Download **GitHub.Profile.Switch.Setup.exe** from the [latest release](https://github.com/Zamruddin/github-profile-switch/releases/latest).
2. Run it and follow the steps. It installs for your Windows user only.

The installer is not code-signed, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**.

You need Windows 10 or 11, [Git](https://git-scm.com) and [GitHub CLI](https://cli.github.com). Setup offers to install Git and GitHub CLI if they are missing.

## Use

1. Open the app. If you are already signed in to GitHub CLI, that account is added for you. Click **Edit** to give it a label.
2. In your browser, switch to your other GitHub account.
3. Click **Add profile**, then **Copy code and open GitHub**, and paste the code there.
4. Give the profile a label, check the commit name and email, and save.
5. Turn the roller to switch. The right side shows **Active** when the switch is done.

### Link a folder to a profile

Turn the roller to the profile and click **Folders**. Drag folders from Explorer onto the list, or click **Add folders** and pick one or several. A folder can be one project or hold many. If one linked folder is inside another, the inner one wins.

This uses Git's own settings, so it works even when the app is closed. It covers commits, pushes, pulls and clones. `gh` commands you type yourself still use the active profile.

Closing the window keeps the app running near the clock. To quit, right-click its icon and choose **Exit**.

## Good to know

- The active profile applies to every project outside your linked folders until you switch again.
- A project with its own `user.name` or `user.email` keeps using those.
- Only `https://github.com/...` remotes switch, in linked folders too. `git@github.com:...` (SSH) remotes use your SSH key instead.
- Switching runs `gh auth setup-git`, so GitHub CLI handles Git sign-in for github.com.
- It does not change which account is signed in on github.com in your browser.
- **Remove** takes a profile out of the app. To sign out as well, run `gh auth logout`.

The app asks GitHub for its latest release when it starts and once an hour. It downloads an update only when you click **Update**, and checks the file against GitHub's checksum before running it.

The app saves labels, usernames, names and emails in `%APPDATA%\GitHubProfileSwitch`. They stay there after you uninstall, but folder links are removed from Git.

## Build from source

The app is C# and WPF, built with the compiler included in Windows. You don't need Visual Studio or the .NET SDK. Run these in PowerShell:

| Command | What it does |
| --- | --- |
| `.\build.ps1` | Builds `GitHubProfileSwitch.exe`. Exit the app first. |
| `.\test.ps1` | Checks switching, linked folders and updates, using fake accounts in a temp folder. Needs internet. |
| `.\build-setup.ps1` | Builds the installer into `dist`. Needs [Inno Setup 6](https://jrsoftware.org/isinfo.php) in `.tools\InnoSetup`. |
| `.\test-setup.ps1` | Installs and uninstalls a separately named test copy. |

## Release a new version

1. Raise `AssemblyVersion` in `src\App.cs`, then run `build.ps1` and `build-setup.ps1`.
2. Create a GitHub release tagged with the same version, such as `v1.3.0`, and attach the installer from `dist`.

Installed apps pick up the release, not each push.

## License

[MIT](LICENSE). You are free to use, change and share this, as long as you keep the copyright notice.

---

This is an independent project, not made or endorsed by GitHub.
