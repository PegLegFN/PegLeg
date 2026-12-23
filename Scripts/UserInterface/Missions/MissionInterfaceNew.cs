using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public partial class MissionInterfaceNew : Control
{
	public static MissionInterfaceNew Instance { get; private set; }

	public static event Action OnSelectedChanged;
	public static event Action OnHighlightsChanged;

	[Export]
	float minZoom = 0.5f;
	[Export]
	float maxZoom = 2.0f;
	[Export]
	float theaterPadding = 2500.0f;
	[Export]
	ScrollContainer scrollBox;
	[Export]
	MissionMapInput mapInputSource;
	[Export]
	Control mapBox;
	[Export]
	Control dragBlocker;
	[Export]
	Control theaterScaler;
	[Export]
	Control theaterContainer;
	[Export]
	VirtualTabBar zoneTabs;
	[Export]
	Control venturesBar;
	[Export]
	MissionEntry previewMission;
	[Export]
	ShaderHook backgroundClouds;
	[Export]
	MissionTheaterTiles[] theaters;
	[ExportGroup("Filters")]
	[Export]
	MissionRewardsController standardAllRewards;
	[Export]
	MissionRewardsController beastAllRewards;
	[Export]
	Button allRewardsHighlight;
	[Export]
	Button toDoRewardsHighlight;
	[Export]
	Button playableFilter;

	public override async void _Ready()
	{
		Instance ??= this;
		zoneTabs.TabsChanged += UpdateTabs;
		mapInputSource.OnInput += MapInput;
		mapInputSource.MouseEntered += () => mapHovered = true;
		mapInputSource.MouseExited += () => mapHovered = false;
		previewMission?.MouseEntered += () => previewMissionHovered = true;
		previewMission?.MouseExited += () =>
		{
			previewMissionHovered = false;
			HoverMission();
		};
		theaterContainer.GrowHorizontal = GrowDirection.End;
		theaterContainer.GrowVertical = GrowDirection.End;

		//TestPrint();
		ProcessPriority = 1;
		UpdateMapSize();
		foreach (var theater in theaters)
		{
			theater.ItemRectChanged += () => Helpers.Defer(UpdateMap);
			theater.OnMissionPressed += SelectMission;
			theater.OnMissionHovered += HoverMission;
		}
		VisibilityChanged += TryLoadMissions;
		MissionToDoListController.OnToDoListChanged += UpdateToDoList;
		GameMission.OnMissionsInvalidated += InvalidateMissions;
		GameMission.OnMissionsUpdated += MarkMissionsForUpdate;
		GameAccount.ActiveAccountChanged += OnAccountChange;
		playableFilter.Pressed += MarkMissionsForUpdate;
		TryLoadMissions();
		VisibilityChanged += () =>
		{
			if (firstVisible)
				return;
			firstVisible = true;
			MapZoom = 0.75f;
			Helpers.Defer(() =>
			{
				if (selectedMission is null)
					SelectMission(GameMission.MissionList.FirstOrDefault());
			}, 1);
		};

		toDoRewardsHighlight.Toggled += value =>
		{
			if (value)
				allRewardsHighlight.ButtonPressed = false;
			UpdateHighlights();
		};
		allRewardsHighlight.Toggled += value =>
		{
			if (value)
				toDoRewardsHighlight.ButtonPressed = false;
			UpdateHighlights();
		};
		standardAllRewards.FiltersChanged += () =>
		{
			if(allRewardsHighlight.ButtonPressed)
				UpdateHighlights();
		};
		beastAllRewards.FiltersChanged += () =>
		{
			if (allRewardsHighlight.ButtonPressed)
				UpdateHighlights();
		};
	}


	public override void _ExitTree()
	{
		if (Instance == this)
			Instance = null;
		MissionToDoListController.OnToDoListChanged -= UpdateToDoList;
		GameMission.OnMissionsInvalidated -= InvalidateMissions;
		GameMission.OnMissionsUpdated -= MarkMissionsForUpdate;
		GameAccount.ActiveAccountChanged -= OnAccountChange;
	}

	private void UpdateToDoList()
	{
		if (toDoRewardsHighlight.ButtonPressed)
			UpdateHighlights();
	}

	private void OnAccountChange()
	{
		if (playableFilter.ButtonPressed)
			MarkMissionsForUpdate();
	}

	public override void _ShortcutInput(InputEvent @event)
	{
		if
		(
			!IsVisibleInTree() ||
			!@event.DevTextKeybindPressed() ||
			!ModalWindow.StackEmpty() ||
			selectedMission is null
		)
			return;

		var m = selectedMission;
		DevTextOverlay.ShowTabs([
			["Mission", m.missionData?.ToString()],
			["Generator", m.missionGenerator?.rawData?.ToString()],
			["Zone", m.zoneTheme?.rawData?.ToString()],
			["Difficulty", m.difficultyInfo?.ToString()],
			["Tile", m.tile?.ToString()],
			["Alert", m.alertData?.ToString()],
			["Search Tags", m.searchTags?.ToString()],
			["Regions", string.Join(",\n", m.regions?.Select(r => r.ToString()) ?? [])],
			["Fulfillments", string.Join(",\n", m.alertFulfillments ?? [])]
		]);
	}

	private void UpdateTabs()
	{
		venturesBar.Visible = zoneTabs.LatestTab == 5 && GameAccount.ActiveAccount.isOwned;
		UpdateMap();
		Helpers.Defer(() => Scroll = (Vector2I)(mapBox.Size - scrollBox.Size) / 2);
	}

	bool firstVisible;
	bool previewMissionHovered;
	bool mapHovered;
	bool mapDragging;
	bool preventMapWarp;
	MouseButton dragSource;
	int dragProgress;
	Vector2I mapDragStart;
	Vector2 mapDragMouseStart;

	public void MapInput(InputEvent @event)
	{
		if (mapDragging)
		{
			if (@event is InputEventMouseButton releaseMouseBtn)
			{
				if (releaseMouseBtn.ButtonIndex == dragSource && !releaseMouseBtn.Pressed)
				{
					mapDragging = false;
					dragBlocker.Visible = false;
					dragProgress = 0;
					GetViewport().SetInputAsHandled();
					var diff = mapDragMouseStart - releaseMouseBtn.GlobalPosition;
					Helpers.Defer(() => preventMapWarp = false);
				}
			}
			if (@event is InputEventMouseMotion mouseDrag)
			{
				var diff = mapDragMouseStart - mouseDrag.GlobalPosition;
				preventMapWarp = diff.Length() > 10;
				Scroll = mapDragStart + (Vector2I)diff;
				GetViewport().SetInputAsHandled();
			}
			return;
		}
		if (!mapHovered)
			return;
		if (@event is InputEventMouseButton mouseBtn && mouseBtn.Pressed)
		{
			if (mouseBtn.ButtonIndex == MouseButton.Middle || mouseBtn.ButtonIndex == MouseButton.Left)
			{
				scrollTween?.Kill();
				scrollTween = null;
				dragSource = mouseBtn.ButtonIndex;
				mapDragging = true;
				preventMapWarp = false;
				mapDragStart = new(scrollBox.ScrollHorizontal, scrollBox.ScrollVertical);
				mapDragMouseStart = mouseBtn.GlobalPosition;
				dragBlocker.Visible = true;
				//dragBlocker.GrabFocus();
				GetViewport().SetInputAsHandled();
			}
			else if (mouseBtn.ButtonIndex == MouseButton.WheelUp && !mouseBtn.AltPressed)
			{
				Zoom(0.2f);
			}
			else if (mouseBtn.ButtonIndex == MouseButton.WheelDown && !mouseBtn.AltPressed)
			{
				Zoom(-0.2f);
			}
		}

		void Zoom(float amount)
		{
			scrollTween?.Kill();
			scrollTween = null;

			var startScale = MapZoom;
			MapZoom *= 1 + amount;
			var scaleDiff = MapZoom / startScale;

			var newScrollDiff = (mouseBtn.Position * scaleDiff) - mouseBtn.Position;
			var newScroll = Scroll + (Vector2I)newScrollDiff;

			Scroll = newScroll;

			Helpers.Defer(() => Scroll = newScroll);
			GetViewport().SetInputAsHandled();
		}
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!IsVisibleInTree())
			return;
		if (@event is InputEventKey key)
		{
			if (key.Keycode == Key.F && selectedMission is not null)
			{
				ScrollToSelectedMission();
				GetViewport().SetInputAsHandled();
			}
		}
	}

	private void InvalidateMissions()
	{
		foreach (var theater in theaters)
		{
			theater.Visible = false;
		}
		MapSize = Vector2.Zero;
		ClearVisibleMission();
	}

	public async void CheckMissions()
	{
		var scroll = Scroll;
		await GameMission.UpdateMissions();
		await Helpers.WaitForFrame();
		Scroll = scroll;
	}

	void MarkMissionsForUpdate()
	{
		missionsNeedUpdate = true;
		TryLoadMissions();
	}

	bool missionsNeedUpdate = true;
	async void TryLoadMissions()
	{
		if (!IsVisibleInTree())
			return;
		if (!missionsNeedUpdate)
			return;
		missionsNeedUpdate = false;
		ClearVisibleMission();
		foreach (var theater in theaters)
		{
			theater.LoadTiles(playableFilter.ButtonPressed);
		}
		UpdateMap();
	}

	void UpdateMap()
	{
		if (theaters.Length < 5)
			return;

		var origin = Vector2.One * theaterPadding;

		if (zoneTabs.LatestTab == 0)
		{
			foreach (var theater in theaters)
			{
				theater.Visible = true;
			}

			//todo: when playable filter is active & canny is inaccessible, hide both canny and twine

			float firstRowHeight = Mathf.Max(theaters[0].Size.Y, theaters[1].Size.Y);
			float firstColumnWidth = Mathf.Max(theaters[0].Size.X, theaters[2].Size.X);

			theaters[0].Position = origin;
			theaters[1].Position = origin + Vector2.Right * firstColumnWidth;

			theaters[2].Position = origin + Vector2.Down * firstRowHeight;
			theaters[3].Position = origin + new Vector2(firstColumnWidth, firstRowHeight);

			float secondRowHeight = firstRowHeight + Mathf.Max(theaters[2].Size.Y, theaters[3].Size.Y);
			theaters[4].Position = origin + new Vector2(firstColumnWidth - theaters[4].Size.X * 0.5f, secondRowHeight);

			MapSize = new(firstColumnWidth + Mathf.Max(theaters[1].Size.X, theaters[3].Size.X) + theaterPadding * 2, secondRowHeight + theaters[4].Size.Y + theaterPadding * 2);
		}
		else
		{
			var tIdx = zoneTabs.LatestTab - 1;
			for (int i = 0; i < theaters.Length; i++)
			{
				theaters[i].Visible = i == tIdx;
			}
			theaters[tIdx].Position = origin;
			MapSize = theaters[tIdx].Size + origin * 2;
		}
	}

	public HashSet<GameMission> Highlights { get; private set; } = null;

	void UpdateHighlights()
	{
		if (toDoRewardsHighlight.ButtonPressed)
		{
			Highlights = [.. GameMission.MissionList.Where(MissionToDoListController.IsOnToDoList)];
		}
		else if (allRewardsHighlight.ButtonPressed)
		{
			var sourceList = AppConfig.Get("missions", "beast_style", false) ? beastAllRewards : standardAllRewards;
			Highlights = [.. GameMission.MissionList.Where(m => sourceList.MissionPredicate(m) && m.allItems.Any(sourceList.ItemPredicate))];
		}
		else
		{
			Highlights = null;
		}
		OnHighlightsChanged?.Invoke();
	}

	Tween scrollTween;
	void SelectMission(string guid) => SelectMission(GameMission.MissionDict.GetValueOrDefault(guid));
	int TheaterIndexOf(GameMission mission)=> mission.TheaterCat switch
	{
		"s" => 0,
		"p" => 1,
		"c" => 2,
		"t" => 3,
		"v" => 4,
		_ => 0,
	};
	public void SelectMission(GameMission mission = null)
	{
		bool forceWarpImmediate = false;
		if (!IsVisibleInTree())
		{
			Visible = true;
			forceWarpImmediate = true;
		}

		if (zoneTabs.LatestTab > 0 && zoneTabs.LatestTab != TheaterIndexOf(mission) + 1)
			forceWarpImmediate = true;

		//if the prev map node was a temporary one, this will hide it again
		if (selectedMission is not null)
			theaters[TheaterIndexOf(selectedMission)].GetNodeWithMission(null);

		selectedMission = mission;
		OnSelectedChanged?.Invoke();
		HoverMission();

		if (preventMapWarp && !forceWarpImmediate)
			return;

		ScrollToSelectedMission(forceWarpImmediate);
	}

	void ScrollToSelectedMission(bool forceImmediate = false)
	{
		int targetTheaterIdx = TheaterIndexOf(selectedMission);

		bool warpImmediate = false;
		if (zoneTabs.LatestTab > 0 && zoneTabs.LatestTab != targetTheaterIdx + 1)
		{
			zoneTabs.SetTabPressed(targetTheaterIdx + 1);
			warpImmediate = true;
		}

		var theater = theaters[targetTheaterIdx];
		var missionNode = theater.GetNodeWithMission(selectedMission);
		var targetPos = theaterContainer.GetGlobalTransform().AffineInverse() * missionNode.GlobalPosition + missionNode.Size * 0.5f;

		scrollTween?.Kill();
		scrollTween = null;

		if (warpImmediate)
		{
			Helpers.Defer(() => ScrollTarget = targetPos);
			return;
		}
		ScrollTarget = CurrentCenterScrollTarget;

		var targetScrollPos = TargetToScroll(targetPos);
		var fromScrollPos = TargetToScroll(ScrollTarget);
		//GD.Print($"Distance: {targetScrollPos.DistanceTo(fromScrollPos)} ({targetScrollPos} vs {fromScrollPos})");
		bool longDistance = targetScrollPos.DistanceTo(fromScrollPos) > Mathf.Lerp(scrollBox.Size.X, scrollBox.Size.Y, 0.5f);

		float duration = Input.IsKeyPressed(Key.Alt) ? (0.125f + (0.10f / MapZoom)) : 0.2f;

		scrollTween = CreateTween().SetTrans(Tween.TransitionType.Quad).SetParallel();
		if (longDistance && MapZoom > 0.5f)
		{
			duration = 0.5f;
			float target = Input.IsKeyPressed(Key.Alt) ? 1.0f : MapZoom;
			scrollTween.TweenProperty(this, "MapZoom", 0.5, duration * 0.5).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
			scrollTween.TweenProperty(this, "MapZoom", target, duration * 0.5).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic).SetDelay(duration * 0.5);
		}
		else if (Input.IsKeyPressed(Key.Alt))
			scrollTween.TweenProperty(this, "MapZoom", 1.0f, duration).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		scrollTween.TweenProperty(this, "ScrollTarget", targetPos, duration);
		scrollTween.Finished += () =>
		{
			var vp = GetViewport();
			vp.WarpMouse(vp.GetMousePosition());
		};
	}

	GameMission lastHoveredMission;
	public GameMission selectedMission { get; private set; }

	void HoverMission(string guid) => HoverMission(GameMission.MissionDict.GetValueOrDefault(guid));
	void HoverMission(GameMission mission = null)
	{
		if (mission is not null)
			lastHoveredMission = mission;
		mission ??= (previewMissionHovered ? lastHoveredMission : null) ?? selectedMission;
		previewMission?.Visible = mission is not null;
		previewMission?.SetMission(mission);
	}

	void ClearVisibleMission()
	{
		//if the prev map node was a temporary one, this will hide it again
		if (selectedMission is not null)
			theaters[TheaterIndexOf(selectedMission)].GetNodeWithMission(null);
		selectedMission = null;
		lastHoveredMission = null;
		previewMission?.Visible = false;
		previewMission?.ClearMission();
	}

	Vector2 MapSize
	{
		get => field;
		set
		{
			field = value;
			UpdateMapSize();
		}
	}

	Vector2I Scroll
	{
		get => new(scrollBox.ScrollHorizontal, scrollBox.ScrollVertical);
		set
		{
			scrollBox.ScrollHorizontal = value.X;
			scrollBox.ScrollVertical = value.Y;
		}
	}

	Vector2 ScrollTarget
	{
		get => field;
		set
		{
			field = value;
			Scroll = TargetToScroll(value);
		}
	}

	Vector2I TargetToScroll(Vector2 target)
	{
		var targetPos = mapInputSource.GetGlobalTransform().AffineInverse() * (theaterContainer.GetGlobalTransform() * target);
		var targetScroll = (Vector2I)(targetPos - scrollBox.Size * 0.5f);
		return targetScroll.Clamp(Vector2I.Zero, (Vector2I)(mapInputSource.Size - scrollBox.Size).Max(Vector2I.Zero));
	}

	Vector2 CurrentCenterScrollTarget => theaterContainer.GetGlobalTransform().AffineInverse() * (mapInputSource.GetGlobalTransform() * (Scroll + scrollBox.Size * 0.5f));

	float MapZoom
	{
		get => field;
		set
		{
			field = Mathf.Clamp(value, minZoom, maxZoom);
			UpdateMapSize();
		}
	} = 1;

	void UpdateMapSize()
	{
		theaterScaler?.OffsetTransformScale = Vector2.One * MapZoom;
		Vector2 trueMinSize = scrollBox?.GetCombinedMinimumSize() ?? Vector2.Zero;
		theaterScaler?.CustomMinimumSize = trueMinSize.Max(MapSize * MapZoom);
		theaterContainer?.CustomMinimumSize = MapSize.Max(trueMinSize / MapZoom);
		backgroundClouds.SetShaderFloat(1 / MapZoom, "scale");
		Helpers.Defer(() => backgroundClouds.SetShaderVector(mapBox.Position, "offset"));
	}
}
