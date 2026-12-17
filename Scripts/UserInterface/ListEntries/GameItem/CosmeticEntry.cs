using Godot;
using System.Threading;

public partial class CosmeticEntry : GameItemEntry
{
	[Signal]
	public delegate void BufferingEventHandler(bool value);

	protected override void UpdateItem(GameItem updatedItem)
	{
		if (!IsInstanceValid(this) || !IsInsideTree())
			return;
		base.UpdateItem(updatedItem);
		EmitSignalBuffering(false);
		FetchIcon();
	}

	CancellationTokenSource iconCTS;
	async void FetchIcon()
	{
		if (displayItem is null || displayItem.template is not null)
			return;
		EmitSignalBuffering(true);
		iconCTS = iconCTS.CancelAndRegenerate(out var ct);
		var cosmoIcon = CosmoRequests.GetItemIcon(displayItem.templateId);
		var texture = await cosmoIcon.FetchTexture();
		if (ct.IsCancellationRequested)
			return;
		EmitSignalIconChanged(texture);
		EmitSignalBuffering(false);
	}
}
