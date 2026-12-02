using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

public partial class MissionEntry : Control, IRecyclableEntry, IListEntry<GameMission>
{
	[Signal]
	public delegate void NameChangedEventHandler(string name);
	[Signal]
	public delegate void DescriptionChangedEventHandler(string description);
	[Signal]
	public delegate void LocationChangedEventHandler(string location);
	[Signal]
	public delegate void PowerLevelChangedEventHandler(string powerLevel);
	[Signal]
	public delegate void TooltipChangedEventHandler(string tooltip);
	[Signal]
	public delegate void IconChangedEventHandler(Texture2D icon);
	[Signal]
	public delegate void AlertIconChangedEventHandler(Texture2D icon);
	[Signal]
	public delegate void BackgroundChangedEventHandler(Texture2D background);
	[Signal]
	public delegate void DifficultyColorChangedEventHandler(Color difficultyColor);
	[Signal]
	public delegate void BackgroundVisibleEventHandler(bool visible);
	[Signal]
	public delegate void VenturesIndicatorVisibleEventHandler(bool visible);
	[Signal]
	public delegate void TheaterCategoryChangedEventHandler(string theatreCat);
	[Signal]
	public delegate void TheaterColorChangedEventHandler(Color theatreCol);
	[Signal]
	public delegate void TheaterNameChangedEventHandler(string theatreName);
	[Signal]
	public delegate void MissionLockedEventHandler(bool locked);
	[Signal]
	public delegate void MissionCompleteEventHandler(bool complete);
	[Signal]
	public delegate void IsToDoEventHandler(bool todo);
	[Signal]
	public delegate void InteractableEventHandler(bool interact);
	[Signal]
	public delegate void HighlightFadeChangedEventHandler(Color highlightFade);
	[Signal]
	public delegate void IsMapSelectedEventHandler(bool mapSelected);

	public event Action<string, bool> OnMissionHover;
	public event Action<string> OnMissionPressed;

	[Export]
	bool controlModifierParentLayoutProps = true;
	[Export]
	bool fullItems = false;
	[Export]
	bool ignoreAccountStatus = false;
	[Export]
	bool useBackgroundTexture = false;
	[Export]
	bool isMapNode = false;
	[Export]
	bool useBackgroundTextureWithConfig = false;

	[Export]
	Control alertModifierLayout;
	[Export]
	Control alertModifierParent;

	[Export]
	Control missionRewardLayout;
	[Export]
	Control missionRewardParent;

	[Export]
	Control alertRewardLayout;
	[Export]
	Control alertRewardParent;

	[Export]
	Control highlightedRewardParent;

	[Export]
	Control toDoListContent;

	[Export]
	Texture2D defaultBackground;

	[ExportGroup("Alert Icons")]
	[Export]
	Texture2D megaIcon;
	[Export]
	Texture2D minibossIcon;
	[Export]
	Texture2D fireIcon;
	[Export]
	Texture2D waterIcon;
	[Export]
	Texture2D natureIcon;

	public GameMission currentMission { get; private set; } = null;
	IMissionHighlightProvider highlightedItemProvider;

	public Control node => this;

	public override void _Ready()
	{
		//if (toDoListContent is not null)
		//    toDoListContent.Visible = GameAccount.ActiveAccount.isOwned;
		GameAccount.ActiveAccountChanged += AccountChanged;
		MissionToDoListController.OnToDoListChanged += ToDoListChanged;
		MissionInterfaceNew.OnSelectedChanged += MapSelectionChanged;
		MissionInterfaceNew.OnHighlightsChanged += MapHighlightsChanaged;
		AppConfig.OnConfigChanged += OnConfigChanged;
		EmitSignalBackgroundVisible(AppConfig.Get("missions", "show_background", true));
	}

	public override void _ExitTree()
	{
		GameAccount.ActiveAccountChanged -= AccountChanged;
		MissionToDoListController.OnToDoListChanged -= ToDoListChanged;
		AppConfig.OnConfigChanged -= OnConfigChanged;
	}

	private void AccountChanged()
	{
		EmitSignalMissionLocked(
			!AppConfig.Get("missions", "hide_lock", false) &&
			currentMission?.PlayableBy(GameAccount.ActiveAccount) != true &&
			!ignoreAccountStatus
		);

		EmitSignalMissionComplete(
			currentMission?.AlertIsCompleteFor(GameAccount.ActiveAccount) == true &&
			!ignoreAccountStatus
		);

		currentMission?.UpdateRewardNotifications();
		toDoListContent?.Visible = !ignoreAccountStatus && GameAccount.ActiveAccount.isOwned;
	}

	private void ToDoListChanged() => EmitSignalIsToDo(IsFullyOnToDo());

	private void MapSelectionChanged() => EmitSignalIsMapSelected(currentMission == MissionInterfaceNew.Instance?.selectedMission);

	static readonly Color fade = new(1, 1, 1, 0.5f);
	private void MapHighlightsChanaged() => EmitSignalHighlightFadeChanged(MissionInterfaceNew.Instance?.Highlights?.Contains(currentMission) != false ? Colors.White : fade);

	private void OnConfigChanged(string section, string key, JsonNode val)
	{
		if (section != "missions")
			return;
		if (key == "show_background")
			EmitSignalBackgroundVisible(val.GetValue<bool?>() ?? true);
		if (key == "hide_lock")
			EmitSignalMissionLocked(
				!AppConfig.Get("missions", "hide_lock", false) &&
				currentMission?.PlayableBy(GameAccount.ActiveAccount) != true &&
				!ignoreAccountStatus
			);
	}

	IRecyclableElementProvider<GameMission> missionProvider;
	public void SetRecyclableElementProvider(IRecyclableElementProvider provider)
	{
		if (provider is IRecyclableElementProvider<GameMission> newProvider)
			missionProvider = newProvider;
	}

	public void SetRecycleIndex(int index)
	{
		if (missionProvider is null)
			return;
		SetMission(missionProvider.GetRecycleElement(index));
		currentMission?.UpdateRewardNotifications();
	}

	public void ClearMission()
	{
		currentMission = null;
		manualHighlights = null;
		EmitSignalNameChanged(null);
		EmitSignalDescriptionChanged(null);
		EmitSignalLocationChanged(null);
		EmitSignalIconChanged(null);
		EmitSignalAlertIconChanged(null);
		EmitSignalPowerLevelChanged(null);
		EmitSignalBackgroundChanged(null);
		EmitSignalIsToDo(false);
		EmitSignalIsMapSelected(false);
		EmitSignalHighlightFadeChanged(Colors.White);

		EmitSignalMissionLocked(false);
		EmitSignalMissionComplete(false);

		EmitSignalTheaterNameChanged(null);
		EmitSignalVenturesIndicatorVisible(false);
		EmitSignalTheaterCategoryChanged(null);
		EmitSignalTheaterColorChanged(Colors.White);

		EmitSignalTooltipChanged(null);

		UpdateHighlightedItems();
	}

	public void SetMission(GameMission mission)
	{
		if(mission is null)
		{
			ClearMission();
			return;
		}
		if (currentMission == mission)
			return;
		currentMission = mission;

		EmitSignalNameChanged(currentMission.DisplayName);
		EmitSignalDescriptionChanged(currentMission.Description);
		EmitSignalLocationChanged(currentMission.Location);
		EmitSignalIconChanged(currentMission.iconTexture);
		EmitSignalPowerLevelChanged(currentMission.PowerLevel.ToString());
		bool useBG = useBackgroundTexture || (useBackgroundTextureWithConfig && AppConfig.Get("missions", "show_background", true));
		EmitSignalBackgroundChanged(useBG ? currentMission.backgroundTexture ?? defaultBackground: defaultBackground);
		EmitSignalIsToDo(IsFullyOnToDo());
		EmitSignalIsMapSelected(currentMission == MissionInterfaceNew.Instance?.selectedMission);
		EmitSignalHighlightFadeChanged(MissionInterfaceNew.Instance?.Highlights?.Contains(currentMission) != false ? Colors.White : fade);

		var element = currentMission.alertModifiers.FirstOrDefault(m => m.templateId.StartsWith("GameplayModifier:elementalzone"))?.templateId[30..^10];
		var isMiniboss = currentMission.alertModifiers.Any(m => m.templateId == "GameplayModifier:minibossenableprimarymissionitem");
		if(currentMission.alertData?.missionAlertRewards.tierGroupName.Contains("megalert", StringComparison.OrdinalIgnoreCase)==true)
		{
			EmitSignalAlertIconChanged(megaIcon);
		}
		else if (element is not null)
		{
			EmitSignalAlertIconChanged(element switch
			{
				"fire" => fireIcon,
				"water" => waterIcon,
				"nature" => natureIcon,
				_ => null
			});
		}
		else if (isMiniboss)
		{
			EmitSignalAlertIconChanged(minibossIcon);
		}
		else
		{
			EmitSignalAlertIconChanged(null);
		}

		EmitSignalMissionLocked(
			!AppConfig.Get("missions", "hide_lock", false) &&
			currentMission?.PlayableBy(GameAccount.ActiveAccount) != true &&
			!ignoreAccountStatus
		);

		bool isComplete = currentMission?.AlertIsCompleteFor(GameAccount.ActiveAccount) == true && !ignoreAccountStatus;
		EmitSignalMissionComplete(isComplete);

		EmitSignalTheaterNameChanged(currentMission.TheaterName);
		EmitSignalVenturesIndicatorVisible(currentMission.TheaterCat == "v");
		EmitSignalTheaterCategoryChanged(currentMission.TheaterCat.ToUpper());
		EmitSignalTheaterColorChanged(currentMission.TheaterColor);

		string tileEventFlag = currentMission.tile.requirements.eventFlag;
		bool hasEventFlag = !string.IsNullOrWhiteSpace(tileEventFlag);

		//TODO: if a mission has a quest requirement, mission entries should have the option of listing it
		List<string> tooltipDescriptions =
		[
			currentMission.Description ?? "",
			//"Item Id: " + item.templateId,
		];
		if ((mission.searchTags?.Count ?? 0) > 0)
			tooltipDescriptions.Add("Search Tags: " + mission.searchTags.Select(n => n.ToString()).Where(t => !t.StartsWith("hidetag_")).ToArray().Join(", "));

		EmitSignalTooltipChanged(
			CustomTooltip.GenerateSimpleTooltip(
				currentMission.DisplayName,
				null,
				[.. tooltipDescriptions]
			)
		);

		if (alertModifierLayout is not null && alertModifierParent is not null)
		{
			if (currentMission.alertModifiers.Length > 0)
			{
				for (int i = 0; i < alertModifierParent.GetChildCount(); i++)
				{
					var alertChild = alertModifierParent.GetChild<Control>(i);
					if (currentMission.alertModifiers.Length <= i)
					{
						alertChild.Visible = false;
						alertChild.ProcessMode = ProcessModeEnum.Disabled;
						continue;
					}

					alertChild.Visible = true;
					alertChild.ProcessMode = ProcessModeEnum.Inherit;

					if (alertChild is TextureRect textureChild)
					{
						var modifierTemplate = currentMission.alertModifiers[i].template;
						textureChild.Texture = modifierTemplate.GetTexture();
						textureChild.TooltipText = CustomTooltip.GenerateSimpleTooltip(modifierTemplate.ItemName, description: [modifierTemplate.ItemDescription]);
					}
					else if (alertChild is GameItemEntry gameItemChild)
					{
						gameItemChild.SetItem(currentMission.alertModifiers[i]);
					}
				}

				if (controlModifierParentLayoutProps)
				{
					alertModifierParent.SizeFlagsHorizontal = currentMission.alertModifiers.Length == 5 ? SizeFlags.ShrinkCenter : SizeFlags.ExpandFill;
					if (currentMission.alertModifiers.Length == 6)
					{
						var seventhChild = alertModifierParent.GetChild(6) as Control;
						seventhChild.Visible = true;
						seventhChild.SelfModulate = Colors.Transparent;
					}
				}

				alertModifierLayout.Visible = true;
				alertModifierLayout.ProcessMode = ProcessModeEnum.Inherit;
			}
			else
			{
				alertModifierLayout.Visible = false;
				alertModifierLayout.ProcessMode = ProcessModeEnum.Disabled;
			}
		}

		if (missionRewardLayout is not null && missionRewardParent is not null)
		{
			var rewards = fullItems ?
				currentMission.rewardItems :
				[.. currentMission.rewardItems.Where(r =>
					r.template.ItemName != "Gold" &&
					r.template.ItemName != "Venture XP"
				)];
			if (rewards.Length > 0)
			{
				ApplyItems(rewards, missionRewardParent);

				missionRewardLayout.Visible = true;
				missionRewardLayout.ProcessMode = ProcessModeEnum.Inherit;
			}
			else
			{
				missionRewardLayout.Visible = false;
				missionRewardLayout.ProcessMode = ProcessModeEnum.Disabled;
			}
		}

		if (alertRewardLayout is not null && alertRewardParent is not null)
		{
			currentMission.UpdateRewardNotifications();
			var rewards = fullItems ?
				currentMission.alertRewardItems :
				[.. currentMission.alertRewardItems.Where(r =>
					r.template.ItemName != "Venture XP"
				)];
			if (rewards.Length > 0)
			{
				ApplyItems(rewards, alertRewardParent);

				alertRewardLayout.Visible = true;
				alertRewardLayout.ProcessMode = ProcessModeEnum.Inherit;
			}
			else
			{
				alertRewardLayout.Visible = false;
				alertRewardLayout.ProcessMode = ProcessModeEnum.Disabled;
			}
		}

		UpdateHighlightedItems();
	}

	public void SetHighlightProvider(IMissionHighlightProvider provider)
	{
		highlightedItemProvider?.OnHighlightedItemFilterChanged -= UpdateHighlightedItems;
		highlightedItemProvider = provider;
		highlightedItemProvider?.OnHighlightedItemFilterChanged += UpdateHighlightedItems;
		UpdateHighlightedItems();
	}

	GameItem[] manualHighlights;
	IEnumerable<GameItem> HighlightItems
	{
		get
		{
			if (manualHighlights is not null)
				return manualHighlights;
			if (highlightedItemProvider?.HighlightedItemFilter is not Func<GameItem, bool> predicate)
				return [];
			var rewards = fullItems ?
				currentMission?.allItems :
				[.. (currentMission?.allItems ?? [])
					.Where(r =>
						r.template.ItemName != "Gold" &&
						r.template.ItemName != "Venture XP"
					)
					.OrderBy(r => -r.sortingTemplate.RarityLevel)
					.ThenBy(r => -r.quantity)
				];
			return rewards.Where(predicate);
		}
	}

	void UpdateHighlightedItems()
	{
		if (highlightedRewardParent is null || currentMission is null)
			return;
		ApplyItems([.. HighlightItems], highlightedRewardParent);
	}

	static void ApplyItems(GameItem[] itemArray, Control parent)
	{
		for (int i = 0; i < parent.GetChildCount(); i++)
		{
			var controlChild = parent.GetChild<GameItemEntry>(i);
			if (itemArray.Length <= i)
			{
				controlChild.ClearItem();
				controlChild.Visible = false;
				controlChild.ProcessMode = ProcessModeEnum.Disabled;
				continue;
			}
			controlChild.Visible = true;
			controlChild.ProcessMode = ProcessModeEnum.Inherit;

			bool isRewardBundle = itemArray[i].template.Name.StartsWith("zcp_", StringComparison.OrdinalIgnoreCase);
			controlChild.addXToAmount = isRewardBundle;
			controlChild.compactifyAmount = !isRewardBundle;
			controlChild.preventInteractability = isRewardBundle;
			controlChild.SetItem(itemArray[i]);
		}
	}

	public void InspectMission()
	{
		MissionViewer.ShowMission(currentMission);
	}

	public void SelectMission()
	{
		if (currentMission is null)
			return;
		OnMissionPressed?.Invoke(currentMission?.Guid);
	}

	public void HoverMissionState(bool state)
	{
		if (state)
			HoverMission();
		else
			UnhoverMission();
	}

	public void HoverMission()
	{
		if (currentMission is null)
			return;
		OnMissionHover?.Invoke(currentMission?.Guid, false);
	}

	public void UnhoverMission()
	{
		if (currentMission is null)
			return;
		OnMissionHover?.Invoke(currentMission?.Guid, false);
	}

	public void AddToList()
	{
		foreach (var item in HighlightItems)
		{
			MissionToDoListController.AddToList(currentMission, item);
		}
	}

	bool IsFullyOnToDo()
	{
		foreach (var item in HighlightItems)
		{
			if (!MissionToDoListController.IsOnToDoList(item))
				return false;
		}
		return true;
	}

	public void RemoveFromList()
	{
		foreach (var item in HighlightItems)
		{
			MissionToDoListController.RemoveFromList(item);
		}
	}

	int IListEntry<GameMission>.CurrentIndexTarget { get; set; }
	IListProvider<GameMission> IListEntry<GameMission>.CurrentListProvider { get; set; }
	void IListEntry<GameMission>.SetListEntryValue(GameMission newValue) => SetMission(newValue);

}

public interface IMissionHighlightProvider
{
	public event Action OnHighlightedItemFilterChanged;
	public Func<GameItem, bool> HighlightedItemFilter { get; }
}
