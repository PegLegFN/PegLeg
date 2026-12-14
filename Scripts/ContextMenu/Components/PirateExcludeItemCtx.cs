using Godot;
using System;
using System.Text.Json;

public partial class PirateExcludeItemCtx : AbstractContextComponent
{
	public static event Action OnExclusionsChanged;
	public override string Id => "PirateExcludeItem";
	GameOffer currentOffer;
	[Export]
	ToggleIconAnim toggleIcon;

	public override void Update(ContextMenuHook hook)
	{
		bool hasPirateAccess = GameAccount.ActiveAccount.IsPirateAcessActive();
		SetDisabled(!hasPirateAccess);
		Set("visible", hasPirateAccess);
		currentOffer = hook?.newCosmeticSource.currentOffer;
		toggleIcon.SetState(hasPirateAccess && GameAccount.ActiveAccount.IsPirateIgnored(currentOffer));
	}

	public void ToggleBookmark()
	{
		GameAccount.ActiveAccount.TogglePirateIgnore(currentOffer);
		toggleIcon.Animate(GameAccount.ActiveAccount.IsPirateIgnored(currentOffer));
		OnExclusionsChanged?.Invoke();
	}
}
