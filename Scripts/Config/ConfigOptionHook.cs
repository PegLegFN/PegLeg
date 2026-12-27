using Godot;
using System.Text.Json.Nodes;

public partial class ConfigOptionHook : OptionButton
{
	[Export]
	string section;

	[Export]
	string key;

	[Export]
	bool serialiseId = true;

	[Export]
	string[] requiresFeatures;

	[Export]
	Control visibilityNode;

	bool valueIsChanging;
	int defaultIndex = -1;

	public override void _Ready()
	{
		visibilityNode ??= this;
		visibilityNode.Visible = Helpers.ValidateFeatures(requiresFeatures);
		if (!visibilityNode.Visible)
			return;

		defaultIndex = Selected;
		AppConfig.OnConfigChanged += OnConfigChanged;
		ItemSelected += _ => WriteToConfig();
		ReadFromConfig();
	}

	private void OnConfigChanged(string section, string key, JsonNode val)
	{
		if (this.section == section && this.key == key)
			ReadFromConfig();
	}

	void ReadFromConfig()
	{
		valueIsChanging = true;
		if (serialiseId)
			Selected = GetItemIndex(AppConfig.Get(section, key, GetItemId(defaultIndex)));
		else
			Selected = AppConfig.Get(section, key, defaultIndex);
		valueIsChanging = false;
	}

	void WriteToConfig()
	{
		if (valueIsChanging)
			return;
		if (serialiseId)
			AppConfig.Set(section, key, GetItemId(Selected));
		else
			AppConfig.Set(section, key, Selected);
	}
}
