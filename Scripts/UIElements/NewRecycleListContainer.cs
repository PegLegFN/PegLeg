using Godot;
using System;
using System.Collections.Generic;
using System.Threading;

public partial class NewRecycleListContainer : Container, IListHandler
{
	enum RecycleLayoutMode
	{
		VList,
		HList,
		DynamicGrid,
	}

	[Export]
	Control viewportParent;
	[Export]
	PackedScene recycleEntryScene;
	[Export]
	ColorRect blinkRect;
	[Export]
	RecycleLayoutMode layoutMode;
	[Export]
	Vector2 spacing = new(5, 5);
	[Export]
	Vector4 padding = new(0, 0, 0, 0);//todo: implement padding to skip having a margincontainer parent
	[Export]
	Vector2 shift = new(0.5f, 0.5f);
	[Export]
	Vector2 extendViewportBounds = new(100,100);
	[Export]
	bool debug;

	Queue<IListEntry> pooledEntries = null;
	Dictionary<int, IListEntry> activeEntries = [];
	IListProvider currentListProvider;
	IListEntry basisEntry;
	LayoutProvider currentLayoutProvider;
	LayoutProvider.LayoutInfo currentLayoutInfo;
	Action<IListEntry> entryConfigurer;

	public override void _Ready()
	{
		ProcessPriority = 2;
		CheckItems();
	}

	public void SetCustomPool(ref Queue<IListEntry> customPool)
	{
		pooledEntries = customPool;
	}
	public void SetEntryConfigurer(Action<IListEntry> configurer)
	{
		entryConfigurer = configurer;
	}

	void Setup()
	{
		if (currentLayoutProvider is not null)
			return;
		currentLayoutProvider = layoutMode switch
		{
			RecycleLayoutMode.VList => new VListLayoutProvider(),
			RecycleLayoutMode.HList => new HListLayoutProvider(),
			RecycleLayoutMode.DynamicGrid => new DynamicGridLayoutProvider(),
			_ => new VListLayoutProvider(),
		};

		if (viewportParent is not null && !viewportParent.IsAncestorOf(this))
			viewportParent = null;
		if (viewportParent is null)
		{
			viewportParent = this;
			while (viewportParent.GetParent() is Control parentControl)
			{
				viewportParent = parentControl;
				if (viewportParent is ScrollContainer sc &&
						(
							sc.HorizontalScrollMode != ScrollContainer.ScrollMode.Disabled ||
							sc.VerticalScrollMode != ScrollContainer.ScrollMode.Disabled
						)
					)
					break;
			}
		}
		ItemRectChanged += MarkLayoutDirty;
		viewportParent.ItemRectChanged += MarkLayoutDirty;

		basisEntry = recycleEntryScene.Instantiate<IListEntry>();
		var basisNode = basisEntry.Node;
		AddChild(basisNode);
		basisNode.Visible = false;
		basisNode.Size = Vector2.Zero;
		basisNode.Name = $"{Name}.BasisNode";
		basisNode.MinimumSizeChanged += MarkLayoutDirty;
	}

	public void LinkListProvider(IListProvider newProvider)
	{
		currentListProvider = newProvider;
		foreach (var entry in activeEntries.Values)
			entry.SetListProvider(newProvider);
		currentLayoutInfo = CreateLayoutInfo();
		CheckItems(true);
	}

	bool listDirty = false;
	bool dataDirty = false;
	void MarkLayoutDirty() => listDirty = true;
	public void MarkListDirty()
	{
		listDirty = true;
		dataDirty = true;
	}
	public override void _Process(double delta) => CheckItems();

	public override Vector2 _GetMinimumSize() => currentLayoutProvider?.GetMinSize(currentLayoutInfo, GetGlobalRect(), true) ?? Vector2.Zero;

	LayoutProvider.LayoutInfo CreateLayoutInfo() => new()
	{
		listProvider = currentListProvider,
		basisEntry = basisEntry,
		spacing = spacing,
		shift = shift,
	};

	readonly List<LayoutProvider.EntryLayout> visibleEntries = [];
	readonly HashSet<int> visibleIndices = [];
	readonly List<int> lostIndices = [];
	Vector2 lastListSize = Vector2.Zero;
	Vector2 lastMinimumSize = Vector2.Zero;

	void IListHandler.UpdateList() => CheckItems(true);
	
	Vector2 prevRelativePos;
	void CheckItems() => CheckItems(false);
	void ForceCheckItems() => CheckItems(true);
	void CheckItems(bool force)
	{
		Setup();
		if (currentListProvider is null)
		{
			if (activeEntries.Count == 0 && lastMinimumSize == Vector2.Zero)
				return;
			pooledEntries ??= [];
			foreach (var entry in activeEntries.Values)
			{
				entry.Node.Visible = false;
				pooledEntries.Enqueue(entry);
			}
			activeEntries.Clear();
			lastMinimumSize = Vector2.Zero;
			UpdateMinimumSize();
			return;
		}
		Vector2 relativePos = GlobalPosition - viewportParent.GlobalPosition;
		if (!force)
		{
			if (!IsVisibleInTree())
				return;
			if (!listDirty && relativePos == prevRelativePos)
				return;
		}
		using var _ = PerfTimer.Start($"NewRecyclePerf", debug ? 5 : 5000);
		prevRelativePos = relativePos;
		bool layoutChanged = listDirty;
		force |= dataDirty;
		listDirty = false;
		dataDirty = false;

		var viewportRect = viewportParent.GetGlobalRect();
		var listRect = GetGlobalRect();

		//havent tested this yet, should work for padding tho i think
		listRect.Position = listRect.Position + new Vector2(padding.X, padding.Y);
		listRect.Size = listRect.Size - new Vector2(padding.X + padding.Z, padding.Y + padding.W);

		//Vector2 sizeScale = Vector2.One;
		//if (listRect.Size.X > 0)
		//	sizeScale.X = Size.X / listRect.Size.X;
		//if (listRect.Size.Y > 0)
		//	sizeScale.Y = Size.Y / listRect.Size.Y;
		//viewportRect.Size *= sizeScale;
		//listRect.Size *= sizeScale;
		ScaleRects(ref listRect, ref viewportRect, Size);

		if (currentLayoutInfo.listProvider != currentListProvider || currentLayoutInfo.basisEntry != basisEntry)
			currentLayoutInfo = CreateLayoutInfo();

		//update list rect using layout provider min size
		var minimumSize = currentLayoutProvider.GetMinSize(currentLayoutInfo, listRect, true);
		if (minimumSize != lastMinimumSize)
		{
			lastMinimumSize = minimumSize;
			UpdateMinimumSize();
		}
		listRect.Size = currentLayoutProvider.GetMinSize(currentLayoutInfo, listRect, false);

		//viewportRect.Size += extendViewportBounds;
		//viewportRect.Position -= extendViewportBounds / 2;

		//Vector2 relativeViewportPos = viewportRect.Position - listRect.Position;
		//Vector2 clampedViewportPos = new(
		//	Mathf.Max(relativeViewportPos.X, 0),
		//	Mathf.Max(relativeViewportPos.Y, 0)
		//);
		//Rect2 relativeVisibleRect = new(
		//	clampedViewportPos,
		//	new(
		//		Mathf.Max(Mathf.Min(relativeViewportPos.X + viewportRect.Size.X, listRect.Size.X) - clampedViewportPos.X, 0),
		//		Mathf.Max(Mathf.Min(relativeViewportPos.Y + viewportRect.Size.Y, listRect.Size.Y) - clampedViewportPos.Y, 0)
		//	)
		//);
		Rect2 relativeVisibleRect = GetRelativeRect(listRect, viewportRect, extendViewportBounds);

		visibleEntries.Clear();
		visibleIndices.Clear();
		if (relativeVisibleRect.Size.X > 0 && relativeVisibleRect.Size.Y > 0)
			currentLayoutProvider.GetVisibleEntryLayouts(currentLayoutInfo, relativeVisibleRect, listRect, visibleEntries);

		bool indicesMatch = visibleEntries.Count == activeEntries.Count;
		foreach (var entry in visibleEntries)
		{
			visibleIndices.Add(entry.index);
			indicesMatch &= activeEntries.ContainsKey(entry.index);
		}
		if (!layoutChanged && (!force || visibleEntries.Count == 0) && listRect.Size == lastListSize && indicesMatch)
			return;

		lastListSize = listRect.Size;
		pooledEntries ??= [];
		lostIndices.Clear();
		foreach (var index in activeEntries.Keys)
			if (!visibleIndices.Contains(index))
				lostIndices.Add(index);
		foreach (var index in lostIndices)
		{
			var entry = activeEntries[index];
			activeEntries.Remove(index);
			entry.Node.Visible = false;
			pooledEntries.Enqueue(entry);
		}

		foreach (var layoutEntry in visibleEntries)
		{
			bool newEntry = !activeEntries.TryGetValue(layoutEntry.index, out var listEntry);
			if (newEntry)
			{
				if (!pooledEntries.TryDequeue(out listEntry))
				{
					var instantiatedEntry = recycleEntryScene.Instantiate<IListEntry>();
					AddChild(instantiatedEntry.Node);
					entryConfigurer?.Invoke(instantiatedEntry);
					listEntry = instantiatedEntry;
				}
				listEntry.SetListProvider(currentListProvider);
				activeEntries.Add(layoutEntry.index, listEntry);
			}
			listEntry.Node.Visible = true;
			listEntry.SetTargetListIndex(layoutEntry.index, force || newEntry);
			if (force || layoutChanged || newEntry || listEntry.Node.Position != layoutEntry.rect.Position || listEntry.Node.Size != layoutEntry.rect.Size)
				FitChildInRect(listEntry.Node, layoutEntry.rect);
		}
		PerformBlink();
		//GD.Print("active: " + activeEntries.Count);
		//FitChildInRect(demoRect, relativeVisibleRect);
	}

	//this accounts for differences in scale between the local size and global rect size
	public static void ScaleRects(ref Rect2 baseGlobalRect, ref Rect2 viewportGlobalRect, Vector2 baseLocalSize)
	{
		Vector2 sizeScale = Vector2.One;
		if (baseGlobalRect.Size.X > 0)
			sizeScale.X = baseLocalSize.X / baseGlobalRect.Size.X;
		if (baseGlobalRect.Size.Y > 0)
			sizeScale.Y = baseLocalSize.Y / baseGlobalRect.Size.Y;

		viewportGlobalRect.Size *= sizeScale;
		baseGlobalRect.Size *= sizeScale;
	}

	public static Rect2 GetRelativeRect(Rect2 baseGlobalRect, Rect2 viewportGlobalRect, Vector2 extendBounds = default)
	{
		if (extendBounds.X > 0 && extendBounds.Y > 0)
		{
			viewportGlobalRect.Size += extendBounds;
			viewportGlobalRect.Position -= extendBounds / 2;
		}
		Vector2 relativeViewportPos = viewportGlobalRect.Position - baseGlobalRect.Position;
		Vector2 clampedViewportPos = new(
			Mathf.Max(relativeViewportPos.X, 0),
			Mathf.Max(relativeViewportPos.Y, 0)
		);
		return new(
			clampedViewportPos,
			new(
				Mathf.Max(Mathf.Min(relativeViewportPos.X + viewportGlobalRect.Size.X, baseGlobalRect.Size.X) - clampedViewportPos.X, 0),
				Mathf.Max(Mathf.Min(relativeViewportPos.Y + viewportGlobalRect.Size.Y, baseGlobalRect.Size.Y) - clampedViewportPos.Y, 0)
			)
		);
	}

	SemaphoreSlim blinkSemaphore = new(1);
	async void PerformBlink()
	{
		if (blinkSemaphore.CurrentCount == 0 || blinkRect is null)
			return;
		using var _ = await blinkSemaphore.AwaitToken();
		blinkRect.Color = Colors.Red.Lerp(Colors.Transparent, 0.5f);
		await Helpers.WaitForTimer(0.05f);
		blinkRect.Color = Colors.Transparent;
	}

	public abstract class LayoutProvider
	{
		public record struct LayoutInfo(IListProvider listProvider, IListEntry basisEntry, Vector2 spacing, Vector2 shift);
		public abstract Vector2 GetMinSize(LayoutInfo layoutInfo, Rect2 totalRect, bool compressed);

		public record struct EntryLayout(Rect2 rect, int index);
		public abstract void GetVisibleEntryLayouts(LayoutInfo layoutInfo, Rect2 visibleRect, Rect2 totalRect, List<EntryLayout> layouts);
	}

	public abstract class BaseListLayoutProvider : LayoutProvider
	{
		protected abstract Vector2 RelevantAxis { get; }
		private Vector2 IrrelevantAxis => Vector2.One - RelevantAxis;

		public sealed override Vector2 GetMinSize(LayoutInfo layoutInfo, Rect2 totalRect, bool compressed)
		{
			if (layoutInfo.basisEntry is null || layoutInfo.listProvider is null)
				return Vector2.Zero;
			var nodeSize = layoutInfo.basisEntry.Node.GetCombinedMinimumSize();
			var nodeCount = layoutInfo.listProvider.ListItemCount;
			Vector2 scaledSize = (nodeCount * (RelevantAxis * nodeSize)) + ((nodeCount - 1) * (RelevantAxis * layoutInfo.spacing));
			float cappedSize = Mathf.Max(0, Mathf.Max(scaledSize.X, scaledSize.Y));
			return (IrrelevantAxis * (compressed ? nodeSize : totalRect.Size)) + (RelevantAxis * cappedSize);
		}

		public sealed override void GetVisibleEntryLayouts(LayoutInfo layoutInfo, Rect2 visibleRect, Rect2 totalRect, List<EntryLayout> layouts)
		{
			var itemCount = layoutInfo.listProvider?.ListItemCount ?? 0;
			if (itemCount == 0 || layoutInfo.basisEntry is null)
				return;
			var nodeSize = layoutInfo.basisEntry.Node.GetCombinedMinimumSize();

			var relevantStartVec = RelevantAxis * (visibleRect.Position + layoutInfo.spacing);
			var relevantEndVec = relevantStartVec + (RelevantAxis * visibleRect.Size);
			var relevantDivisorVec = RelevantAxis * (nodeSize + layoutInfo.spacing);

			var start = relevantStartVec.X == 0 ? relevantStartVec.Y : relevantStartVec.X;
			var end = relevantEndVec.X == 0 ? relevantEndVec.Y : relevantEndVec.X;
			var divisor = relevantDivisorVec.X == 0 ? relevantDivisorVec.Y : relevantDivisorVec.X;

			if (divisor <= 0)
				return;
			int startingIndex = Mathf.FloorToInt(start / divisor);
			int endingIndex = Mathf.CeilToInt(end / divisor);

			startingIndex = Mathf.Max(startingIndex, 0);
			endingIndex = Mathf.Min(endingIndex, itemCount);

			var indexIncrement = RelevantAxis * (nodeSize + layoutInfo.spacing);
			var entrySize = (RelevantAxis * nodeSize) + (IrrelevantAxis * totalRect.Size);
			for (int i = startingIndex; i < endingIndex; i++)
				layouts.Add(new(new(i * indexIncrement, entrySize), i));
		}
	}

	public class VListLayoutProvider : BaseListLayoutProvider
	{
		protected override Vector2 RelevantAxis => Vector2.Down;
	}

	public class HListLayoutProvider : BaseListLayoutProvider
	{
		protected override Vector2 RelevantAxis => Vector2.Right;
	}
	
	public class DynamicGridLayoutProvider : LayoutProvider
	{
		public override Vector2 GetMinSize(LayoutInfo layoutInfo, Rect2 totalRect, bool compressed)
		{
			if (layoutInfo.basisEntry is null || layoutInfo.listProvider is null)
				return Vector2.Zero;
			var nodeSize = layoutInfo.basisEntry.Node.GetCombinedMinimumSize();

			int colCount = Mathf.Max(Mathf.FloorToInt((totalRect.Size.X + layoutInfo.spacing.X) / (nodeSize.X + layoutInfo.spacing.X)), 1);
			int rowCount = Mathf.CeilToInt((float)layoutInfo.listProvider.ListItemCount / colCount);
			float totalHeight = Mathf.Max(0, (rowCount * nodeSize.Y) + ((rowCount - 1) * layoutInfo.spacing.Y));

			return new(
				compressed ? nodeSize.X : totalRect.Size.X,
				totalHeight
			);
		}

		public override void GetVisibleEntryLayouts(LayoutInfo layoutInfo, Rect2 visibleRect, Rect2 totalRect, List<EntryLayout> layouts)
		{
			var itemCount = layoutInfo.listProvider?.ListItemCount ?? 0;
			if (itemCount == 0 || layoutInfo.basisEntry is null)
				return;
			var nodeSize = layoutInfo.basisEntry.Node.GetCombinedMinimumSize();

			int colCount = Mathf.Max(Mathf.FloorToInt((totalRect.Size.X + layoutInfo.spacing.X) / (nodeSize.X + layoutInfo.spacing.X)), 1);
			int rowCount = Mathf.CeilToInt((float)itemCount / colCount);
			colCount = Mathf.Min(colCount, itemCount);


			Vector2 gridSpacing = layoutInfo.spacing;
			gridSpacing.X = Mathf.Max(gridSpacing.X, 0);
			gridSpacing.Y = Mathf.Max(gridSpacing.Y, 0);
			Vector2 gridOrigin = new(0, 0);
			float extraSpace = totalRect.Size.X - ((nodeSize.X * colCount) + (gridSpacing.X * (colCount - 1)));
			if (layoutInfo.shift.X >= 0)
				gridOrigin.X = extraSpace * layoutInfo.shift.X;
			else if (colCount > 1)
				gridSpacing.X += extraSpace / (colCount - 1);

			int minRow = Mathf.FloorToInt((visibleRect.Position.Y + gridSpacing.Y - gridOrigin.Y) / (nodeSize.Y + gridSpacing.Y));
			int maxRow = Mathf.CeilToInt((visibleRect.Position.Y + visibleRect.Size.Y + gridSpacing.Y - gridOrigin.Y) / (nodeSize.Y + gridSpacing.Y));
			int minCol = Mathf.FloorToInt((visibleRect.Position.X + gridSpacing.X - gridOrigin.X) / (nodeSize.X + gridSpacing.X));
			int maxCol = Mathf.CeilToInt((visibleRect.Position.X + visibleRect.Size.X + gridSpacing.X - gridOrigin.X) / (nodeSize.X + gridSpacing.X));

			minRow = Mathf.Max(minRow, 0);
			minCol = Mathf.Max(minCol, 0);
			maxRow = Mathf.Min(maxRow, rowCount);
			maxCol = Mathf.Min(maxCol, colCount);

			Vector2 increment = nodeSize + gridSpacing;

			for (int c = minCol; c < maxCol; c++)
			{
				for (int r = minRow; r < maxRow; r++)
				{
					int idx = (r * colCount) + c;
					if (idx >= itemCount)
						continue;
					layouts.Add(
						new(
							new(
								gridOrigin + (increment * new Vector2(c, r)), 
								nodeSize
							), 
							(r * colCount) + c
						)
					);
				}
			}

		}
	}
}