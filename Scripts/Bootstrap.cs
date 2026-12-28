using Godot;
using System;
using System.Collections.Frozen;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FileAccess = Godot.FileAccess;


public partial class Bootstrap : Node
{
	public const string processLockPath = "user://pid";
	const string pipeName = "PegLegPipe";
	const int majorPackageVersion = 5;
	const int minorPackageVersion = 0;

	public static event Action OnBootComplete;

	[Export]
	Vector2I bootSize = new(300, 300);
	[Export]
	Vector2I windowSize = new(1350, 720);
	[Export]
	Vector2I mobileSize = new(1350, 720);
	[Export]
	Control background;
	[Export]
	Control curtain;
	[Export]
	Control loadingAtlas;
	[Export]
	Control loadingContent;
	[Export]
	Label progressLabel;
	[Export]
	ProgressBar progressBar;
	[Export]
	bool shareInEditor;
	[Export]
	bool testingRequiresAccount = true;
	[Export]
	GpuParticles2D downloadParticles;

	[ExportGroup("Scenes")]
	[ExportSubgroup("Desktop")]

	[Export]
	PackedScene testingScene;
	[Export]
	PackedScene desktopOnboarding;
	[Export]
	PackedScene desktopInterface;
	[Export]
	PackedScene liteInterface;
	[Export]
	PackedScene shareMenu;

	//[Export(PropertyHint.File, "*.tscn")]
	//string testingSceneUid;
	//[Export(PropertyHint.File, "*.tscn")]
	//string desktopOnboardingUid;
	//[Export(PropertyHint.File, "*.tscn")]
	//string desktopInterfaceUid;
	//[Export(PropertyHint.File, "*.tscn")]
	//string liteInterfaceUid;
	//[Export(PropertyHint.File, "*.tscn")]
	//string shareMenuUid;

	[ExportSubgroup("Mobile")]

	[Export]
	PackedScene mobileInterface;
	[Export]
	PackedScene mobileLiteInterface;

	//[Export(PropertyHint.File, "*.tscn")]
	//string mobileInterfaceUid;
	//[Export(PropertyHint.File, "*.tscn")]
	//string mobileLiteInterfaceUid;

	[ExportGroup("UserPrefs")]
	[Export]
	Control liteContent;

	[ExportGroup("Launcher")]
	[Export]
	Control launchContent;
	[Export]
	AccountList launchAccountList;

	static void DeleteContents(string path)
	{
		foreach (var dir in DirAccess.GetDirectoriesAt(path))
		{
			var fullPath = Path.Combine(path, dir);
			DeleteContents(fullPath);
		}
		foreach (var file in DirAccess.GetFilesAt(path))
		{
			var fullPath = Path.Combine(path, file);
			DirAccess.RemoveAbsolute(fullPath);
		}
		DirAccess.RemoveAbsolute(path);
	}

	public static readonly FrozenSet<string> cmdLineArgs = OS.GetCmdlineArgs().ToFrozenSet();
	public static string FirstArg { get; private set; } = cmdLineArgs.FirstOrDefault() ?? "";
	public static bool StartMinimised { get; private set; } = cmdLineArgs.Contains("--start-minimised");
	public static bool IsEditor { get; private set; } = OS.HasFeature("editor");
	public static bool UsingMobileUI { get; private set; }

	static bool hasBooted = false;
	static bool isFirstBoot = false;

	static void PrintDistinctIconCount(params string[] types)
	{
		var templates = types.SelectMany(t => GameItemTemplate.GetTemplatesOfType(t)).ToArray();
		var uniqueLarge = templates
			.Select(t => t.TryGetTexturePath(out var path, out bool wasLarge, FnItemTextureType.Preview, true) && wasLarge ? path : null)
			.Where(p => p is not null)
			.Distinct()
			.Count();
		var uniqueNonLarge = templates
			.Select(t => t.TryGetTexturePath(out var path, FnItemTextureType.Preview) ? path : null)
			.Where(p => p is not null)
			.Distinct()
			.Count();
		GD.Print($"Types: [{string.Join(", ", types)}], Large Icons: {uniqueLarge}, Small Icons: {uniqueNonLarge}");
	}

	static PublisherProxy logPublisher = PublisherProxy.GetOrCreatePublisher(new("appLogs", "PegLeg Log File"));
	public static readonly TriggerInstance closeAppTrigger = new("closeApp", () => Helpers.MainLoopSceneTree.Quit());

	public override void _Ready()
	{
		var window = GetWindow();
		isFirstBoot = !hasBooted;
		if (isFirstBoot)
		{
			GD.Print($"All Args: [{cmdLineArgs.JoinString()}]");
			window.Mode = Window.ModeEnum.Windowed;
			window.ContentScaleSize = window.Size = bootSize;
			window.Transparent = true;
			window.TransparentBg = true;
			window.Borderless = true;
			window.Unfocusable = false;
			window.Position = Vector2I.One * -10000;

			AppConfig.MigrateAndPreloadConfig();

#if GODOT_WINDOWS
			if (GameLauncher.TryQuickLaunch(ShowLaunchAccountSelector))
			{
				window.Win64SetVisible(false);
				return;
			}
#endif
			PaletteHelper.Initialise();
			BufferKeySetting.LoadLocalOrgsAndChannels();
			CatalogRequests.CleanCosmeticResourceCache();

			if (logPublisher.IsEnabled && DirAccess.DirExistsAbsolute("user://logs"))
			{
				var topFile = DirAccess.GetFilesAt("user://logs")
					.Except(["godot.log"])
					.OrderByDescending(f => DateTime.TryParse(f[5..^4], out var dt) ? dt : DateTime.MinValue) //godot{datetime}.log
					.FirstOrDefault();
				if (topFile is not null)
				{
					GD.Print($"Archiving log {topFile}");
					logPublisher.AttemptPublish(platform => platform switch
					{
						"Discord" => new(topFile, [$"user://logs/{topFile}"]),
						_ => null
					}).StartTask();
				}
			}
		}

#if GODOT_ANDROID
        background.Visible = true;
        //DisplayServer.ScreenSetOrientation(DisplayServer.ScreenOrientation.Portrait);
#endif

		if (hasBooted)
		{
			background.Visible = true;
			Initialise();
			return;
		}
		hasBooted = true;

		liteContent.Visible = false;
		loadingContent.Visible = true;
		progressLabel.Text = "Preparing...";

#if GODOT_PC
		if (StartMinimised)
			window.Mode = Window.ModeEnum.Minimized;
#endif

#if GODOT_WINDOWS
		if (FileAccess.FileExists(processLockPath))
		{
			using var processFile = FileAccess.Open(processLockPath, FileAccess.ModeFlags.Read);
			var exeName = OS.GetExecutablePath().GetBaseName().GetFile();
			var existingPid = (int)processFile.Get64();
			Godot.Collections.Array output = [];
			var result = OS.Execute("cmd.exe", ["/c", "tasklist", "/fi", "pid eq " + existingPid], output);
			if
			(
				output.Count > 0 &&
				output[0].AsString()?.Split("\n") is string[] outLines &&
				outLines.Length >= 4 &&
				outLines[3].StartsWith(exeName)
			)
			{
				GD.Print("PegLeg already running, exiting process");
				window.Win64SetVisible(false);
				try
				{
					using NamedPipeClientStream pipeClient = new(pipeName);
					GD.Print("Attempting pipe connection");
					pipeClient.Connect(5000);
					if (pipeClient.IsConnected)
					{
						GD.Print("Pipe connected");
						using StreamWriter writer = new(pipeClient);
						writer.WriteLine("showWindow");
						//if this instance was trying to open a file, forward the file to the running instance
						if (FirstArg.EndsWith(".pegleg") || FirstArg.EndsWith(".fnprofile"))
							writer.WriteLine($"openFile:{FirstArg}");
						writer.WriteLine("disconnect");
						writer.Flush();
						GD.Print("Sending: showWindow");
					}
					else
					{
						GD.Print("Pipe connection failed");
					}
					Thread.Sleep(2000);
				}
				catch { }

				GetTree().Quit();
				return;
			}
		}

		using (var processFile = FileAccess.Open(processLockPath, FileAccess.ModeFlags.Write))
		{
			var currentPid = OS.GetProcessId();
			processFile.Store64((ulong)currentPid);
		}

		if (FirstArg.EndsWith(".pegleg"))
			FileDistributer.TryAddFileFromPath(FirstArg);
		if (FirstArg.EndsWith(".fnProfile"))
			InventoryInterface.SetCustomProfile(FirstArg);
#endif

		//todo: remove any update files from the update download folder that are less than or equal to the current version.
		//Also show a notice if an update was downloaded but not installed, prompting users to install it

		try
		{
#if GODOT_WINDOWS
			if (!IsEditor)
				NamedPipeContainer.OpenPipe();
#endif
			Initialise();
		}
		catch (Exception e)
		{
			GD.Print(e);
			progressLabel.Text = "Fatal error, please\nreport to Developer.\nClosing in 10s...";
			Helpers.DeferTimer(() => GetTree().Quit(), 10);
		}
	}

	async void ShowLaunchAccountSelector()
	{
		await Helpers.WaitForFrames(5);

		if (GameAccount.OwnedAccounts.Length == 0)
			GetTree().Quit();

		if (GameAccount.OwnedAccounts.Length == 1)
		{
			await GameLauncher.LaunchGame(GameAccount.OwnedAccounts.FirstOrDefault(), true);
			GetTree().Quit();
		}

		foreach (var a in GameAccount.OwnedAccounts)
		{
			if (await a.SetAsActiveAccount())
				break;
		}
		var win = GetWindow();
		win.Win64SetVisible(true);
		CenterOnPreferredScreen(win);
		launchContent.Visible = true;
		launchAccountList.AccountSelectedUnauthed += LaunchAsAccount;
		launchAccountList.PopulateAccounts();
	}

	private async void LaunchAsAccount(string accountId)
	{
		launchContent.Visible = false;
		if (GameAccount.OwnedAccounts.FirstOrDefault(a => a.accountId == accountId) is { } acc)
			await GameLauncher.LaunchGame(acc, true);
		GetTree().Quit();
	}

	void CenterOnPreferredScreen(Window window)
	{
		var preferredScreen = AppConfig.Get("ui", "preferred_screen", -1);
		if (preferredScreen <= -1)
		{
			preferredScreen = DisplayServer.GetScreenFromRect(
				new(
					DisplayServer.MouseGetPosition(),
					Vector2.One
				)
			);
			if (preferredScreen <= -1)
			{
				preferredScreen = 0;
				GD.Print($"Fallback Screen: {preferredScreen}");
			}
			else
				GD.Print($"Auto Screen: {preferredScreen}");
		}
		else
		{
			GD.Print($"Preferred Screen: {preferredScreen}");
		}
		window.CurrentScreen = preferredScreen;
		window.MoveToCenter();
	}

	async void Initialise()
	{
#if GODOT_PC
		if (isFirstBoot)
		{
			await Helpers.WaitForFrames(5);
			var win = GetWindow();
			CenterOnPreferredScreen(win);
		}
#endif
		liteContent.Visible = false;
		loadingContent.Visible = false;

		if (!AppConfig.TryGet("core", "litemode", out bool lite))
		{
			liteContent.Visible = true;
			return;
		}

		loadingContent.Visible = true;

		//GetWindow().ContentScaleFactor = OS.HasFeature("mobile") ? 3 : 1;
		//bool hasBanjoAssets = await PegLegResourceManager.ReadAllSources();
		await PegLegResourceManager.FetchAndLoadPackages(majorPackageVersion, minorPackageVersion, OnPackageProgress);
		void OnPackageProgress(string text, float prog)
		{
			progressLabel.Text = text;
			downloadParticles.Emitting = prog > 0 && prog < 1;
			progressBar.Indeterminate = prog < 0;
			progressBar.Visible = prog <= 1;
			progressBar.Value = prog;
		}

		if (isFirstBoot && IsEditor)
		{
			//progressLabel.Text = "Checking Cosmetic Key";
			//progressBar.Indeterminate = true;
			//progressBar.Visible = true;
			//await CosmoRequests.LoadConfigOverride();

#if GODOT_PC
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:dav2_shoes_runnernova", "store_image", [0], "2048x2048").Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:dav2_character_hammervice", "store_image", [0], "2048x2048").Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:DAv2_Bundle_Featured_Wheel_EvilOrnament01", "preview_image").Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:dav2_cid_387_f_golf", "store_image", [1], "2048x2048").Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:dav2_cid_387_f_golf", "store_image", [1], "2048x2048").Print();
			CosmoRequests.GetItemIcon("MagpieEntitlementReward:magpiereward_snowman_sprite").Print();
			CosmoRequests.GetItemPreview("AthenaCharacter:character_glamclaws").Print();
			CosmoRequests.GetItemPreview("AthenaCharacter:character_loosecreep").Print();
			CosmoRequests.GetImageData("AthenaCharacter:character_humorshale_teak", "preview_image").Print();
			CosmoRequests.GetImageData("AthenaCharacter:character_humorshale_teak", "preview_image", [1, 0]).Print();
			CosmoRequests.GetImageData("AthenaCharacter:character_humorshale_teak", "locker_preview_image", [1, 0]).Print();
			CosmoRequests.GetImageData("AthenaCharacter:character_techtomato", "locker_preview_image").Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:dav2_cid_817_m_dirtydocks", "preview_image", [1]).Print();
			CosmoRequests.GetImageData("AthenaItemShopOfferDisplayData:DAv2_Bundle_Featured_Wheel_EvilOrnament01", "store_image").Print();
			CosmoRequests.GetItemTurntableTest("AthenaCharacter:character_mouse").Print();
#endif

			//PrintDistinctIconCount("Hero", "Defender");
			//PrintDistinctIconCount("Schematic", "Weapon", "Trap");
			//PrintDistinctIconCount("Worker", "WorkerPortrait");
		}
		downloadParticles.Emitting = false;


		await Helpers.WaitForFrame();
		bool showCachingProgress = false;
		var preloadTexturesTask = PegLegResourceManager.PreloadTemplateTextures(OnTextureProgress);
		void OnTextureProgress(string _, float prog)
		{
			if (!showCachingProgress)
				return;
			progressBar.Value = prog;
		}

		if (lite || (OS.HasFeature("editor") && testingScene is not null && !testingRequiresAccount))
		{
			GameAccount.ClearActiveAccount();

			progressBar.Visible = true;
			progressBar.Indeterminate = true;
			progressLabel.Text = "Fetching missions";
			await GameMission.UpdateMissions();

			if (preloadTexturesTask is not null)
			{
				progressBar.Indeterminate = false;
				progressBar.Visible = true;
				progressLabel.Text = "Caching textures";
				showCachingProgress = true;
				await preloadTexturesTask;
			}
			LoadSceneWithPrefs();
			return;
		}

		progressBar.Indeterminate = true;
		progressBar.Visible = true;
		progressBar.Value = 0;

		bool hasAccount = false;
		var lastUsedId = AppConfig.Get<string>("account", "lastUsed");
		if (lastUsedId is not null)
		{
			GD.Print("last: " + lastUsedId);
			var lastUsedAccount = GameAccount.GetOrCreateAccount(lastUsedId);
			hasAccount = await lastUsedAccount.SetAsActiveAccount(p => progressLabel.Text = p);
			GD.Print("hasAccount: " + hasAccount);
		}

		if (!hasAccount)
		{
			foreach (var a in GameAccount.OwnedAccounts)
			{
				progressLabel.Text = "Login Failed\nWill try another account";
				progressBar.Indeterminate = false;
				await Helpers.WaitForTimer(1.5, t => progressBar.Value = t / 1.5);
				progressBar.Indeterminate = true;
				if (!await a.SetAsActiveAccount(p => progressLabel.Text = p))
					continue;
				hasAccount = true;
				break;
			}
			if (!hasAccount && GameAccount.OwnedAccounts.Length > 0)
			{
				progressLabel.Text = "Login Failed\nAll accounts attempted";
				progressBar.Indeterminate = false;
				await Helpers.WaitForTimer(1.5, t => progressBar.Value = t / 1.5);
			}
		}

		if (GameAccount.ActiveAccount.isAuthed)
		{
			progressBar.Visible = true;
			progressBar.Indeterminate = true;
			progressLabel.Text = "Fetching missions";
			await GameMission.UpdateMissions();
			progressLabel.Text = "Fetching catalog";
			await GameStorefront.UpdateCatalog();
			progressLabel.Text = "Updating XRay Llamas";
			await GameAccount.ActiveAccount.GenerateXRayLlamaResults();
			if (!AppConfig.Get("advanced", "suspend_quests", false))
			{
				progressLabel.Text = "Claiming Login items";
				await GameAccount.ActiveAccount.ClientQuestLoginCampaign();
				await GameAccount.ActiveAccount.ClientQuestLoginAthena();
				if (AppConfig.Get("advanced", "bulk_quest_refresh", false))
				{
					await Task.WhenAll(GameAccount.OwnedAccounts.Except([GameAccount.ActiveAccount]).Select(async a =>
					{
						await a.ClientQuestLoginCampaign();
						await a.ClientQuestLoginAthena();
					}));
				}
			}
		}

		if (preloadTexturesTask is not null)
		{
			progressBar.Indeterminate = false;
			progressBar.Visible = true;
			progressLabel.Text = "Caching textures";
			showCachingProgress = true;
			await preloadTexturesTask;
		}
		LoadSceneWithPrefs();
	}

	void LoadSceneWithPrefs()
	{
		loadingContent.Visible = false;
		if (!AppConfig.TryGet("core", "litemode", out bool lite))
		{
			liteContent.Visible = true;
			return;
		}
		LoadScene(lite);
	}

	public void SetLiteMode(bool lite)
	{
		liteContent.Visible = false;
		AppConfig.Set("core", "litemode", lite);
		Initialise();
	}

	async void LoadScene(bool lite)
	{
		OnBootComplete?.Invoke();
		loadingContent.Visible = true;
		Window window = GetWindow();
		curtain.Visible = true;
		await Helpers.WaitForFrame();

		bool mobileMode = OS.HasFeature("editor") || OS.HasFeature("mobile");
		if (OS.HasFeature("editor") && !AppConfig.TryGet("core", "disable_mobile", out bool _))
			AppConfig.Set("core", "disable_mobile", true);

		Vector2I targetSize = mobileMode ? mobileSize : windowSize;
		PackedScene targetScene = null;
		if (mobileMode && !AppConfig.Get("core", "disable_mobile", false))
		{
			UsingMobileUI = true;
			if (lite)
				targetScene = mobileLiteInterface;
			else if (!GameAccount.ActiveAccount.isOwned)
				targetScene = desktopOnboarding;
			else
				targetScene = mobileInterface;
		}
		else
		{
			UsingMobileUI = false;
			if (!OS.HasFeature("mobile"))
				targetSize = windowSize;
			if (lite)
				targetScene = liteInterface;
			else if (!GameAccount.ActiveAccount.isOwned)
				targetScene = desktopOnboarding;
			else if (OS.HasFeature("editor") && testingScene is not null)
				targetScene = testingScene;
			else if (AppConfig.Get("core", "shareMenu", false))
				targetScene = shareMenu;
			else
				targetScene = desktopInterface;
		}

		if (isFirstBoot)
		{
			var oldMode = window.Mode;
			window.Mode = Window.ModeEnum.Windowed;
			await Helpers.WaitForFrame();
			window.Size = targetSize;
			window.ContentScaleSize = targetSize;
			window.MoveToCenter();
			window.Transparent = false;
			window.TransparentBg = true;
			window.Borderless = false;
			window.Unfocusable = false;
			await Helpers.WaitForFrame();
			window.MoveToCenter();
			window.Mode = oldMode;
		}

		var iconPath = ProjectSettings.GetSettingWithOverride("application/config/icon").ToString();
		DisplayServer.SetIcon(ResourceLoader.Load<Texture2D>(iconPath).GetImage());

		await Helpers.WaitForFrame();
		await Helpers.WaitForFrame();

		GetWindow().ContentScaleFactor = 1;

		if (targetScene is not null)
			GetTree().ChangeSceneToPacked(targetScene);

		/*
        string targetUID = null;

        if (lite)
            targetUID = liteInterfaceUid;
        else if (!GameAccount.ActiveAccount.isOwned)
            targetUID = desktopOnboardingUid;
        else if (OS.HasFeature("editor") && testingScene is not null)
            targetUID = testingSceneUid;
        else if (UseShareMenu)
            targetUID = shareMenuUid;
        else
            targetUID = desktopInterfaceUid;

        if (targetUID is not null)
            await GetTree().ChangeSceneAsync(targetUID);
        */
	}

	static class NamedPipeContainer
	{
		static bool running = false;
		static Thread pipeThread;
		public static void OpenPipe()
		{
			if (running)
				return;
			running = true;
			pipeThread = new Thread(PipeLogic);
			pipeThread.Start();
		}

		private static void PipeLogic()
		{
			try
			{
				using NamedPipeServerStream pipeServer = new(pipeName);
				using StreamReader reader = new(pipeServer);
				GD.Print("Pipe server started");

				while (true)
				{
					//todo: better disconnect handling?
					pipeServer.WaitForConnection();
					while (pipeServer.IsConnected)
					{
						var input = reader.ReadLine();
						GD.Print("Pipe recieved " + input);
						switch (input)
						{
							case string when input.StartsWith("openFile:") && input[9..] is string path:
								if (path.EndsWith(".pegleg"))
									FileDistributer.TryAddFileFromPath(path);
								if (path.EndsWith(".fnprofile"))
									InventoryInterface.SetCustomProfile(path);
									break;
							case "showWindow":
								TrayIcon.UnminimiseDeferred();
								break;
							case "disconnect":
								pipeServer.Disconnect();
								break;
						}
					}
				}
			}
			catch
			{
				GD.Print("Pipe server failed");
				running = false;
			}
		}
	}
}
