using Godot;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

public partial class MiscSettings : Control
{
	[Export(PropertyHint.File, "*.tscn")]
	string loginSceneFilePath;
	[Export]
	Control accountImportButton;
	[Export]
	SpinBox collectionBookSpinbox;
	[Export]
	Control exchangeTokenBtn;

	//TempDataTable data;
	public override void _Ready()
	{
		exchangeTokenBtn.Visible = !AppConfig.Get("core", "litemode", false);
		accountImportButton.Visible = DirAccess.DirExistsAbsolute("user://../accounts");
		//using var file = PegLegResourceManager.LoadResourceFile("CollectionBookXpLevelData.json");
		//var text = file.GetAsText();
		//data = JsonSerializer.Deserialize<TempDataTable[]>(text)[0];
	}

	//move this to volume controller or smtn
	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (@event is InputEventKey keyEvent && !keyEvent.IsEcho() && keyEvent.Pressed && keyEvent.Keycode == Key.M && keyEvent.CtrlPressed)
			VolumeController.ToggleBusMuted("Master");
	}

	void ImportAccounts()
	{
		//todo: better version checking to ensure accounts are compatible (dont load accounts from a future beta into release)
		//though honestly it might be better to get rid of the concept of a beta folder entirely
		bool isBeta = AppConfig.PegLegVersion.IsBeta;
		string fromPath = isBeta ? "user://../accounts" : "user://Beta/accounts";
		foreach (var file in DirAccess.GetFilesAt(fromPath))
		{
			DirAccess.CopyAbsolute($"{fromPath}/{file}", $"user://accounts/{file}");
		}
		GameAccount.UpdateAccountCache();
		accountImportButton.Visible = false;
	}

	async void CopyExchange()
	{
		if (!GameAccount.ActiveAccount.isOwned)
			return;
		string exchangeCode = null;
		using (var _ = LoadingOverlay.CreateToken())
		{
			exchangeCode = await GameAccount.ActiveAccount.GenerateExchangeCode();
		}
		if (exchangeCode is null)
		{
			GenericConfirmationWindow.ShowError("Failed to generate Exchange Code").StartTask();
			return;
		}
		DisplayServer.ClipboardSet(exchangeCode);
		GenericConfirmationWindow.ShowInfo("Exchange Code copied").StartTask();
	}

	//todo: make this a trigger
	void ReturnToLogin()
	{
		GetTree().ChangeSceneToFile(loginSceneFilePath);
	}

	//todo: make this a trigger
	void ForceHourlySignal()
	{
		RefreshTimerController.ForceHourChanged();
	}

	//unneeded
	public async void ClaimCollectionRewards() { }
}
