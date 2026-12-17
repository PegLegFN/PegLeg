using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

static class FnProfileTypes
{
	public const string AccountItems = "campaign";
	public const string Backpack = "theater0";
	public const string Storage = "outpost0";
	public const string VentureBackpack = "theater2";
	public const string PeopleCollection = "collection_book_people0";
	public const string SchematicCollection = "collection_book_schematics0";
	public const string CosmeticInventory = "athena";
	public const string Common = "common_core";
}

public class GameProfile
{
	public GameProfile(GameAccount account, string profileId)
	{
		this.account = account;
		this.profileId = profileId;
	}

	public static GameProfile TryCreateCustomProfile(JsonObject fullProfileResponse, GameAccount forAccount)
	{
		//validate response data
		if (
			fullProfileResponse?["profileChanges"]?[0] is not JsonObject change ||
			change["changeType"]?.ToString() != "fullProfileUpdate" ||
			change["profile"]?["accountId"]?.ToString() is not string profileAccID ||
			change["profile"]?["stats"]?["attributes"] is not JsonObject ||
			change["profile"]?["items"] is not JsonObject
			)
			return null;

		if (forAccount?.accountId != profileAccID)
			forAccount = new(profileAccID);
		var profile = forAccount.GetProfile(fullProfileResponse["profileId"].ToString());
		profile.ApplyFullProfile(fullProfileResponse["profileChanges"][0]["profile"]);
		profile.rvn = 0;
		return profile;
	}

	public void InvalidateProfile()
	{
		rvn = -1;
		GameItem[] previousItems;
		lock (items)
		{
			previousItems = [.. items.Values];
			ClearItems();
		}
		foreach (var item in previousItems)
			item.DisconnectFromProfile();
		statAttributes = null;
	}

	int rvn = -1;
	public bool hasProfile => rvn >= 0;
	public GameAccount account { get; private set; }
	public string profileId { get; private set; }
	public JsonObject statAttributes { get; private set; }
	public DateTime profileLockExpiration { get; private set; }
	public bool IsLocked => profileLockExpiration >= DateTime.UtcNow;

	readonly Dictionary<string, GameItem> items = [];
	readonly Dictionary<string, List<GameItem>> groupedItems = new(StringComparer.OrdinalIgnoreCase);
	readonly Dictionary<string, List<GameItem>> templateItems = new(StringComparer.OrdinalIgnoreCase);
	readonly Dictionary<string, long> templateQuantities = new(StringComparer.Ordinal);

	public int ItemCount
	{
		get { lock (items) return items.Count; }
	}

	static string GetItemType(string templateId)
	{
		int separator = templateId.IndexOf(':');
		return separator < 0 ? templateId : templateId[..separator];
	}

	static void AddToIndex(Dictionary<string, List<GameItem>> index, string key, GameItem item)
	{
		if (!index.TryGetValue(key, out var list))
			index.Add(key, list = []);
		list.Add(item);
	}

	static void RemoveFromIndex(Dictionary<string, List<GameItem>> index, string key, GameItem item)
	{
		if (index.TryGetValue(key, out var list) && list.Remove(item) && list.Count == 0)
			index.Remove(key);
	}

	void ChangeQuantity(string templateId, long difference)
	{
		long quantity = templateQuantities.GetValueOrDefault(templateId) + difference;
		if (quantity == 0)
			templateQuantities.Remove(templateId);
		else
			templateQuantities[templateId] = quantity;
	}

	void AddItem(GameItem item)
	{
		if (items.TryGetValue(item.uuid, out var previous))
			RemoveItem(previous);
		items.Add(item.uuid, item);
		AddToIndex(groupedItems, GetItemType(item.templateId), item);
		AddToIndex(templateItems, item.templateId, item);
		ChangeQuantity(item.templateId, item.quantity);
	}

	void RemoveItem(GameItem item)
	{
		items.Remove(item.uuid);
		RemoveFromIndex(groupedItems, GetItemType(item.templateId), item);
		RemoveFromIndex(templateItems, item.templateId, item);
		ChangeQuantity(item.templateId, -(long)item.quantity);
	}

	void ClearItems()
	{
		items.Clear();
		groupedItems.Clear();
		templateItems.Clear();
		templateQuantities.Clear();
	}

	internal void UpdateItemIndex(GameItem item, string oldTemplateId, int oldQuantity, string oldUuid)
	{
		lock (items)
		{
			if (oldUuid is null || !items.TryGetValue(oldUuid, out var existing) || existing != item)
				return;
			if (oldUuid != item.uuid)
			{
				if (items.TryGetValue(item.uuid, out var previous) && previous != item)
					RemoveItem(previous);
				items.Remove(oldUuid);
				items.Add(item.uuid, item);
			}
			if (oldTemplateId == item.templateId)
			{
				ChangeQuantity(item.templateId, (long)item.quantity - oldQuantity);
				return;
			}
			string oldType = GetItemType(oldTemplateId), newType = GetItemType(item.templateId);
			if (!oldType.Equals(newType, StringComparison.OrdinalIgnoreCase))
			{
				RemoveFromIndex(groupedItems, oldType, item);
				AddToIndex(groupedItems, newType, item);
			}
			if (!oldTemplateId.Equals(item.templateId, StringComparison.OrdinalIgnoreCase))
			{
				RemoveFromIndex(templateItems, oldTemplateId, item);
				AddToIndex(templateItems, item.templateId, item);
			}
			ChangeQuantity(oldTemplateId, -(long)oldQuantity);
			ChangeQuantity(item.templateId, item.quantity);
		}
	}

	public event Action OnProfileChanged;
	public event Action OnStatsChanged;
	public event Action<string> OnStatChanged;
	public event Action<GameItem> OnItemAdded;
	public event Action<GameItem> OnItemUpdated;
	public event Action<GameItem> OnItemRemoved;
	public event Action<string, GameItem> OnItemReassociated;

	IEnumerable<GameItem> GetItemSubset(string type)
	{
		if (type is null)
			return items.Values;
		if (groupedItems.TryGetValue(type, out var subset))
			return subset;
		return [];
	}

	public GameItem GetItem(string uuid)
	{
		lock (items)
			return uuid is not null && items.TryGetValue(uuid, out GameItem value) ? value : null;
	}
	public GameItem[] GetItems(Predicate<GameItem> predicate) => GetItems(null, predicate);
	public GameItem[] GetItems(string type = null, Predicate<GameItem> predicate = null)
	{
		GameItem[] snapshot;
		lock (items)
			snapshot = [.. GetItemSubset(type)];
		return predicate is null ? snapshot : Array.FindAll(snapshot, predicate);
	}

	public int SumTemplateItems(string templateId = null, Predicate<GameItem> predicate = null)
	{
		if (templateId is null)
			return 0;
		if (predicate is not null)
			return GetTemplateItems(templateId, predicate).Sum(item => item.quantity);
		lock (items)
			return checked((int)templateQuantities.GetValueOrDefault(templateId));
	}
	public GameItem[] GetTemplateItems(string templateId = null, Predicate<GameItem> predicate = null)
	{
		GameItem[] snapshot;
		lock (items)
		{
			if (templateId is null || !templateItems.TryGetValue(templateId, out var subset))
				return [];
			snapshot = [.. subset.Where(item => item.templateId == templateId)];
		}
		return predicate is null ? snapshot : Array.FindAll(snapshot, predicate);
	}

	public GameItem GetFirstItem(Predicate<GameItem> predicate) => GetFirstItem(null, predicate);
	public GameItem GetFirstItem(string type = null, Predicate<GameItem> predicate = null)
	{
		if (predicate is not null)
			return Array.Find(GetItems(type), predicate);
		lock (items)
			return GetItemSubset(type).FirstOrDefault();
	}
	public GameItem GetFirstTemplateItem(string templateId, Predicate<GameItem> predicate = null)
	{
		GameItem[] snapshot;
		lock (items)
		{
			if (templateId is null || !templateItems.TryGetValue(templateId, out var subset))
				return null;
			if (predicate is null)
				return subset.FirstOrDefault();
			snapshot = [.. subset];
		}
		return Array.Find(snapshot, predicate);
	}

	public void SendItemUpdate(GameItem item)
	{
		if (item?.profile == this)
		{
			OnItemUpdated?.Invoke(item);
			item.NotifyChanged();
		}
	}

	SemaphoreSlim profileQuerySemaphore = new(1);

	public async Task<GameProfile> Query(bool ignoreCache = false, bool ignoreRevision = false, bool silent = false) =>
		(await TryQuery(ignoreCache, ignoreRevision, silent)) ? this : null;
	public async Task<bool> TryQuery(bool ignoreCache = false, bool ignoreRevision = false, bool silent = false)
	{
		ignoreCache |= ignoreRevision;
		if (account is null)
			return false;

		using var _ = await profileQuerySemaphore.AwaitToken();
		//GD.Print($"permitting query of {profileId} of {account.DisplayName}");
		if (hasProfile && !ignoreCache)
			return true;
		if (ignoreRevision)
			rvn = -1;
		var res = await PerformOperationUnsafe("QueryProfile", silent: silent);
		return res is not null;
	}

	//previously used after manually entering the profileOperationSemaphore (and validating account existance), such as in GameAccount.QueryAllProfiles(). Not needed now that queries use a separate semaphore
	//public async Task<GameProfile> QueryUnsafe(bool forceFetch = false)
	//{
	//	if (!hasProfile || forceFetch)
	//		await PerformOperationUnsafe("QueryProfile");
	//	return this;
	//}

	public async Task<JsonArray> PerformOperation(string operation, JsonNode content, bool silent = false) =>
		await PerformOperation(operation, content.ToString(), silent: silent);

	public async Task<JsonArray> PerformOperation(string operation, string content = "{}", bool silent = false)
	{
		if (account is null)
			return null;
		using var _ = await account.profileOperationSemaphore.AwaitToken();
		//GD.Print($"permitting operation {operation} on {profileId} of {account.DisplayName}");
		return await PerformOperationUnsafe(operation, content, silent:silent);
	}

	public void MarkItemsSeen(GameItem[] items)
	{
		var filteredItems = items.Where(i => i.profile == this && i.template is not null).ToArray();
		if (
			filteredItems.Length == 0 ||
			!(
				profileId == FnProfileTypes.AccountItems ||
				profileId == FnProfileTypes.Common ||
				profileId == FnProfileTypes.CosmeticInventory
			)
		)
			return;
		for (int i = 0; i < filteredItems.Length; i++)
		{
			filteredItems[i].SetSeenLocal(true);
		}
		string content = @$"{{""itemIds"": [""{string.Join(@""", """, filteredItems.Select(i => i.uuid))}""]}}";
		PerformOperation("MarkItemSeen", content).StartTask();
	}

	#region TempHeroLoadoutCopy

	public async Task CopyLoadoutToItem(GameItem sourceLoadout, string destinationLoadoutId)
	{

		if (account is null)
			return;
		//this may not work with low level accounts. todo: validate slots are unlocked before copying
		var targetLoadout = GetItem(destinationLoadoutId);
		await Task.WhenAll(
			CopyHero(sourceLoadout, targetLoadout, "commanderslot"),
			CopyTeamPerk(sourceLoadout, targetLoadout),
			CopyHero(sourceLoadout, targetLoadout, "followerslot1"),
			CopyHero(sourceLoadout, targetLoadout, "followerslot2"),
			CopyHero(sourceLoadout, targetLoadout, "followerslot3"),
			CopyHero(sourceLoadout, targetLoadout, "followerslot4"),
			CopyHero(sourceLoadout, targetLoadout, "followerslot5"),
			CopyGadget(sourceLoadout, targetLoadout, 0),
			CopyGadget(sourceLoadout, targetLoadout, 1),
			CopyDefender(sourceLoadout, targetLoadout, "defenderslot1"),
			CopyDefender(sourceLoadout, targetLoadout, "defenderslot2"),
			CopyDefender(sourceLoadout, targetLoadout, "defenderslot3")
		);
	}

	private async Task CopyHero(GameItem sourceLoadout, GameItem destLoadout, string slotName)
	{
		string hid = sourceLoadout.attributes["crew_members"][slotName]?.ToString();
		if (hid == destLoadout.attributes["crew_members"][slotName]?.ToString())
			return;
		await PerformOperation("AssignHeroToLoadout", $$"""
        {
            "heroId": "{{hid}}",
            "loadoutId": "{{destLoadout.uuid}}",
            "slotName": "{{slotName}}"
        }
        """);
	}

	private async Task CopyTeamPerk(GameItem sourceLoadout, GameItem destLoadout)
	{
		string tpid = sourceLoadout.attributes["team_perk"]?.ToString();
		if (tpid == destLoadout.attributes["team_perk"]?.ToString())
			return;
		await PerformOperation("AssignTeamPerkToLoadout", $$"""
        {
            "teamPerkId": "{{tpid}}",
            "loadoutId": "{{destLoadout.uuid}}"
        }
        """);
	}

	private async Task CopyGadget(GameItem sourceLoadout, GameItem destLoadout, int slotIdx)
	{
		string gadgetId = "";
		if (sourceLoadout.attributes["gadgets"] is JsonArray gadgetsArray && gadgetsArray.Count > slotIdx)
			gadgetId = gadgetsArray[slotIdx]?["gadget"]?.ToString();
		if (destLoadout.attributes["gadgets"] is JsonArray destArray && destArray.Count > slotIdx)
		{
			if (destArray[slotIdx]?["gadget"]?.ToString() == gadgetId)
				return;
		}
		await PerformOperation("AssignGadgetToLoadout", $$"""
        {
            "gadgetId": "{{gadgetId}}",
            "loadoutId": "{{destLoadout.uuid}}",
            "slotIndex": {{slotIdx}}
        }
        """);
	}

	private async Task CopyDefender(GameItem sourceLoadout, GameItem destLoadout, string slotName)
	{
		string did = sourceLoadout.attributes["crew_members"][slotName]?.ToString();
		if (did == destLoadout.attributes["crew_members"][slotName]?.ToString())
			return;
		await PerformOperation("AssignDefenderToLoadout", $$"""
        {
            "defenderId": "{{did}}",
            "loadoutId": "{{destLoadout.uuid}}",
            "slotName": "{{slotName}}"
        }
        """);
	}
	#endregion


	DateTime lastProfileOperationTime = DateTime.MinValue;
	DateTime lastClientQuestLoginTime = DateTime.MinValue;
	public JsonObject lastOp { get; private set; }
	internal async Task<JsonArray> PerformOperationUnsafe(string operation, string content = "{}", bool silent = false)
	{
		try
		{
			if (!account.isOwned)
			{
				if (operation == "QueryProfile")
					operation = "QueryPublicProfile";

				if (operation != "QueryPublicProfile")
				{
					GD.Print($"cannot perform \"{operation}\" on unowned profile");
					return null;
				}

				if (profileId != FnProfileTypes.AccountItems && profileId != FnProfileTypes.Common)
				{
					GD.Print($"cannot access unowned profile of type \"{profileId}\"");
					return null;
				}
			}

			var actingAccount = account.isOwned ? account : GameAccount.ActiveAccount;
			if (!actingAccount.isOwned)
				return null;
			//if (!await actingAccount.Authenticate())
			//    return null;

			if (operation == "MarkItemSeen")
			{
				var targetItemIDs = JsonNode.Parse(content)["itemIds"].AsArray().Select(n => n.ToString());
				var targetItems = targetItemIDs.Select(GetItem).Where(x => x != null);
				bool hasUnseen = false;
				foreach (var item in targetItems)
				{
					if (item.attributes["item_seen"] is null)
					{
						item.SetSeenLocal();
						OnItemUpdated?.Invoke(item);
						hasUnseen = true;
					}
				}
				if (!hasUnseen)
					return null;
			}
			if (operation == "ClientQuestLogin" && (DateTime.UtcNow - lastClientQuestLoginTime).TotalSeconds < 10)
				return [];
			if (operation == "QueryProfile" && (DateTime.UtcNow - lastProfileOperationTime).TotalSeconds < 1)
				return [];

			var opResponse = await FnWebAddresses.FortGame
				.MakeRequest(
					"fortnite/api/game/v2/profile/" +
					$"{account.accountId}/{(account.isOwned ? "client" : "public")}/" +
					$"{operation}/?profileId={profileId}&rvn={rvn}",
					HttpMethod.Post
				)
				.SetJsonContent(content)
				.SetAccount(actingAccount)
				.Send();

			if (operation == "ClientQuestLogin")
				lastClientQuestLoginTime = DateTime.UtcNow;
			lastProfileOperationTime = DateTime.UtcNow;

			(var didError, var errorJson) = await opResponse.CheckForErrorJson(showErrorPopup: !silent);
			if (didError)
			{
				lastOp = errorJson is JsonObject obj ? obj : [];
				return null;
			}

			JsonObject result = null;
			try
			{
				result = await opResponse.ReadJson<JsonObject>();
			}
			catch { }
			lastOp = result;

			var changes = result["profileChanges"]?.AsArray();

			bool fullUpdate = false;
			if (changes is null)
			{
				GD.Print($"unknown profile op result: {result}");
				return null;
			}
			if (changes.Count == 0) { }
			else if (changes[0]["changeType"].ToString() == "fullProfileUpdate")
			{
				//GD.Print("FULLUPDATE: " + profileId);
				fullUpdate = true;
				ApplyFullProfile(result["profileChanges"][0]["profile"]);
				//var resultItems = result["profileChanges"][0]["profile"]["items"].AsObject();
				//var resultStats = result["profileChanges"][0]["profile"]["stats"]["attributes"].AsObject();
				//profileLockExpiration = result["profileChanges"][0]["profile"]["profileLockExpiration"]?.Deserialize<DateTime>() ?? DateTime.MinValue;
				//if (hasProfile)
				//	ApplyProfileChanges(GenerateChanges(resultItems, resultStats));
				//else
				//{
				//	items = resultItems.Select(kvp => new GameItem(this, kvp.Key, kvp.Value.AsObject())).ToDictionary(item => item.uuid);
				//	groupedItems = new(
				//		items.GroupBy(kvp => kvp.Value.templateId.Split(":")[0].ToLower())
				//		.Select(grouping => KeyValuePair.Create(grouping.Key, grouping.Select(kvp => kvp.Value).ToList())),
				//		StringComparer.OrdinalIgnoreCase
				//	);
				//	statAttributes = resultStats;
				//}
			}
			else
			{
				if (operation == "UpgradeItemBulk" || operation == "UpgradeItemRarity")
				{
					string targetId = JsonNode.Parse(content)["targetItemId"].ToString();
					JsonNode additionChange = changes.FirstOrDefault(n => n["changeType"].ToString() == "itemAdded" && !n["item"]["templateId"].ToString().StartsWith("AccountResource:"));
					JsonNode removalChange = changes.FirstOrDefault(n => n["changeType"].ToString() == "itemRemoved" && n["itemId"].ToString() == targetId);

					if (additionChange is not null && removalChange is not null)
					{
						var additionIndex = changes.IndexOf(additionChange);
						var removingId = removalChange["itemId"].ToString();
						List<JsonNode> irrelevantChanges = [];
						for (int i = 0; i < changes.Count; i++)
						{
							if (changes[i]["itemId"].ToString() == removingId)
								irrelevantChanges.Add(changes[i]);
						}
						if (!irrelevantChanges.Contains(removalChange))
							irrelevantChanges.Add(removalChange);
						foreach (var change in irrelevantChanges)
						{
							changes.Remove(change);
						}
						additionChange["newItemId"] = additionChange["itemId"].ToString();
						additionChange["itemId"] = removingId;
						additionChange["changeType"] = "itemUpgraded";
					}
				}
				else if (operation == "")
				{

				}
				ApplyProfileChanges(changes);
			}
			rvn = result["profileRevision"].GetValue<int>();

			if (result.ContainsKey("multiUpdate"))
			{
				if (printChanges)
					GD.Print("multiupdate");
				foreach (var profileUpdate in result["multiUpdate"].AsArray())
				{
					string profileId = profileUpdate["profileId"].ToString();
					if (printChanges)
						GD.Print("multiupdating: " + profileId);
					if (account.HasProfile(profileId))
					{
						if (printChanges)
							GD.Print("has profile");
						var profile = account.GetProfile(profileId);
						profile.ApplyProfileChanges(profileUpdate["profileChanges"].AsArray());
						profile.rvn = profileUpdate["profileRevision"].GetValue<int>();
					}
				}
			}

			string fullText = fullUpdate ? " (Full Update)" : "";
			if (silenceOperationLog)
			{
				if (actingAccount != account)
					GD.Print($"operation complete ({operation} in {profileId} of {account.DisplayName} as {actingAccount.DisplayName}){fullText}");
				else
					GD.Print($"operation complete ({operation} in {profileId} as {account.DisplayName}){fullText}");
			}

			if (result.ContainsKey("notifications"))
			{
				var notifs = result["notifications"].AsArray();
				var toRemove = notifs.Where(n => n["type"].ToString() == "redeemStwTokensNotification").ToArray();
				foreach (var notif in toRemove)
				{
					notifs.Remove(notif);
				}
				var loggableNotifs = notifs.Where(n => !DontLogTheseNotifTypes.Contains(n["type"]?.ToString()));
				if (loggableNotifs.Any() && AppConfig.Get("advanced", "logNotifs", false))
					GD.Print("Notifications: " + loggableNotifs.JoinString().FixNewlines());
				return notifs;
			}
			return [];
		}
		catch(Exception e)
		{
			GD.PushWarning($"Exception in Profile Operation: {e}");
			throw;
		}
		finally
		{
			printChanges = false;
			silenceOperationLog = false;
		}
	}

	static readonly HashSet<string> DontLogTheseNotifTypes = 
	[
		"cardPackResult",
		"catalogPurchase",
		"collectionBookResearchedItem",
		"collectionBookUnslotItem",
		"dailyQuestReroll",
		"missionAlertComplete",
		"phoenixLevelUp",
		"questClaim",
		"redeemStwTokens",
		"slotItemResult",
		"upgradeItemRarityNotification",
		"CatalogPurchase"
	];

	void ApplyFullProfile(JsonNode profile)
	{
		var resultItems = profile["items"].AsObject();
		var resultStats = profile["stats"]["attributes"].AsObject();
		profileLockExpiration = profile["profileLockExpiration"]?.Deserialize<DateTime>() ?? DateTime.MinValue;
		if (hasProfile)
		{
			JsonArray changes;
			lock (items)
				changes = GenerateChanges(resultItems, resultStats);
			ApplyProfileChanges(changes);
		}
		else
		{
			lock (items)
			{
				ClearItems();
				foreach (var item in resultItems)
					AddItem(new GameItem(this, item.Key, item.Value.AsObject()));
			}
			statAttributes = resultStats;
		}
	}

	JsonArray GenerateChanges(JsonObject newItems, JsonObject newStats = null)
	{
		var oldKeys = items.Keys.ToArray();
		var newKeys = newItems.Select(x => x.Key).ToArray();

		var addedKeys = newKeys.Except(oldKeys);
		var removedKeys = oldKeys.Except(newKeys);
		var possiblyChangedKeys = oldKeys.Intersect(newKeys);

		JsonArray profileChanges = [];

		foreach (var itemKey in removedKeys)
		{
			profileChanges.Add(new JsonObject()
			{
				["changeType"] = "itemRemoved",
				["itemId"] = itemKey
			});
		}
		foreach (var itemKey in possiblyChangedKeys)
		{
			if (items[itemKey].templateId != newItems[itemKey]["templateId"]?.ToString())
			{
				profileChanges.Add(new JsonObject()
				{
					["changeType"] = "itemFullyChanged",
					["itemId"] = itemKey,
					["item"] = newItems[itemKey].SafeDeepClone()
				});
				continue;
			}
			if (items[itemKey].quantity != (int)newItems[itemKey]["quantity"])
			{
				profileChanges.Add(new JsonObject()
				{
					["changeType"] = "itemQuantityChanged",
					["itemId"] = itemKey,
					["quantity"] = (int)newItems[itemKey]["quantity"]
				});
			}

			var oldAttributes = items[itemKey].attributes ?? [];
			var newAttributes = newItems[itemKey]["attributes"]?.AsObject() ?? [];

			foreach (var attribute in newAttributes)
			{
				if (!oldAttributes.TryGetPropertyValue(attribute.Key, out var oldValue) || !JsonNode.DeepEquals(oldValue, attribute.Value))
				{
					profileChanges.Add(new JsonObject()
					{
						["changeType"] = "itemAttrChanged",
						["itemId"] = itemKey,
						["attributeName"] = attribute.Key,
						["attributeValue"] = attribute.Value.SafeDeepClone()
					});
				}
			}
			foreach (var attributeKey in oldAttributes.Select(a => a.Key).Where(key => !newAttributes.ContainsKey(key)))
			{
				profileChanges.Add(new JsonObject()
				{
					["changeType"] = "itemAttrChanged",
					["itemId"] = itemKey,
					["attributeName"] = attributeKey,
					["attributeValue"] = null
				});
			}

			//if (!JsonNode.DeepEquals(newItems[itemKey], from))
			//{
			//    //GD.Print($"FROM ({from}) >>> ({to})");
			//    profileChanges.Add(new JsonObject()
			//    {
			//        ["changeType"] = "itemFullyChanged",
			//        ["itemId"] = itemKey,
			//        ["item"] = newItems[itemKey].SafeDeepClone()
			//    });
			//}
		}
		foreach (var itemKey in addedKeys)
		{
			profileChanges.Add(new JsonObject()
			{
				["changeType"] = "itemAdded",
				["itemId"] = itemKey,
				["item"] = newItems[itemKey].SafeDeepClone()
			});
		}
		foreach (var statKVP in newStats)
		{
			if (statAttributes.TryGetPropertyValue(statKVP.Key, out var statVal) && statKVP.Value.ToString() == statVal.ToString())
				continue;
			profileChanges.Add(new JsonObject()
			{
				["changeType"] = "statModified",
				["name"] = statKVP.Key,
				["value"] = statKVP.Value.SafeDeepClone()
			});
		}

		return profileChanges;
	}

	public static bool silenceOperationLog = false;
	public static bool printChanges = false;

	public void ApplyProfileChanges(JsonArray profileChanges)
	{
		List<GameItem> itemsToNotify = [];
		HashSet<GameItem> itemsToIgnore = [];
		Dictionary<string, GameItem> reassociations = [];
		if (printChanges)
			GD.Print($"Applying {profileChanges.Count} changes");
		foreach (var change in profileChanges)
		{
			string changeType = change["changeType"].ToString();
			string uuid = change["itemId"]?.ToString();
			if (uuid is null && changeType != "statModified")
			{
				GD.PushWarning("skipping null profile item change");
				continue;
			}
			//if (printChanges)
			//    GD.Print($"Applying \"{changeType}\"");
			//ProfileItemId profileItemId = new(profileId, uuid);

			GameItem targetItem = null;
			bool disconnect = false;
			try
			{
				switch (changeType)
				{
					case "itemAdded":
						targetItem = new(this, uuid, change["item"].AsObject());
						lock (items)
							AddItem(targetItem);
						if (printChanges)
							GD.Print($"ADDED: {targetItem}".FixNewlines());
						OnItemAdded?.Invoke(targetItem);
						break;
					case "itemRemoved":
						targetItem = GetItem(uuid);
						if (targetItem is null)
							continue;
						if (printChanges)
							GD.Print($"REMOVING: {targetItem}".FixNewlines());
						targetItem.NotifyRemoving();
						lock (items)
							RemoveItem(targetItem);
						itemsToIgnore.Add(targetItem);
						disconnect = true;
						OnItemRemoved?.Invoke(targetItem);
						break;
					case "statModified":
						var statName = change["name"].ToString();
						var statVal = change["value"].SafeDeepClone();
						JsonNode oldStatVal = null;
						var hadStatBefore = statAttributes?.TryGetPropertyValue(statName, out oldStatVal) ?? false;
						var hasStatNow = statVal is not null;

						string statValText = "[Removed]";
						if (hasStatNow)
						{
							statAttributes ??= [];
							statAttributes[statName] = statVal;
							statValText = statVal.ToString();
							if (statValText.Length > 500)
								statValText = "[500+ chars]";
						}
						else
							statAttributes.Remove(statName);


						string oldStatValText = "";
						if (hadStatBefore)
						{
							oldStatValText = oldStatVal.ToString();
							if (oldStatValText.Length > 500)
								oldStatValText = "[500+]";
							oldStatValText += "\n=>\n";
						}

						if (printChanges)
							GD.Print($"STAT CHANGED: {statName}: {oldStatValText}{statValText}".FixNewlines());
						OnStatChanged?.Invoke(statName);
						OnStatsChanged?.Invoke();

						break;
					case "itemQuantityChanged":
						targetItem = items[uuid];
						var oldQuantity = targetItem.quantity;
						lock (items)
							targetItem.SetLocalQuantity(change["quantity"].GetValue<int>());
						if (printChanges)
							GD.Print($"QUANT CHANGED: {uuid} ({oldQuantity} => {targetItem.quantity})");
						itemsToNotify.Add(targetItem);
						break;
					case "itemAttrChanged":
						targetItem = items[uuid];
						var oldValue = targetItem.attributes[change["attributeName"].ToString()]?.ToString();
						if (change["attributeValue"] is null)
						{
							targetItem.attributes.Remove(change["attributeName"].ToString());
							if (printChanges)
								GD.Print($"ATTR REMOVED: {uuid}[{change["attributeName"]}] \n{oldValue}\n".FixNewlines());
						}
						else
						{
							targetItem.attributes[change["attributeName"].ToString()] = change["attributeValue"].SafeDeepClone();
							if (printChanges)
								GD.Print($"ATTR CHANGED: {uuid}[{change["attributeName"]}] \n{oldValue}\n=>\n{change["attributeValue"]}".FixNewlines());
						}
						itemsToNotify.Add(targetItem);
						break;
					case "itemUpgraded":
						//reassociates an item that was removed and readded as part of an upgrade
						targetItem = items[uuid];
						lock (items)
							targetItem.Reassociate(change["newItemId"]?.ToString() ?? uuid, change["item"].AsObject());
						if (printChanges)
							GD.Print($"UPGRADED: {uuid} => {targetItem.uuid}");
						itemsToNotify.Add(targetItem);
						reassociations.Add(uuid, targetItem);
						break;
					case "itemFullyChanged":
						//autogenerated item changes
						targetItem = items[uuid];
						lock (items)
							targetItem.SetItemOrRewardData(change["item"].AsObject());
						if (printChanges)
							GD.Print($"ITEM FULL CHANGED: {targetItem}".FixNewlines());
						itemsToNotify.Add(targetItem);
						break;
				}
			}
			catch(Exception e)
			{
				GD.PushWarning($"Exception in profile change ({account?.accountId},{profileId},{changeType})\n{e}".FixNewlines());
			}
			if (disconnect)
				targetItem?.DisconnectFromProfile();
		}

		heroesInLoadouts = null;

		itemsToNotify.RemoveAll(itemsToIgnore.Contains);
		foreach (var item in itemsToNotify)
		{
			if (printChanges)
				GD.Print($"Notifying : {item.uuid}");
			item.NotifyChanged();
			OnItemUpdated?.Invoke(item);
		}
		foreach (var kvp in reassociations)
		{
			if (printChanges)
				GD.Print($"Reassociating : {kvp.Key} => {kvp.Value.uuid}");
			OnItemReassociated?.Invoke(kvp.Key, kvp.Value);
		}
		if (profileChanges.Count > 0)
			OnProfileChanged?.Invoke();

		if (profileId == FnProfileTypes.AccountItems)
		{
			account.GetRatingData(true);
			account.GetVentureRatingData(true);
			account.GetItemLevelCap(true);
		}
		else if (profileId == FnProfileTypes.Backpack)
		{
			account.GetRatingData(true);
		}
		else if (profileId == FnProfileTypes.VentureBackpack)
		{
			account.GetVentureRatingData(true);
		}
	}

	HashSet<GameItem> heroesInLoadouts;
	public HashSet<GameItem> HeroesInLoadouts => heroesInLoadouts ??=
	[.. GetItems("CampaignHeroLoadout")
		.SelectMany(loadout =>
			loadout.attributes["crew_members"]
			.AsObject()
			.Select(kvp => GetItem(kvp.Value.ToString()))
		)
		.Distinct()
	];
}

