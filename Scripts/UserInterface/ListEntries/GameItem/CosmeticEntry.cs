using Godot;
using System.Collections.Generic;
using System.Threading;

public partial class CosmeticEntry : GameItemEntry
{
	[Signal]
	public delegate void BufferingEventHandler(bool value);

	//cosmo doesnt work for wraps, sprays, and emoticons, so this is a scuffed fallback
	[Export]
	Godot.Collections.Dictionary<string, Texture2D> scuffedCosmeticFallback = [];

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
		var texture = scuffedCosmeticFallback.GetValueOrDefault(displayItem.templateId);
		if (texture is null)
		{
			var cosmo = CosmoRequests.GetItemIcon(displayItem.templateId);
			//cosmo.Print("Cosmo Entry Icon");
			texture = await cosmo.FetchTexture();
			if (ct.IsCancellationRequested)
				return;
			if (texture is null)
			{
				cosmo = CosmoRequests.GetItemPreview(displayItem.templateId);
				//cosmo.Print("Cosmo Entry Preview");
				texture = await cosmo.FetchTexture();
				if (ct.IsCancellationRequested)
					return;
			}
		}
		EmitSignalIconChanged(texture ?? PegLegResourceManager.defaultIcon);
		EmitSignalBuffering(false);
	}
}
