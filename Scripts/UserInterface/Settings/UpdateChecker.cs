using Godot;
using LibGit2Sharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ReleaseData = GithubHelper.ReleaseData;

public partial class UpdateChecker : Control
{
	[Export]
	Label failMsg;
	[Export]
	Control updateBtn;
	[Export]
	Control releaseParent;
	[Export]
	PackedScene releaseScene;
	[Export]
	Label currentVersionLabel;
	List<Control> releaseEntries = [];

	public override void _Ready()
	{
		CheckForUpdates();
		currentVersionLabel?.Text = AppConfig.PegLegVersion.ToString();
	}

	bool isChecking = false;
	ReleaseData? possibleLatestRelease;
	bool latestIsBreakpoint = false;
	public async void CheckForUpdates()
	{
		if (isChecking)
			return;
		isChecking = true;
		try
		{
			failMsg.Text = "Loading...";
			failMsg.Visible = true;
			releaseParent.Visible = false;
			updateBtn.Visible = false;
			possibleLatestRelease = null;
			var currentVer = AppConfig.PegLegVersion;

			bool useBeta = currentVer.IsBeta;
			try
			{
				var releases = await GithubHelper.FetchReleases("TomatechGames", "PegLeg");
				if (releases.Length == 0)
				{
					failMsg.Text = "Problem when fetching releases\n(likely GitHub related)\nPlease wait a few minutes and try again";
					return;
				}

				var recentReleases = releases.Where(r => r.Version <= currentVer && (useBeta || !r.Version.IsBeta)).ToArray();
				if (recentReleases.Length > 5)
					recentReleases = recentReleases[..5];

				var futureReleases = releases.Where(r => r.Version > currentVer && (useBeta || !r.Version.IsBeta)).ToArray();
				if (futureReleases.Length > 0)
				{
					UpdateNotificationHook.SetNotifVisible();
					possibleLatestRelease = futureReleases[0];
					var breakpointRelease = futureReleases.LastOrDefault(r => r.body.Contains("BREAKPOINT"));
					latestIsBreakpoint = breakpointRelease != default && breakpointRelease == possibleLatestRelease;
					if (breakpointRelease != default)
						possibleLatestRelease = breakpointRelease;

					var lastNotifiedVer = GithubHelper.ReleaseVersion.ParseOrDefault(AppConfig.Get<string>("advanced", "lastUpdateNotification"));
					if (possibleLatestRelease.Value.Version > lastNotifiedVer)
					{
						AppConfig.Set("advanced", "lastUpdateNotification", possibleLatestRelease.Value.ToString());
						NotifyUpdate();
					}
					updateBtn.Visible = true;
				}

				recentReleases = [.. futureReleases, ..recentReleases];
				//show recent releases
				for (int i = 0; i < recentReleases.Length; i++)
				{
					if (i >= releaseEntries.Count)
					{
						var newRelease = releaseScene.Instantiate<Control>();
						releaseParent.AddChild(newRelease);
						releaseEntries.Add(newRelease);
					}
					var curReleaseEntry = releaseEntries[i];
					var release = recentReleases[i];
					curReleaseEntry.Visible = true;
					curReleaseEntry.GetNode<Label>("%Name").Text = (release.Version == currentVer ? "(Current) " : "") + release.name;
					//curReleaseEntry.GetNode<Label>("%Tag").Text = filteredReleases[i].tag_name;
					var link = curReleaseEntry.GetNode<LinkButton>("%TagAndLink");
					link.Text = release.tag_name;
					link.Uri = release.html_url;
					curReleaseEntry.GetNode<Label>("%Body").Text = release.body.FixNewlines();
					curReleaseEntry.GetNode<Control>("%Separator").Visible = i != (recentReleases.Length - 1);
				}
				for (int i = recentReleases.Length; i < releaseEntries.Count; i++)
				{
					releaseEntries[i].Visible = false;
				}

				failMsg.Visible = false;
				releaseParent.Visible = true;
			}
			catch (Exception ex)
			{
				failMsg.Text = "An Error occured while fetching versions";
				GD.PushWarning(ex);
			}
		}
		finally
		{
			isChecking = false;
		}
	}

	void NotifyUpdate()
	{
		if (possibleLatestRelease is not ReleaseData release)
			return;
#if GODOT_WINDOWS
		PromptUpdate();
#elif GODOT_ANDROID
		PromptUpdate();
#else
		var result = GenericConfirmationWindow.ShowConfirmation("Update Available", "Open GitHub", "Later", allowCancel: false, contextText: $"PegLeg {release.Version} is available to download from GitHub");
		if (result == true)
			OS.ShellOpen(release.html_url);
#endif
	}

	async void PromptUpdate()
	{
		if (possibleLatestRelease is not ReleaseData release)
			return;
		var result = await GenericConfirmationWindow.ShowConfirmation("Update Available", "Update", "Later", allowCancel: false,  contextText: $"PegLeg {release.Version} is available! Do you want to Update now?");
		if (result == true)
			DownloadAndRunInstaller();
	}

	[GeneratedRegex("`Flags:\\[(?:(\\w+(?:=\\w+)?),?)*\\]`")]
	private static partial Regex FlagParser();

	Dictionary<string, string> ReadReleaseFlags(string description)
	{
		if (description is null)
			return [];
		var match = FlagParser().Match(description);
		if (!match.Success)
			return [];
		Dictionary<string, string> results = [];
		foreach (var group in match.Groups.Values)
		{
			if (group.Value.Contains('='))
			{
				var split = group.Value.Split('=');
				results.Add(split[0], split[1]);
			}
			else
				results.Add(group.Value, null);
		}
		return results;
	}

	public async void DownloadAndRunInstaller()
	{
		if (possibleLatestRelease is not ReleaseData release)
			return;

		var flags = ReadReleaseFlags(release.body);
		if (flags.ContainsKey("BREAKPOINT") && !latestIsBreakpoint)
		{
			await GenericConfirmationWindow.ShowInfo("Due to some breaking changes made in these updates, you will need to update multiple times to be fully up-to-date");
		}
		if (flags.ContainsKey("ForceManual"))
		{
			var goToURL = await GenericConfirmationWindow.ShowConfirmation("Manual Update Required", contextText: "This update must be installed manually from the Releases Page", postiveText: "Open");
			if (goToURL == true)
				OS.ShellOpen(release.html_url);
			return;
		}

#if GODOT_WINDOWS
		var asset = release.assets?.FirstOrDefault(a => a.name.EndsWith(".msi")) ?? default;
		if (asset == default)
		{
			await GenericConfirmationWindow.ShowError("No installer file found");
			return;
		}
		try
		{
            var updatePath = Helpers.GlobalisePath($"user://Updates/Update-{release.Version}.msi");
			var updateFolder = Helpers.GlobalisePath("user://Updates");
			try
			{
				using var overlay = LoadingOverlay.CreateToken();
				if (!FileAccess.FileExists(updatePath))
				{
					if (!DirAccess.DirExistsAbsolute(updateFolder))
						DirAccess.MakeDirAbsolute(updateFolder);
					if (!await asset.DownloadAndValidate(Helpers.GlobalisePath(updatePath), overlay))
					{
						await GenericConfirmationWindow.ShowInfo("Failed to verify update integrity");
						return;
					}
					await Helpers.WaitForTimer(1);
				}
			}
			catch (Exception ex)
			{
				GD.PushError("Error when downloading desktop update:\n"+ex);
				await GenericConfirmationWindow.ShowError("An error occured when downloading the update");
				return;
			}

			OS.ShellOpen(updatePath);
			GetTree().Quit();

		}
		catch (Exception e)
		{
			GD.PushError(e);
			await GenericConfirmationWindow.ShowError("Update failed");
		}
#elif GODOT_ANDROID
        var asset = release.assets.FirstOrDefault(a => a.name.EndsWith(".apk"));
		if (asset == default)
        {
            await GenericConfirmationWindow.ShowError("No App Package (.apk file) found");
            return;
        }
        try
        {
            OS.ShellOpen(asset.browser_download_url);
            await GenericConfirmationWindow.ShowError("The App Package (.apk file) is being downloaded in your browser. Running it will install the update", "Download Started");
        }
		catch(Exception e)
        {
            GD.PushError(e);
            await GenericConfirmationWindow.ShowError("Update failed");
        }
#else
        await GenericConfirmationWindow.ShowError("Update unavailable on this platform", "Error     ");
#endif
	}

}
