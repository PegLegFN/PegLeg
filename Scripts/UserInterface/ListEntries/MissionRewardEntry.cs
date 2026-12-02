using Godot;
using System;
using System.Linq;
using System.Text.Json.Nodes;

public partial class MissionRewardEntry : Control, IRecyclableEntry, IListEntry<MissionRewardPair>
{
	[Signal]
	public delegate void MissionCompleteIfAlertEventHandler(bool complete);
	[Signal]
	public delegate void IsToDoEventHandler(bool todo);

	[Export]
	public bool ignoreLevelCap = false;
	[Export]
	public bool invertMapSelection = false;
	[Export]
	MissionEntry missionEntry;
	[Export]
	GameItemEntry itemEntry;
	[Export]
	Label levelLabel;
	[Export]
	Label missionPowerLabel;
	[Export]
	Control todoReorderContent;
	[Export]
	Control missionInspectDependancy;
	[Export]
	Control mythicLeadContent;

	public Control node => this;

	int IListEntry<MissionRewardPair>.CurrentIndexTarget { get; set; }
	IListProvider<MissionRewardPair> IListEntry<MissionRewardPair>.CurrentListProvider { get; set; }

	public override void _Ready()
	{
		todoReorderContent?.Visible = AppConfig.Get("missions", "todo_sort_mode", 0) == 0;
		AppConfig.OnConfigChanged += OnConfigChanged;
		MissionToDoListController.OnToDoListChanged += UpdateTodoState;
		missionEntry.MissionComplete += TryEmitComplete;
	}

	public override void _ExitTree()
	{
		AppConfig.OnConfigChanged -= OnConfigChanged;
		MissionToDoListController.OnToDoListChanged -= UpdateTodoState;
	}

	private void OnConfigChanged(string section, string key, JsonNode value)
	{
		if (section == "missions" && key == "todo_sort_mode" && todoReorderContent is not null)
			todoReorderContent.Visible = AppConfig.Get("missions", "todo_sort_mode", 0) == 0;
	}

	private void UpdateTodoState()
	{
		EmitSignalIsToDo(currentItems.All(MissionToDoListController.IsOnToDoList));
	}

	private void TryEmitComplete(bool complete) =>
		EmitSignalMissionCompleteIfAlert(complete && itemEntry?.currentItem?.templateId?.StartsWith("CardPack:zcp_") == false);

	IRecyclableElementProvider<MissionRewardPair> provider;
	public void SetRecyclableElementProvider(IRecyclableElementProvider provider)
	{
		if (provider is IRecyclableElementProvider<MissionRewardPair> rewardProvider)
			this.provider = rewardProvider;
	}

	public void ClearReward()
	{
		missionEntry?.ClearMission();
		itemEntry?.ClearItem();
		currentItems = [];
		if (levelLabel is null || missionPowerLabel is null)
			return;
		levelLabel.Visible = false;
		missionPowerLabel.Visible = false;
	}

	GameItem[] currentItems = [];
	//assumes items are of the same type. expects 1-2 items, can minimally support 3+
	public void SetRewardInfoManually(GameMission mission, GameItem[] items)
	{
		currentItems = items;
		GameItem mainItem = items.FirstOrDefault();
		mainItem.SetRewardNotification();
		itemEntry?.SetItem(mainItem);
		missionEntry.SetMission(mission);
		if (levelLabel is null || missionPowerLabel is null)
			return;
		if (items.Length <= 1 || items.Any(i => i.customData.ContainsKey("fools")))
		{
			//single level
			missionPowerLabel.Text = mission.PowerLevel.ToString();
			levelLabel.Text = mainItem?.template?.CanBeLeveled == true ? $"Lv {(ignoreLevelCap ? mainItem.DesiredLevel : mainItem.ResolveDesiredLevel())}" : (items[0].quantity > 1 ? $"x{items[0].quantity}" : "");
		}
		else
		{
			//double level
			missionPowerLabel.Text = mission.PowerLevel.ToString()+" x2";
			levelLabel.Text = mainItem?.template?.CanBeLeveled == true ? $"Lv {(ignoreLevelCap ? mainItem.DesiredLevel : mainItem.ResolveDesiredLevel())}\nLv {(ignoreLevelCap ? items[1].DesiredLevel : items[1].ResolveDesiredLevel())}" : "";
		}
		missionPowerLabel.Visible = true;
		levelLabel.Visible = !string.IsNullOrWhiteSpace(levelLabel.Text);
	}

	void IListEntry<MissionRewardPair>.SetListEntryValue(MissionRewardPair newValue) => SetPair(newValue);

	public void SetRecycleIndex(int index)
	{
		if (provider is null)
			return;
		SetPair(provider.GetRecycleElement(index));
	}

	void SetPair(MissionRewardPair pair)
	{
		pair.item?.SetRewardNotification();
		itemEntry.SetItem(pair.item);
		mythicLeadContent?.Visible = 
			pair.item.templateId.StartsWith("Worker:") && 
			pair.item.template.SubType is not null && 
			pair.item.template.Rarity == "Mythic";
		missionEntry.SetMission(pair.mission);
		currentItems = [pair.item];
		EmitSignalIsToDo(MissionToDoListController.IsOnToDoList(itemEntry.currentItem));
	}

	public void AddToList()
	{
		MissionToDoListController.BulkAddToList([.. currentItems.Select(item => new MissionRewardPair(missionEntry.currentMission, item))]);
	}

	public void MoveToTop() => MissionToDoListController.MoveToTop(itemEntry.currentItem);

	public void MoveToBottom() => MissionToDoListController.MoveToBottom(itemEntry.currentItem);

	public void RemoveFromList()
	{
		foreach (var item in currentItems)
		{
			MissionToDoListController.RemoveFromList(item);
		}
	}

	public void ContextualInspect()
	{
		if (Input.IsKeyPressed(Key.Shift) != invertMapSelection && MissionInterfaceNew.Instance is { } map) //when invertMapSelection is true, selects map by default
		{
			map.SelectMission(missionEntry.currentMission);
			return;
		}

		if (missionInspectDependancy is null)
		{
			missionEntry?.InspectMission();
			return;
		}
		var localMouse = missionInspectDependancy.GetLocalMousePosition();
		var size = missionInspectDependancy.Size;
		if (localMouse.X > 0 && localMouse.Y > 0 && localMouse.X < size.X && localMouse.Y < size.Y)
			missionEntry?.InspectMission();
		else
			itemEntry?.Inspect();
	}
}
