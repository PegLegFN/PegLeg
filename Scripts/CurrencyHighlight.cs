using Godot;

public partial class CurrencyHighlight : GameItemEntry
{
	public static CurrencyHighlight Instance { get; private set; }

	[Export]
	string fixedCurrencyType;
	[Export]
	string targetProfile = "campaign";
	[Export]
	bool disable;

	public override void _Ready()
	{
		base._Ready();
		if (disable)
			return;
		showZeroItemAmount = true;
		showSingleItemAmount = true;
		var defaultCurrency = "AccountResource:eventcurrency_scaling";
		if (string.IsNullOrWhiteSpace(fixedCurrencyType))
			Instance = this;
		else
			defaultCurrency = fixedCurrencyType;
		Visible = false;
		GameAccount.ActiveAccountChanged += OnAccountChanged;
		SetCurrencyTemplate(GameItemTemplate.Get(defaultCurrency));
	}

	public override void _ExitTree()
	{
		base._ExitTree();
		if (disable)
			return;
		GameAccount.ActiveAccountChanged -= OnAccountChanged;
	}

	void OnAccountChanged() => SetCurrencyTemplate(currentTemplate);

	GameItemTemplate currentTemplate;

	public async void SetCurrencyTemplate(GameItemTemplate currencyTemplate)
	{
		if (disable)
			return;
		currentTemplate = currencyTemplate;

		Visible = currencyTemplate is not null;
		if (!Visible)
		{
			ClearItem();
			return;
		}

		var profileItem = GameAccount.ActiveAccount.GetProfile(targetProfile).GetFirstTemplateItem(currencyTemplate.TemplateId);
		SetItem(profileItem ?? currencyTemplate.CreateInstance(0));
	}
}
