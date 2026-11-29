using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public partial class MissionInterfaceNew : Control
{
	public static MissionInterfaceNew Instance { get; private set; }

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
			SetVisibleMission();
		};
		theaterContainer.GrowHorizontal = GrowDirection.End;
		theaterContainer.GrowVertical = GrowDirection.End;

		//TestPrint();
		ProcessPriority = 1;
		UpdateMapSize();
		foreach (var theater in theaters)
		{
			theater.ItemRectChanged += () => mapUpdateQueued = true;
			theater.MissionSelected += SelectMission;
			theater.MissionHovered += HoverMission;
		}
		VisibilityChanged += TryLoadMissions;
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
			MapZoom = 0.25f;
			Helpers.Defer(() => Scroll = (Vector2I)(mapBox.Size - scrollBox.Size) / 2, 1);
		};

		toDoRewardsHighlight.Toggled += value =>
		{
			if (value)
				allRewardsHighlight.ButtonPressed = false;
			//refresh highlights
		};
		allRewardsHighlight.Toggled += value =>
		{
			if (value)
				toDoRewardsHighlight.ButtonPressed = false;
			//refresh highlights
		};
	}

	private void OnAccountChange()
	{
		if (playableFilter.ButtonPressed)
			MarkMissionsForUpdate();
	}

	public override void _ExitTree()
	{
		if (Instance == this)
			Instance = null;
		GameMission.OnMissionsInvalidated -= InvalidateMissions;
		GameMission.OnMissionsUpdated -= MarkMissionsForUpdate;
	}

	private async void UpdateTabs()
	{
		venturesBar.Visible = zoneTabs.LatestTab == 5 && GameAccount.ActiveAccount.isOwned;
		UpdateMap();
		await Helpers.WaitForFrame();
		//todo: find center of map
		Scroll = (Vector2I)(mapBox.Size - scrollBox.Size) / 2;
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
				dragBlocker.GrabFocus();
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
		if (@event is InputEventKey key)
		{
			if (key.Keycode == Key.R && key.Pressed)
			{
				GD.Print("Reload");
				TryLoadMissions();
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

	bool mapUpdateQueued;

	public override void _Process(double delta)
	{
		if (mapUpdateQueued)
		{
			mapUpdateQueued = false;
			UpdateMap();
		}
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

	public HashSet<GameMission> Highlights { get; private set; } = [];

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
			Highlights.Clear();
		}
		//invoke highlights changed event
	}

	void HoverMission(string guid)
	{
		SetVisibleMission(GameMission.MissionDict.GetValueOrDefault(guid));
	}

	Tween scrollTween;
	void SelectMission(string guid)
	{
		//set selected mission, force include seleted mission when filtering
		var mission = GameMission.MissionDict.GetValueOrDefault(guid);
		int targetTheaterIdx = mission.TheaterCat switch
		{
			"s" => 0,
			"p" => 1,
			"c" => 2,
			"t" => 3,
			"v" => 4,
			_ => 0,
		};

		bool warpImmediate = false;
		if (zoneTabs.LatestTab > 0)
		{
			//if current tab is incorrect, switch tab to correct theater, and warp immediately
		}

		selectedMission = GameMission.MissionDict.GetValueOrDefault(guid);
		SetVisibleMission();

		if (preventMapWarp && !warpImmediate)
			return;

		var theater = theaters[targetTheaterIdx];
		var missionNode = theater.GetNodeWithMission(mission);
		//var targetPos = (mapInputSource.GetGlobalTransform().AffineInverse() * missionNode.GlobalPosition) + missionNode.Size * 0.5f * MapZoom;
		//var targetScroll = (Vector2I)(targetPos - scrollBox.Size * 0.5f);
		//targetScroll = targetScroll.Clamp(Vector2I.Zero, (Vector2I)(mapInputSource.Size-scrollBox.Size));
		var targetPos = theaterContainer.GetGlobalTransform().AffineInverse() * missionNode.GlobalPosition + missionNode.Size * 0.5f;

		scrollTween?.Kill();
		scrollTween = null;

		if (warpImmediate)
		{
			//Scroll = targetScroll;
			ScrollTarget = targetPos;
			return;
		}
		ScrollTarget = CurrentCenterScrollTarget;

		float duration = Input.IsKeyPressed(Key.Alt) ? (0.125f + (0.10f / MapZoom)) : 0.15f;

		scrollTween = CreateTween().SetTrans(Tween.TransitionType.Quad).SetParallel();
		//scrollTween.TweenProperty(this, "Scroll", targetScroll, 0.1f);
		if (Input.IsKeyPressed(Key.Alt))
			scrollTween.TweenProperty(this, "MapZoom", 1.0, duration).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		scrollTween.TweenProperty(this, "ScrollTarget", targetPos, duration);
		scrollTween.Finished += () =>
		{
			var vp = GetViewport();
			vp.WarpMouse(vp.GetMousePosition());
		};

	}

	GameMission lastHoveredMission;
	GameMission selectedMission;
	void SetVisibleMission(GameMission mission = null)
	{
		if (mission is not null)
			lastHoveredMission = mission;
		mission ??= (previewMissionHovered ? lastHoveredMission : null) ?? selectedMission;
		previewMission?.Visible = mission is not null;
		previewMission?.SetMission(mission);
	}

	void ClearVisibleMission()
	{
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
			var targetPos = mapInputSource.GetGlobalTransform().AffineInverse() * (theaterContainer.GetGlobalTransform() * value);
			var targetScroll = (Vector2I)(targetPos - scrollBox.Size * 0.5f);
			Scroll = targetScroll.Clamp(Vector2I.Zero, (Vector2I)(mapInputSource.Size - scrollBox.Size).Max(Vector2I.Zero));
		}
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
