using Amazon.Runtime.Internal.Transform;
using Godot;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using static GameMission;
using ColorDict = Godot.Collections.Dictionary<string, Godot.Color>;
using RuleDict = Godot.Collections.Dictionary<string, string[]>;
using StringDict = Godot.Collections.Dictionary<string, string>;

public partial class MissionTheaterTiles : Control
{

	public event Action<string> OnMissionPressed;
	public event Action<string> OnMissionHovered;

	[Export]
	string testTargetCat;
	[ExportGroup("Environment")]
	[Export]
	float envPaddingFactor;
	[Export]
	int envDownsampling = 4;
	[Export]
	Texture2D envBlitTexture;
	[Export]
	Vector2 envCellSize;
	[Export]
	Vector2 envOffset;
	[ExportSubgroup("Clouds")]
	[Export]
	Material cloudBlitMat;
	[Export]
	ShaderHook cloudTarget;
	[ExportSubgroup("Biomes")]
	[Export]
	StringDict defaultBiomeMap;
	[Export]
	RuleDict biomeRules;
	[Export]
	ColorDict biomeColours;
	[Export]
	Material biomeBlitMat;
	[Export]
	ShaderHook biomeTarget;
	[ExportSubgroup("Tiles")]
	[Export]
	RuleDict tileDecorRules;
	[Export]
	Texture2D[] tileDecorTextures;
	[Export]
	Control tileParent;
	[Export]
	Vector2 tileSize;
	[ExportGroup("Mission Nodes")]
	[Export]
	int prespawnNodes = 40;
	[Export]
	bool invertVShift = false;
	[Export]
	PackedScene missionNodeScene;
	[Export]
	Control missionNodeParent;
	[Export]
	Vector2 nodePadding;

	DrawableTexture2D environmentTexture;

	MissionEntry fallbackNode;
	List<MissionEntry> missionNodeList = [];
	List<TextureRect> tileDecorList = [];

	public override void _Ready()
	{
		Setup();
	}

	bool isSetup;
	void Setup()
	{
		if (isSetup)
			return;
		isSetup = true;
		//var biomeKeys = biomeRules.Keys.Intersect(biomeColours.Keys).ToArray();
		//biomeRuleList = [.. biomeKeys.Select(k => new BiomeRule(k, biomeRules[k], biomeColours[k]))];
		BuildTileRules(biomeRules, biomeColours, tileDecorRules, tileDecorTextures);

		environmentTexture = new();

		cloudTarget?.Texture = environmentTexture;
		biomeTarget?.Texture = environmentTexture;

		ItemRectChanged += OnItemRectChanged;

		for (int i = 0; i < prespawnNodes; i++)
		{
			missionNodeList.Add(CreateMissionEntry());
			tileDecorList.Add(CreateTileDecor());
		}
		fallbackNode = CreateMissionEntry();
		fallbackNode.Visible = false;
	}

	static bool tileRulesBuilt = false;
	static Dictionary<string, Color> ztToBiomeColour = [];
	static Dictionary<string, Texture2D> ztToDecorTexture = [];
	static void BuildTileRules(RuleDict biomeRules, ColorDict biomeColours, RuleDict tileDecorRules, Texture2D[] tileDecorTextures)
	{
		if (tileRulesBuilt)
			return;
		tileRulesBuilt = true;
		var biomeKeys = biomeRules.Keys.Intersect(biomeColours.Keys).ToArray();
		var tileTexDict = tileDecorTextures.ToDictionary(t => t.ResourcePath.Split('/')[^1].Split('.')[0]);
		var tileKeys = tileDecorRules.Keys.Intersect(tileTexDict.Keys).ToArray();

		foreach (var bKey in biomeKeys)
		{
			foreach (var rule in biomeRules[bKey].Where(r => r.StartsWith("BP_")))
				ztToBiomeColour.Add(rule, biomeColours[bKey]);
		}

		foreach (var tKey in tileKeys)
		{
			foreach (var rule in tileDecorRules[tKey].Where(r => r.StartsWith("BP_")))
				ztToDecorTexture.Add(rule, tileTexDict[tKey]);
		}

		var allZoneThemes = GameItemTemplate.GetTemplatesOfType("ZoneTheme");
		foreach (var theme in allZoneThemes)
		{
			foreach (var bKey in biomeKeys)
			{
				if (biomeRules[bKey].Any(r => Regex.IsMatch(theme.ItemName, r)))
				{
					ztToBiomeColour.TryAdd(theme.Name, biomeColours[bKey]);
					break;
				}
			}
			foreach (var tKey in tileKeys)
			{
				if (tileDecorRules[tKey].Any(r => Regex.IsMatch(theme.ItemName, r)))
				{
					ztToDecorTexture.TryAdd(theme.Name, tileTexDict[tKey]);
					break;
				}
			}
		}
	}


	string hoveredGUID = null;
	MissionEntry CreateMissionEntry()
	{
		var newMission = missionNodeScene.Instantiate<MissionEntry>();
		newMission.OnMissionPressed += guid => OnMissionPressed?.Invoke(guid);
		newMission.OnMissionHover += (guid, hoverState) =>
		{
			if (hoverState && hoveredGUID != guid)
				hoveredGUID = guid;
			else if (!hoverState && hoveredGUID == guid)
				hoveredGUID = null;
			else
				return;
			OnMissionHovered?.Invoke(null);
		};
		missionNodeParent.AddChild(newMission);
		return newMission;
	}

	TextureRect CreateTileDecor()
	{
		TextureRect newTile = new()
		{
			CustomMinimumSize = new(tileSize.X, tileSize.X),
			MouseFilter = MouseFilterEnum.Ignore,
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
		};
		tileParent.AddChild(newTile);
		return newTile;
	}

	public MissionEntry GetNodeWithMission(GameMission mission)
	{
		var mainNode = missionNodeList.FirstOrDefault(entry => entry.currentMission == mission);
		if(mainNode is null)
		{
			fallbackNode.SetMission(mission);
			PositionMissionEntry(fallbackNode);
			fallbackNode.Visible = mission is not null;
			return fallbackNode;
		}
		else
		{
			fallbackNode.Visible = false;
			return mainNode;
		}
	}

	private void OnItemRectChanged()
	{
		cloudTarget?.SetShaderVector(-Position, "offset");
	}

	Vector2I boundsStart;
	Vector2I boundsSize;

	static Vector2I[] TilesSurrounding(Vector2I tileCoords)
	{
		var offset = tileCoords.X % 2 == 1 ? Vector2I.Down : Vector2I.Up;
		return [
			tileCoords + Vector2I.Up,
			tileCoords + Vector2I.Down,
			tileCoords + Vector2I.Left,
			tileCoords + Vector2I.Right,
			tileCoords + offset + Vector2I.Left,
			tileCoords + offset + Vector2I.Right,
		];
	}

	public async void LoadTiles(bool playableOnly)
	{
		Setup();
		var theater = GameMission.TheaterList.FirstOrDefault(t => t.category == testTargetCat);
		if (theater is null)
		{
			GD.Print("Theater Tiles: No Theater");
			return;
		}

		var missions = theater.missions.Where(m => playableOnly && GameAccount.ActiveAccount.isOwned ? m.PlayableBy(GameAccount.ActiveAccount) : !m.IsStoryMission).ToArray();
		var tiles = theater.tiles;
		
		var tileCoords = tiles.Select(t => t.Coordinates).ToArray();
		var xCoords = tileCoords.Select(c => c.X).ToArray();
		var yCoords = tileCoords.Select(c => c.Y).ToArray();

		boundsStart = new(xCoords.Min(), yCoords.Min());
		boundsSize = new Vector2I(xCoords.Max() + 1, yCoords.Max() + 1) - boundsStart;
		var missionCoords = missions.Select(m => m.tile.Coordinates).ToFrozenSet();

		Size = envOffset * 2 + (boundsSize * envCellSize * new Vector2(0.75f, 1));

		//todo: use a blit to just reset the alpha, without resetting the biomes
		var defaultBiomeColour = biomeColours.GetValueOrDefault(defaultBiomeMap.GetValueOrDefault(theater.uniqueId, "Water"), Colors.White);
		environmentTexture.Setup((int)Size.X / envDownsampling, (int)Size.Y / envDownsampling, DrawableTexture2D.DrawableFormat.Rgba8, defaultBiomeColour);

		List<Rect2I> cloudRects = [];
		Rect2I portalRect = default;
		HashSet<Vector2I> portalCoords = tiles.FirstOrDefault(t => t.zoneTheme?.Split('.')[^1].StartsWith("BP_ZT_DUDEBRO") == true) is { } portalTile ? [..TilesSurrounding(portalTile.Coordinates)] : [];
		for (int i = 0; i < tiles.Length; i++)
		{
			var tile = tiles[i];

			bool stampAlpha = missionCoords.Contains(tile.Coordinates) || TilesSurrounding(tile.Coordinates).Any(missionCoords.Contains);

			var colour = defaultBiomeColour;
			string ztId = tile.zoneTheme?.Split('.')[^1] ?? "";

			if (ztToBiomeColour.TryGetValue(ztId, out var bCol))
				colour = bCol;

			var cell = tile.Coordinates - boundsStart;
			cell.Y = boundsSize.Y - 1 - cell.Y;
			var rect = GetStampRect(cell, tile.Coordinates.X % 2 == 1);

			if (ztId.StartsWith("BP_ZT_DUDEBRO"))
			{
				portalRect = rect;
				portalRect.Size *= 2;
				portalRect.Position -= (portalRect.Size - rect.Size) / 2;
			}

			StampEnv(rect, biomeBlitMat, colour);

			if (stampAlpha)
				cloudRects.Add(rect);

			if (i >= tileDecorList.Count)
				tileDecorList.Add(CreateTileDecor());
			tileDecorList[i].Texture = portalCoords.Contains(tile.Coordinates) ? null : ztToDecorTexture.GetValueOrDefault(ztId);
			PositionGridItem(tileDecorList[i], tile.Coordinates, tileDecorList[i].Texture?.ResourcePath.EndsWith("Tile_Route99.tres") == true ? 0 : 5);
		}

		if (portalRect.Size.Length()>0.1f)
			StampEnv(portalRect, biomeBlitMat, biomeColours.TryGetValue("Spooky", out var spookyCol) ? spookyCol : defaultBiomeColour);

		foreach (var rect in cloudRects)
		{
			StampEnv(rect, cloudBlitMat);
		}

		for (int i = 0; i < missionNodeList.Count; i++)
		{
			missionNodeList[i].ClearMission();
			missionNodeList[i].Visible = false;
		}

		if (missions.Length > missionNodeList.Count)
			GD.Print($"Theater {testTargetCat}: About to spawn {missions.Length - missionNodeList.Count} mission nodes");

		for (int i = 0; i < missions.Length; i++)
		{
			if (i >= missionNodeList.Count)
				missionNodeList.Add(CreateMissionEntry());
			var missionEntry = missionNodeList[i];
			missionEntry.SetMission(missions[i]);
			PositionMissionEntry(missionEntry);
			missionEntry.Visible = true;
		}
	}

	void PositionMissionEntry(MissionEntry entry) => PositionGridItem(entry, entry.currentMission.tile.Coordinates);
	//{
	//	var tileCoords = entry.currentMission.tile.Coordinates;
	//	var tileCell = tileCoords - boundsStart;
	//	tileCell.Y = boundsSize.Y - 1 - tileCell.Y;
	//	var extraOffset = (tileCoords.X % 2 == 1) ? entry.Size.Y * -0.5f : 0;
	//	entry.Position = (Vector2.Down * extraOffset) + (tileCell * (entry.Size * new Vector2(0.75f, 1) + nodePadding));
	//}
	void PositionGridItem(Control gridItem, Vector2I coords, float randomOffsetScale = 0)
	{
		var tileCell = coords - boundsStart;
		tileCell.Y = boundsSize.Y - 1 - tileCell.Y;
		var extraOffset = (coords.X % 2 == 1) ? tileSize.Y * -0.5f : 0;
		gridItem.Position = (Vector2.Down * extraOffset) + (tileCell * (tileSize * new Vector2(0.75f, 1) + nodePadding));
		if (randomOffsetScale > 0.1)
		{
			ulong seed = (ulong)(coords.X * 200 + coords.Y);
			var value = GD.RandFromSeed(ref seed) % 1000;
			var vec = Vector2.FromAngle(value * 0.002f * Mathf.Pi);
			gridItem.Position += vec * randomOffsetScale;
		}
	}

	Rect2I GetStampRect(Vector2I cell, bool evenTile)
	{
		var paddingAmount = envCellSize.X * envPaddingFactor;
		var extraOffset = evenTile ? envCellSize.Y * -0.5f : 0;
		var blitPos = envOffset + (Vector2.Down * extraOffset) + (cell * envCellSize * new Vector2(0.75f, 1)) - (Vector2.One * paddingAmount);
		var blitSize = (int)(envCellSize.X + paddingAmount * 2);
		return new((Vector2I)blitPos / envDownsampling, Vector2I.One * blitSize / envDownsampling);
	}

	void StampEnv(Rect2I rect, Material blitMat) => StampEnv(rect, blitMat, Colors.White);
	void StampEnv(Rect2I rect, Material blitMat, Color modulate) => 
		environmentTexture.BlitRect(rect, envBlitTexture, material: blitMat, modulate: modulate);
}
