using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public static partial class PLSearch
{
	const string termExpression =
@"
(?>
 (?>
  (?<=\s|\A)+
  (?>[\s(]|\!\()*
 )
 (?:
  (?<Prefix>\!)?
  (?>
   (?<Union>(?<!\!)\|)|
   (?<TextQuery>
    (?<TQVar>[a-zA-Z_]+(?:\.(?:[a-zA-Z_]+|(?:\^?\d+)))*)=
    (?<TQVal>[\""'][\w:\-_.!?\/\\ ]*[\""'])
   )|
   (?<NumericQuery>
    (?<NQVar>[a-zA-Z_]+(?:\.(?:[a-zA-Z_]+|(?:\^?\d+)))*)=
    (?<NQVal>
       (?:\d+(?:\.\d+)?\.\.\d+(?:\.\d+)?)|
       (?:             \.\.\d+(?:\.\d+)?)|
       (?:                 \d+(?:\.\d+)?(?:\.\.)?)
    )
   )|
   (?<FullSearchQuery>[\""'][\w:\-_.!?\/\\ ]+[\""'])|
   (?<SearchQuery>[\w:\-_.!?\/\\]+)
  )
 )
 (?>[\s)]+|\Z)
)|
(?<Failure>[^\s\b]+)
";

	[GeneratedRegex(termExpression, RegexOptions.IgnorePatternWhitespace)]
	private static partial Regex SearchTermParserRegex();

	[GeneratedRegex(@"^(?:[^()]|(?<Push>\()|(?<Pop-Push>\)))*(?(Push)(?!))$", RegexOptions.IgnorePatternWhitespace)]
	private static partial Regex BracketRegex();

	public enum InstructionOperation
	{
		Push,
		Pop,
		Union,
		NumericQuery,
		TextQuery,
		FullSearchQuery,
		SearchQuery
	}

	// There's actually more arguments than amount of my brain cells (Hiro420)
	public record Instruction(int index, InstructionOperation operation, int endIndex = -1, bool inverted = false, string term = null, PathSegment[] path = null, StringCheck check = default, float? minValue = null, float? maxValue = null, int groupEnd = -1);

	public readonly record struct PathSegment(string Key, int Index, bool FromEnd)
	{
		public static PathSegment Parse(string key)
		{
			bool fromEnd = key.StartsWith('^');
			return new(key, int.TryParse(key.AsSpan(fromEnd ? 1 : 0), out int index) ? index : -1, fromEnd);
		}
	}

	public readonly record struct StringCheck(string Content, bool Starts, bool Ends)
	{
		public static StringCheck Parse(string check) => check.Length <= 2 ? default : new(check[1..^1], check.EndsWith('\''), check.StartsWith('\''));

		public bool Matches(string source)
		{
			if (source is null || Content is null)
				return false;
			if (Starts && Ends)
				return source.Contains(Content);
			if (Ends)
				return source.EndsWith(Content);
			if (Starts)
				return source.StartsWith(Content);
			return source == Content;
		}
	}

	public static JsonObject CreateSearchObject(string[] searchTags) => new() { ["searchTags"] = new JsonArray([.. searchTags]) };
	public static Instruction[] GenerateSearchInstructions(string fromText) =>
		GenerateSearchInstructions(fromText, out var _);
	public static Instruction[] GenerateSearchInstructions(string fromText, out string failureText)
	{
		List<Instruction> instructions = [];
		failureText = "";

		var match = BracketRegex().Match(fromText);
		if (!match.Success)
		{
			failureText = "Bracket Pattern Failure";
			return null;
		}
		var captures = match.Groups.Values.SelectMany(g => g.Captures);
		foreach (var capture in captures)
		{
			if (capture.Index == 0)
				continue;
			bool inverted = capture.Index > 1 && fromText[capture.Index - 2] == '!';
			instructions.Add(new(capture.Index - 1, InstructionOperation.Push, endIndex: capture.Index + capture.Length + 1));
			instructions.Add(new(capture.Index + capture.Length, InstructionOperation.Pop, inverted: inverted));
		}

		string partialFailText = null;
		EvaluateRegexMatches(fromText, match =>
		{
			var validGroups = match.Groups.Values.Where(g => g.Name != "0" && !string.IsNullOrEmpty(g.Value)).ToArray();
			if (validGroups.Length == 0)
				return;
			var firstGroup = validGroups[0];

			bool isInverted = false;
			if (firstGroup.Name == "Prefix")
			{
				if (firstGroup.Value == "!")
					isInverted = true;
				if (validGroups.Length < 2)
				{
					partialFailText += $"Parsing failure at line {firstGroup.Index}: \"{firstGroup.Value}\"\n";
					return;
				}
				firstGroup = validGroups[1];
			}


			//GD.Print($"Checking \"{match.Value}\" ({firstGroup.Name}:{firstGroup.Value})");
			int endIndex = firstGroup.Index + firstGroup.Length - 1;
			switch (firstGroup.Name)
			{
				case "TextQuery":
					if (instructions.Any(i => i.index == firstGroup.Index))
						return;
					var textPath = ParsePath(match.Groups["TQVar"].Value);
					var checks = StringCheck.Parse(match.Groups["TQVal"].Value);
					instructions.Add(new(firstGroup.Index, InstructionOperation.TextQuery, endIndex, isInverted, path: textPath, check: checks));
					return;
				case "NumericQuery":
					if (instructions.Any(i => i.index == firstGroup.Index))
						return;
					var valText = match.Groups["NQVal"].Value;
					float? minValue = null, maxValue = null;
					int separator = valText.IndexOf("..", StringComparison.Ordinal);
					if (separator < 0)
						minValue = maxValue = float.Parse(valText, CultureInfo.InvariantCulture);
					else
					{
						if (separator > 0)
							minValue = float.Parse(valText.AsSpan(0, separator), CultureInfo.InvariantCulture);
						if (separator + 2 < valText.Length)
							maxValue = float.Parse(valText.AsSpan(separator + 2), CultureInfo.InvariantCulture);
					}
					if (minValue > maxValue)
					{
						partialFailText ??= "";
						partialFailText += $"Parsing failure at line {firstGroup.Index}: \"{firstGroup.Value}\"\n";
						return;
					}
					instructions.Add(new(firstGroup.Index, InstructionOperation.NumericQuery, endIndex, isInverted, path: ParsePath(match.Groups["NQVar"].Value), minValue: minValue, maxValue: maxValue));
					return;
				case "FullSearchQuery":
					if (instructions.Any(i => i.index == firstGroup.Index))
						return;
					instructions.Add(new(firstGroup.Index, InstructionOperation.FullSearchQuery, endIndex, isInverted, check: StringCheck.Parse(firstGroup.Value.ToLower())));
					return;
				case "SearchQuery":
					if (instructions.Any(i => i.index == firstGroup.Index))
						return;
					instructions.Add(new(firstGroup.Index, InstructionOperation.SearchQuery, endIndex, isInverted, term: firstGroup.Value));
					return;
				case "Union":
					instructions.Add(new(firstGroup.Index, InstructionOperation.Union));
					return;
				case "Failure":
					partialFailText ??= "";
					partialFailText += $"Parsing failure at line {firstGroup.Index}: \"{firstGroup.Value}\"\n";
					return;
				default:
					return;
			}
		});

		if (partialFailText is not null)
		{
			failureText = partialFailText;
			return null;
		}
		Instruction[] result = [.. instructions.OrderBy(i => i.index)];
		Stack<int> groups = new();
		for (int i = 0; i < result.Length; i++)
		{
			if (result[i].operation == InstructionOperation.Push)
				groups.Push(i);
			else if (result[i].operation == InstructionOperation.Pop)
			{
				if (!groups.TryPop(out int start))
				{
					failureText = "Bracket Pattern Failure";
					return null;
				}
				result[start] = result[start] with { groupEnd = i };
			}
		}
		if (groups.Count > 0)
		{
			failureText = "Bracket Pattern Failure";
			return null;
		}
		return result;
	}

	public static bool EvaluateInstructions(Instruction[] instructions, string[] searchTags) =>
		EvaluateInstructions(instructions, new SearchTarget(tags: searchTags), out _, false);
	public static bool EvaluateInstructions(Instruction[] instructions, JsonObject target) =>
		EvaluateInstructions(instructions, new SearchTarget(data: target), out _, false);
	public static bool EvaluateInstructions(Instruction[] instructions, GameItem item) =>
		EvaluateInstructions(instructions, new SearchTarget(item: item), out _, false);
	public static bool EvaluateInstructions(Instruction[] instructions, GameItem item, out string output, bool useOutput = true) =>
		EvaluateInstructions(instructions, new SearchTarget(item: item), out output, useOutput);
	public static bool EvaluateInstructions(Instruction[] instructions, GameItem item, string[] tags, bool union = false) =>
		EvaluateInstructions(instructions, new SearchTarget(item: item, tags: tags, union: union), out _, false);
	public static bool EvaluateInstructions(Instruction[] instructions, JsonObject target, out string output, bool useOutput = true) =>
		EvaluateInstructions(instructions, new SearchTarget(data: target), out output, useOutput);

	readonly record struct SearchTarget(JsonObject data = null, GameItem item = null, string[] tags = null, bool union = false)
	{
		public string Uuid => item is null ? data?["uuid"]?.GetValue<string>() : item.uuid;
		public string TemplateId => item is null ? data?["templateId"]?.ToString() : item.templateId;
		public JsonObject Attributes => item is null ? data?["attributes"] as JsonObject : item.attributes;
		public JsonObject Custom => item is null ? data?["custom"] as JsonObject : item.customData;

		JsonArray ItemTags => tags is null || union ? (item is null ? data?["searchTags"] as JsonArray : item.GetSearchTags()) : null;

		public bool MatchesTags(Instruction instruction)
		{
			if (tags is not null)
				foreach (var tag in tags)
					if (MatchesTag(tag, instruction))
						return true;
			if (ItemTags is JsonArray array)
				foreach (var tag in array)
					if (MatchesTag(tag?.ToString(), instruction))
						return true;
			return false;
		}

		public JsonNode GetValue(PathSegment[] path)
		{
			if (path[0].Key == "searchTags" && tags is not null)
			{
				JsonArray combined = [.. tags];
				if (ItemTags is JsonArray array)
					foreach (var tag in array)
						combined.Add(tag?.DeepClone());
				return EvaluateJsonPath(combined, path.AsSpan(1));
			}
			if (item is null)
				return EvaluateJsonPath(data, path);
			if (path.Length > 1 && path[0].Key == "template" && path[1].Key == "searchTags")
				return null;
			JsonNode root = path[0].Key switch
			{
				"uuid" => JsonValue.Create(item.uuid),
				"templateId" => JsonValue.Create(item.templateId),
				"quantity" => JsonValue.Create(item.quantity),
				"attributes" => item.attributes,
				"custom" => item.customData,
				"template" => item.template?.rawData,
				"bundleItem" => item.zcpEquivelent?.template?.rawData,
				"searchTags" => ItemTags,
				_ => null
			};
			return EvaluateJsonPath(root, path.AsSpan(1));
		}
	}

	static bool EvaluateInstructions(Instruction[] instructions, SearchTarget target, out string output, bool useOutput)
	{
		output = "";
		if (instructions is null)
			return true;
		StringBuilder trace = useOutput ? new() : null;
		bool result = EvaluateGroup(instructions, target, 0, instructions.Length, trace, 0);
		if (trace is not null)
			output = trace.Append("final result: ").Append(result).ToString();
		return result;
	}

	static bool EvaluateGroup(Instruction[] instructions, SearchTarget target, int start, int end, StringBuilder trace, int depth)
	{
		bool overallResult = true, operationResult = true, union = false;
		for (int i = start; i < end; i++)
		{
			var instruction = instructions[i];
			if (instruction.operation == InstructionOperation.Union)
			{
				union = true;
				AppendTrace(trace, depth, " OR", !overallResult);
				continue;
			}
			if (!union)
				overallResult &= operationResult;
			if (!overallResult && trace is null)
				return false;

			bool skipped = !overallResult || (union && operationResult);
			bool currentResult = false;
			if (instruction.operation == InstructionOperation.Push)
			{
				AppendTrace(trace, depth, "(", skipped);
				if (!skipped)
				{
					bool groupResult = EvaluateGroup(instructions, target, i + 1, instruction.groupEnd, trace, depth + 1);
					bool inverted = instructions[instruction.groupEnd].inverted;
					currentResult = groupResult != inverted;
					if (trace is not null)
						AppendTrace(trace, depth, ")" + (inverted ? " NOT " : " ") + (groupResult ? "PASS" : "FAIL"), false);
				}
				else
					AppendTrace(trace, depth, ")", true);
				i = instruction.groupEnd;
			}
			else if (!skipped)
			{
				bool? result = EvaluateTerm(instruction, target);
				currentResult = result.HasValue && (result.Value != instruction.inverted);
				if (trace is not null)
					AppendTrace(trace, depth, (instruction.inverted ? "NOT " : "") + (result.HasValue ? (currentResult ? "PASS" : "FAIL") : instruction.operation == InstructionOperation.NumericQuery ? "N ERROR" : "T ERROR"), false);
			}
			else
				AppendTrace(trace, depth, "", true);

			if (!skipped)
				operationResult = union ? operationResult || currentResult : currentResult;
			union = false;
		}
		return overallResult && operationResult;
	}

	static bool? EvaluateTerm(Instruction instruction, SearchTarget target)
	{
		switch (instruction.operation)
		{
			case InstructionOperation.NumericQuery:
				if (ExtractJsonNumber(target.GetValue(instruction.path)) is not float number)
					return null;
				return (!instruction.minValue.HasValue || number >= instruction.minValue.Value) && (!instruction.maxValue.HasValue || number <= instruction.maxValue.Value);
			case InstructionOperation.TextQuery:
				var source = target.GetValue(instruction.path);
				if (source is null)
					return null;
				if (source is JsonArray array)
				{
					foreach (var value in array)
						if (value is JsonValue text && text.TryGetValue(out string str) && instruction.check.Matches(str))
							return true;
				}
				else if (source is JsonValue scalar)
				{
					if (scalar.TryGetValue(out bool flag))
						return flag;
					if (scalar.TryGetValue(out string str))
						return instruction.check.Matches(str);
				}
				return false;
			case InstructionOperation.FullSearchQuery:
				return target.MatchesTags(instruction);
			case InstructionOperation.SearchQuery:
				if (target.Uuid == instruction.term)
					return true;
				if (instruction.term == "NEW")
					return (target.Attributes is JsonObject attributes && !(attributes["item_seen"]?.GetValue<bool>() ?? false)) || (target.Custom?["newReward"]?.GetValue<bool>() ?? false);
				if (instruction.term == "REMINDER" && GameAccount.ActiveAccount.HasReminder(target.TemplateId))
					return true;
				return target.MatchesTags(instruction);
			default:
				return false;
		}
	}

	static bool MatchesTag(string tag, Instruction instruction)
	{
		if (tag is null)
			return false;
		if (tag.StartsWith("hidetag_", StringComparison.CurrentCultureIgnoreCase) && tag.Length > 8)
			tag = tag[8..];
		return instruction.operation == InstructionOperation.FullSearchQuery ? instruction.check.Matches(tag.ToLower()) : tag.Contains(instruction.term, StringComparison.CurrentCultureIgnoreCase);
	}

	static void AppendTrace(StringBuilder trace, int depth, string text, bool skipped)
	{
		if (trace is null)
			return;
		trace.Append(' ', Math.Max(0, depth) * 3).Append(text);
		if (skipped)
			trace.Append(" (Skipped)");
		trace.Append('\n');
	}

	static float? ExtractJsonNumber(JsonNode possibleVal)
	{
		if (possibleVal is not JsonValue numberValue)
			return null;
		if (numberValue.TryGetValue(out float floatValue))
			return floatValue;
		if (numberValue.TryGetValue(out int intValue))
			return intValue;
		if (numberValue.TryGetValue(out bool boolValue))
			return boolValue ? 1 : 0;
		return null;
	}

	static PathSegment[] ParsePath(string path) => [.. path.Split('.').Select(PathSegment.Parse)];

	static JsonNode EvaluateJsonPath(JsonNode parent, ReadOnlySpan<PathSegment> path)
	{
		foreach (var segment in path)
		{
			if (parent is JsonObject obj)
				parent = obj[segment.Key];
			else if (parent is JsonArray array && segment.Index >= 0)
			{
				int index = segment.FromEnd ? array.Count - segment.Index : segment.Index;
				parent = index >= 0 && index < array.Count ? array[index] : null;
			}
			else
				return null;
		}
		return parent;
	}

	static void EvaluateRegexMatches(string sourceText, Action<Match> doPerMatch)
	{
		var matches = SearchTermParserRegex().Matches(sourceText);
		foreach (var item in matches.Cast<Match>())
		{
			doPerMatch?.Invoke(item);
		}
	}
}
