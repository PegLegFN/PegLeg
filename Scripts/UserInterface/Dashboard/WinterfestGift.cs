using Godot;
using System;
using System.Collections.Generic;

public partial class WinterfestGift : Control
{
	[Export]
	GameItemEntry[] rewardEntries;
	[Export]
	Control tintRoot;
	[Export]
	Control giftLid;
	[Export]
	Control claimIcon;
	[Export]
	AudioStreamPlayer claimSound;
	[Export]
	Control lockIcon;
	[Export]
	Label lockLabel;
	[Export]
	BaseButton button;
	[Export]
	GpuParticles2D claimParticles;

	string giftId;
	int claimRequirement = 0;

	//run when account changes
	public void SetupGift(GameItem[] rewards, string giftId, int claimRequirement, Color color)
	{
		this.giftId = giftId;
		this.claimRequirement = claimRequirement;
		for (int i = 0; i < Mathf.Min(rewards.Length, rewardEntries.Length); i++)
		{
			rewardEntries[i].SetItem(rewards[i]);
			rewardEntries[i].Visible = true;
		}
		for (int i = rewards.Length; i < rewardEntries.Length; i++)
		{
			rewardEntries[i].Visible = false;
		}
		tintRoot.Modulate = color;
	}

	//run when athena profile of active account changes
	public void UpdateState(HashSet<string> claimedNodes, bool hasKey)
	{
		if (giftId is null)
			return;
		claimIcon.Visible = claimedNodes.Contains(giftId);

		lockIcon.Visible = claimedNodes.Count < claimRequirement;
		lockIcon.TooltipText = $"Claim {claimRequirement - claimedNodes.Count} more presents to unlock";
		lockLabel.Text = (claimRequirement - claimedNodes.Count).ToString();

		giftLid.Visible = !claimIcon.Visible;
		if (!claimIcon.Visible)
		{
			giftLid.OffsetTransformPosition = Vector2.Zero;
			giftLid.OffsetTransformRotation = 0;
			giftLid.Modulate = Colors.White;
		}

		button.Disabled = claimIcon.Visible || !hasKey || lockIcon.Visible;
	}

	public async void ClaimGift()
	{
		button.Disabled = true;

		var tween = CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);

		tween.TweenProperty(giftLid, "offset_transform_position", Vector2.Up * 15, 0.1f);
		tween.TweenProperty(giftLid, "offset_transform_rotation", Mathf.DegToRad(-5), 0.1f);
		tween.TweenProperty(giftLid, "modulate", Colors.Transparent, 0.1f).SetDelay(0.1f).SetEase(Tween.EaseType.In);
		claimSound.Play();
		Helpers.DeferTimer(() => claimParticles.Emitting = true, 0.05f);
		await Helpers.WaitForTimer(0.2f);

		var athena = GameAccount.ActiveAccount.GetProfile(FnProfileTypes.CosmeticInventory);
		var graph = athena.GetFirstItem("AthenaRewardGraph", i => i.templateId.Contains("winterfest"));

		await athena.PerformOperation("UnlockRewardNode", $$"""
		{
			"nodeId": "{{giftId}}",
			"rewardGraphId": "{{graph.uuid}}",
			"rewardCfg": ""
		}
		""");
	}
}
