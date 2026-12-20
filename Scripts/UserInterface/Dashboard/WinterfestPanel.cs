using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

public partial class WinterfestPanel : Control
{
	[Export]
	Control root;
	[Export]
	CurrencyHighlight keyCurrency;
	[Export]
	RefreshTimerHook timer;
	[Export]
	Gradient giftGradient;
	[Export]
	float giftColourRate = 0.172f;
	[Export]
	WinterfestGift[] gifts;
	public override void _Ready()
	{
		root ??= this;
		root.Visible = false;
		var month = DateTime.UtcNow.Month;
		if (month != 12 && month != 1)
			return;
		for (int i = 0; i < gifts.Length; i++)
		{
			gifts[i].Visible = false;
		}
		keyCurrency.Visible = false;
		timer.Visible = false;
		GameAccount.ActiveAccountChanged += UpdateAccount;
		UpdateAccount();
	}

	public override void _ExitTree()
	{
		GameAccount.ActiveAccountChanged -= UpdateAccount;
		athena?.OnProfileChanged -= OnAthenaUpdated;
	}

	GameProfile athena;
	private void UpdateAccount()
	{
		athena?.OnProfileChanged -= OnAthenaUpdated;
		athena = GameAccount.ActiveAccount.isOwned ? GameAccount.ActiveAccount.GetProfile(FnProfileTypes.CosmeticInventory) : null;
		athena?.OnProfileChanged += OnAthenaUpdated;
		OnAthenaUpdated();
	}

	GameItem graph;
	string keyTemplate;
	async void OnAthenaUpdated()
	{
		root.Visible = false;
		if (athena is null)
			return;
		var graph = athena.GetFirstItem("AthenaRewardGraph", i => i.templateId.Contains("winterfest"));
		if (this.graph != graph)
		{
			this.graph = graph;
			if (graph?.template is not { } graphTemplate)
				return;
			keyTemplate = graph.attributes["reward_keys"]?.AsArray().FirstOrDefault()?["static_key_template_id"]?.ToString();
			keyCurrency.SetCurrencyTemplate(GameItemTemplate.Get(keyTemplate));

			var nodeRewards = graphTemplate["Nodes"].Deserialize<Dictionary<string, string[]>>();
			var nodeRequirements = graphTemplate["Requirements"].Deserialize<Dictionary<string, JsonObject>>();
			var nodeIds = nodeRewards.Keys.ToArray();
			for (int i = 0; i < Mathf.Min(nodeIds.Length, gifts.Length); i++)
			{
				var reqs = nodeRequirements.GetValueOrDefault(nodeIds[i]);
				int claimReq = reqs?["NumNodeUnlocksRequired"]?.GetValue<int>() ?? 0;
				var rewards = nodeRewards[nodeIds[i]].Select(tid => new GameItem(GameItemTemplate.Get(tid), 1, templateId: tid)).ToArray();
				var sampledColour = giftGradient.Sample(i * giftColourRate % 1.0f);
				gifts[i].SetupGift(rewards, nodeIds[i], claimReq, sampledColour);
				gifts[i].Visible = true;
			}
			for (int i = nodeIds.Length; i < gifts.Length; i++)
			{
				gifts[i].Visible = false;
			}
		}
		if (graph is null)
			return;
		root.Visible = true;
		var hasKey = athena.GetFirstTemplateItem(keyTemplate) is not null;
		var claimedGifts = graph.attributes["reward_nodes_claimed"].Deserialize<HashSet<string>>() ?? [];
		for (int i = 0; i < gifts.Length; i++)
		{
			if (!gifts[i].Visible)
				continue;
			gifts[i].UpdateState(claimedGifts, hasKey);
		}
	}
}
