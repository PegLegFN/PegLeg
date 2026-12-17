using Godot;
using LibGit2Sharp;
using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HttpClient = System.Net.Http.HttpClient;

#if TOOLS
[GlobalClass]
[Tool]
public partial class ReleaseTool : EditorScript
{
	Window window;
	Theme uiTheme;
	PackedScene uiScene;

	const string ghUser = "PegLegFN";
	const string ghRepo = "PegLeg";

	public override void _Run()
	{
		window?.QueueFree();
		window = new()
		{
			PopupWindow = true,
			Unresizable = true
		};

		uiScene ??= ResourceLoader.Load<PackedScene>("uid://hwjvtdiphc88");
		uiTheme ??= ResourceLoader.Load<Theme>("uid://cd7qoq3gay1op");

		var uiInstance = uiScene.Instantiate<Control>();
		window.AddChild(uiInstance);
		uiInstance.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		uiInstance.ResetOffsets();
		window.Theme = uiTheme;

		bool isReady = VerifyReadiness(out string status);

		var verLabel = uiInstance.GetNodeOrNull<Label>("%VerLabel");
		verLabel?.Text = $"Version: {AppConfig.PegLegVersion}";
		var statusLabel = uiInstance.GetNodeOrNull<Label>("%StatusLabel");
		statusLabel?.Text = $"Status: {status}";
		var skipExport = uiInstance.GetNodeOrNull<Button>("%SkipExport");
		var button = uiInstance.GetNodeOrNull<Button>("%Button");
		button?.Pressed += () =>
		{
			//button.Disabled = true;
			MakeRelease(skipExport?.ButtonPressed ?? false);
			window?.QueueFree();
			window = null;
		};
		button?.Disabled = false;

		EditorInterface.Singleton.PopupDialogCentered(window, new(300, 150));
		window.CloseRequested += OnCloseRequested;
	}

	static IOrderedEnumerable<Tag> OrderTags(TagCollection tags) => tags.OrderByDescending(t => GithubHelper.ReleaseVersion.ParseOrDefault(t.FriendlyName));

	private static bool VerifyReadiness(out string status)
	{
		using var repo = new Repository("./");
		status = repo.Diff.Compare<TreeChanges>().Count.ToString();

		var repoStatus = repo.RetrieveStatus();

		int untracked = repoStatus.Untracked.Count();
		int added = repoStatus.Added.Count();
		int modified = repoStatus.Modified.Count();
		int removed = repoStatus.Removed.Count();
		int missing = repoStatus.Removed.Count();
		int totalChanges = untracked + added + modified + removed + missing;

		if (totalChanges > 0)
		{
			status = $"Uncommitted Changes ({untracked}+{added}+{modified}+{removed}+{missing} = {totalChanges})";
			GD.Print(status);
			return false;
		}

		var latestCommit = repo.Head.Commits.FirstOrDefault();
		var latestTag = OrderTags(repo.Tags).FirstOrDefault();
		var latestTagVer = GithubHelper.ReleaseVersion.Parse(latestTag.FriendlyName, out var parsedVer) ? parsedVer : new(0, 0, 0);
		if (latestTag.Target == latestCommit)
		{
			//GD.Print("latestTargetIsLatestCommit");
			if (latestTagVer != AppConfig.PegLegVersion)
			{
				status = $"Incorrect tag ({latestTagVer}) on latest commit";
				GD.Print(status);
				return false;
			}
		}
		else
		{
			//GD.Print("latestTargetIsNOTLatestCommit");
			//GD.Print($"{latestTagVer} == {AppConfig.PegLegVersion} = {latestTagVer == AppConfig.PegLegVersion}");
			if (latestTagVer == AppConfig.PegLegVersion)
			{
				status = $"Version already exists";
				GD.Print(status);
				return false;
			}
		}
		if (latestTagVer > AppConfig.PegLegVersion)
		{
			status = $"Version went backwards? ({latestTagVer})";
			GD.Print(status);
			return false;
		}

		status = "Ready";
		return true;
	}

	static readonly string exportEXE = OS.GetExecutablePath();
	//static readonly string exportEXE = OS.GetExecutablePath().Replace(".exe", "_console.exe");
	static PushOptions pushOptions = new();
	private static async void MakeRelease(bool skipExport = false)
	{
		skipExport = Input.IsKeyPressed(Key.Alt) && Input.IsKeyPressed(Key.Numbersign);
		bool readyForRelease = VerifyReadiness(out _);
		if (!readyForRelease)
			GD.Print("Only exporting, as release is not ready");

		//todo: auto switch presets depending on if ver number is beta
		//start exports
		Task buildTasks = Task.CompletedTask;
		if (!skipExport)
		{
			GD.Print("Starting exports");
			buildTasks = ExportAll(true);
			if (!readyForRelease)
			{
				GD.Print("Waiting for exports to complete...");
				try
				{
					await buildTasks;
					GD.Print("Exports Complete");
				}
				catch (Exception ex)
				{
					GD.Print("Exception during export");
					GD.PushError(ex);
				}
				return;
			}
		}

		string ghKey = null;
		const string keyPath = "res://Builds/bangersAndMash.txt";
		//GD.Print(ProjectSettings.GlobalizePath(keyPath));
		using (var keyFile = FileAccess.Open(keyPath, FileAccess.ModeFlags.Read))
		{
			ghKey = keyFile.GetAsText();
		}
		if (string.IsNullOrWhiteSpace(ghKey))
		{
			GD.Print("No GH Key");
			return;
		}
		pushOptions.CredentialsProvider = new((url, username, type) => new UsernamePasswordCredentials() { Username = ghUser, Password = ghKey });
		AuthenticationHeaderValue ghAuth = new("Bearer", ghKey);

		using var repo = new Repository("./");
		var headBranch = repo.Head;
		if (repo.Head.Commits.FirstOrDefault() is not Commit latestCommit)
		{
			GD.Print("missing commit");
			return;
		}

		GD.Print($"pushing branch {headBranch.FriendlyName}...");
		await Task.Run(() => repo.Network.Push(headBranch, pushOptions));

		/* Releases can store tag names & commit hashes without preemptively creating tags, so this bit is unneeded
		//if latest tag doesnt match, create and push it
		var latestTag = OrderTags(repo.Tags).FirstOrDefault();
		var latestVer = GithubHelper.ReleaseVersion.Parse(latestTag.FriendlyName, out var parsedVer) ? parsedVer : new(0, 0, 0);
		if (latestVer != AppConfig.PegLegVersion)
		{
			GD.Print("missing tag, creating...");
			latestTag = repo.ApplyTag(AppConfig.PegLegVersion.ToString(), latestCommit.Sha);
			latestVer = AppConfig.PegLegVersion;
			var refSpec = $"refs/tags/" + latestTag.FriendlyName;
			GD.Print("pushing tag...");
			await Task.Run(() => repo.Network.Push(repo.Network.Remotes[headBranch.RemoteName], refSpec, refSpec, pushOptions));
		}
		GD.Print("pushed");

		var prevTag = OrderTags(repo.Tags).FirstOrDefault(t => t != latestTag);
		*/

		var latestVer = AppConfig.PegLegVersion;

		//generate changelog out of commit descriptions between previous and current versions
		var prevTag = OrderTags(repo.Tags).FirstOrDefault(t => t.FriendlyName != latestVer.ToString());
		string releaseDescription = "";
		if (prevTag is null)
		{
			GD.Print($"Missing prev tag");
		}
		else
		{
			var prevCommit = (Commit)prevTag.Target;
			if (prevCommit is null)
			{
				GD.Print($"Not a commit ({prevTag.Target.Sha[..6]})");
				return;
			}
			GD.Print($"Finding commits between {prevTag.FriendlyName} and {latestVer} (ie. all commits after ({prevCommit.Sha[..6]}))");
			var betweenCommits = repo.Head.Commits.TakeWhile(c => c != prevCommit);
			releaseDescription = betweenCommits.Select(c => c.Message).JoinString("\n");
		}
		//GD.Print(releaseDescription);

		GD.Print("Waiting for exports to complete...");
		try
		{
			await buildTasks;
		}
		catch (Exception ex)
		{
			GD.Print("Exception during export");
			GD.PushError(ex);
			return;
		}

		GD.Print("Creating release...");
		//create draft release out of tag
		var releaseResponse = await GithubHelper.githubApi.MakeRequest($"/repos/{ghUser}/{ghRepo}/releases", HttpMethod.Post)
			.AddHeader("Accept", "application/vnd.github+json")
			.AddHeader("X-GitHub-Api-Version", "2026-03-10")
			.SetAuthorisation(ghAuth)
			.SetJsonContent(new JsonObject()
			{
				["tag_name"] = latestVer.ToString(),
				["target_commitish"] = latestCommit.Sha,
				["name"] = $"Release {latestVer}",
				["body"] = releaseDescription,
				["draft"] = true,
				["prerelease"] = true, // based on if version is beta
			})
			.Send();
		GD.Print("Release Created");

		if (await releaseResponse.CheckForError())
			return;

		var releaseData = await releaseResponse.ReadJson<GithubHelper.ReleaseData>();

		//upload builds to tag
		//.apk => application/vnd.android.package-archive
		//.7z => application/x-compressed
		//.msi => application/octet-stream

		//peglegs HttpClient uses a short timeout, so uploads need a custom one

		HttpClient uploadClient = new()
		{
			Timeout = TimeSpan.FromSeconds(60)
		};
		GD.Print("Uploading Builds...");
		bool[] successes = [
			await UploadBuild(uploadClient, releaseData.upload_url, "res://Builds/Windows/Beta/PegLegBeta-Windows.msi", "application/x-msdownload", "Windows Installer (Preferred)", ghAuth),
			await UploadBuild(uploadClient, releaseData.upload_url, "res://Builds/Windows/Beta/PegLegBeta-Windows.7z", "application/x-7z-compressed", "Compressed Windows Program", ghAuth),
			await UploadBuild(uploadClient, releaseData.upload_url, "res://Builds/Android/Beta/PegLegBeta-Android.apk", "application/vnd.android.package-archive", "Android App Package", ghAuth)
		];
		bool allSucceeded = successes.All(b => b);
		if (allSucceeded)
			GD.Print("All Uploads Complete");
		else
			GD.Print($"{successes.Count(b=>b)}/{successes.Length} Uploads Complete");

		OS.ShellOpen(releaseData.html_url.Replace("/tag/", "/edit/"));
	}

	private static async Task ExportAll(bool isBeta)
	{
		await ExportWindows(isBeta);
		await ExportAndroid(isBeta);
	}

	private static async Task ExportWindows(bool isBeta)
	{
		string baseOutPath = ProjectSettings.GlobalizePath("res://Builds/Windows");

		int exportStatus = 0;
		await Task.Run(() => exportStatus = OS.Execute(exportEXE, [
			"--headless", 
			"--path", 
			ProjectSettings.GlobalizePath("res://"), 
			isBeta ? "--export-debug" : "--export-release", 
			isBeta ? "Windows (Test)" : "Windows", $"{baseOutPath}/{(isBeta? "Beta":"Release")}/Build/PegLeg.exe"
		], openConsole: true));
		if (exportStatus != 0)
		{
			throw new ApplicationException($"Windows Export Failed: {exportStatus}\nCheck the Godot export menu for missing requirements");
		}

		int compressStatus = 0;
		int installerStatus = 0;
		await Task.WhenAll(
			Task.Run(() => compressStatus = OS.Execute("7z", [
				"a", 
				"-t7z", 
				$"{baseOutPath}/{(isBeta ? "Beta" : "Release")}/PegLegBeta-Windows.7z", 
				$"{baseOutPath}/{(isBeta ? "Beta" : "Release")}/Build/*"
			], openConsole: true)),
			Task.Run(() => installerStatus = OS.Execute($"{baseOutPath}/buildInstaller.bat", [], openConsole:true))
		);
		if (compressStatus != 0)
			throw new ApplicationException($"Windows 7Z Failed: {compressStatus}");
		if (installerStatus != 0)
			throw new ApplicationException($"Windows Installer Failed: {installerStatus}");
	}

	private static async Task ExportAndroid(bool isBeta)
	{
		string outPath = ProjectSettings.GlobalizePath($"res://Builds/Android/{(isBeta ? "Beta" : "Release")}/PegLegBeta-Android.apk");
		int exportStatus = 0;
		await Task.Run(() => exportStatus = OS.Execute(exportEXE, [
			"--headless", 
			"--path", 
			ProjectSettings.GlobalizePath("res://"), 
			isBeta ? "--export-debug" : "--export-release", 
			isBeta ? "Android (Test)" : "Android", 
			outPath
		], openConsole: true));
		if (exportStatus != 0)
			throw new ApplicationException($"Android Export Failed: {exportStatus}\nCheck the Godot export menu for missing requirements");
	}

	static async Task<bool> UploadBuild(HttpClient client, string uploadURL, string path, string type, string label, AuthenticationHeaderValue auth)
	{
		GD.Print($"- Uploading \"{label}\"...");
		var globalPath = ProjectSettings.GlobalizePath(path);
		var content = new ByteArrayContent(System.IO.File.ReadAllBytes(globalPath));
		content.Headers.Add("Content-Type", type);
		var name = globalPath.Split('/')[^1];
		var uploadResponse = await WebHelpers.MakeRequest(uploadURL.Replace("{?name,label}", $"?name={name}&label={label}"), HttpMethod.Post)
			.SetClient(client)
			.AddHeader("Accept", "application/vnd.github+json")
			.AddHeader("X-GitHub-Api-Version", "2026-08-17")
			.SetAuthorisation(auth)
			.SetContent(content)
			.Send();
		return !await uploadResponse.CheckForError();
	}

	private void OnCloseRequested()
	{
		window?.QueueFree();
		window = null;
	}
}
#endif