using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

public static partial class Helpers
{
	//TODO: replace instances with explicit calls to GDHelpers
	[Obsolete("Moved to GDHelpers")]
	public static string GlobalisePath(string godotPath) => GDHelpers.GlobalisePath(godotPath);
	[Obsolete("Moved to GDHelpers")]
	public static async Task WaitForFrame() => await GDHelpers.WaitForFrame();
	[Obsolete("Moved to GDHelpers")]
	public static async Task WaitForFrames(int count) => await GDHelpers.WaitForFrames(count);
	[Obsolete("Moved to GDHelpers")]
	public static async Task WaitForTimer(double time, Action<double> timeLeft = null) => await GDHelpers.WaitForTimer(time, timeLeft);
	[Obsolete("Moved to GDHelpers")]
	public static async void Defer(Action action, int frames = 1, CancellationToken ct = default) => GDHelpers.Defer(action, frames, ct);
	[Obsolete("Moved to GDHelpers")]
	public static async void DeferTimer(Action action, float time, CancellationToken ct = default) => GDHelpers.DeferTimer(action, time, ct);

	// config helper

	public static bool ValidateFeatures(string[] requiredFeatures)
	{
		if ((requiredFeatures?.Length ?? 0) == 0)
			return true;
		if (requiredFeatures.Contains("litemode") && !AppConfig.Get("core", "litemode", false))
			return false;
		if (requiredFeatures.Contains("account") && AppConfig.Get("core", "litemode", false))
			return false;
		requiredFeatures = [.. requiredFeatures.Except(["litemode", "account"])];
		if (requiredFeatures.Any(f => !OS.HasFeature(f)))
			return false;
		return true;
	}

	//string helpers

	public static int ConvertRarityString(this string rarity) => rarity switch
	{
		"Common" => 1,
		"Uncommon" => 2,
		"Rare" => 3,
		"Epic" => 4,
		"Legendary" => 5,
		"Mythic" => 6,
		_ => 2
	};
	public static string JoinString(this IEnumerable<object> objects, string separator = ", ") => string.Join(separator, objects);

	public static string FixNewlines(this string toPrint) => toPrint.Replace("\r\n", "\n");

	//number helpers

	static char[] compactNumberMilestones = "KMBT".ToCharArray();
	public static string Compactify(this int number)
	{
		if (number == int.MaxValue)
			return "Max";
		return ((long)number).Compactify();
	}
	public static string Compactify(this long number)
	{
		if (number == long.MaxValue)
			return "Max";
		int milestoneLevel = 0;
		long solidNumber = number;
		int decimalNumber = 0;
		for (int i = 0; i < compactNumberMilestones.Length + 1; i++)
		{
			if (solidNumber > 999)
			{
				decimalNumber = (int)solidNumber % 1000;
				solidNumber = (long)Math.Floor(solidNumber * 0.001);
			}
			else
			{
				milestoneLevel = i;
				break;
			}
		}

		int solidFigures = solidNumber.ToString().Length; //2=>2 1=>1

		bool decimalExists = decimalNumber > 0 && solidFigures < 3;
		string decimalString = decimalNumber.ToString();
		if (decimalExists)
		{
			while (decimalString.Length < 3)
			{
				decimalString = "0" + decimalString;
			}
			decimalString = decimalString[..(solidFigures == 2 ? 1 : 2)];
		}

		string combinedNumber = solidNumber + (decimalExists ? ("." + decimalString) : "");
		return combinedNumber + (milestoneLevel == 0 ? "" : compactNumberMilestones[milestoneLevel - 1]);
	}

	public static string Notate(this int number)
	{
		if (number == int.MaxValue)
			return "Max";
		return ((long)number).Notate();
	}
	public static string Notate(this long number)
	{
		if (number == int.MaxValue)
			return "Max";
		string soFar = "";
		string raw = new([.. number.ToString().Reverse()]);
		int milestones = (raw.Length - 1) / 3;
		for (int i = 0; i < milestones; i++)
		{
			int m = i * 3;
			soFar = "," + new string([.. raw[m..(m + 3)].Reverse()]) + soFar;
		}
		for (int i = milestones * 3; i < raw.Length; i++)
		{
			soFar = raw[i] + soFar;
		}
		return soFar;
	}

	//time helpers

	public static string FormatTimeSeconds(this int timeInSeconds) =>
		TimeSpan.FromSeconds(timeInSeconds).FormatTime();

	public enum TimeFormat
	{
		Full,
		SigLong,
		SigShort,
	}

	public static string FormatTime(this TimeSpan time, TimeFormat timeFormat = TimeFormat.Full, bool useWeeks = false, bool longDecimals = true)
	{
		if (time.TotalSeconds < 60)
			return time.Seconds.ToString();

		if (timeFormat == TimeFormat.Full)
		{
			string text = time.Seconds.ToString();
			if (time.TotalMinutes >= 1)
			{
				text = time.Minutes + ":" + (time.Seconds < 10 ? "0" : "") + text;
				if (time.TotalHours >= 1)
				{
					text = time.Hours + ":" + (time.Minutes < 10 ? "0" : "") + text;

					if (time.TotalDays >= 1)
					{
						text = time.Days + ":" + (time.Hours < 10 ? "0" : "") + text;
					}
				}
			}
			return text;
		}

		bool longTime = timeFormat == TimeFormat.SigLong;
		if (useWeeks && (time.TotalDays > 70 || (!longDecimals && time.TotalDays > 7)))
		{
			return Mathf.Floor(time.TotalDays / 7) + (longTime ? ((int)(time.TotalDays / 7) > 1 ? " weeks" : " week") : "W");
		}
		else if (useWeeks && time.TotalDays > 7)
		{
			return $"{time.TotalDays / 7:0.0}" + (longTime ? ((int)(time.TotalDays / 7) > 1 ? " weeks" : " week") : "W");
		}
		else if (time.TotalDays > 10 || (!longDecimals && time.TotalDays > 2))
		{
			return Mathf.Floor(time.TotalDays) + (longTime ? ((int)time.TotalDays > 1 ? " days" : " day") : "D");
		}
		else if (time.TotalDays > 2)
		{
			return $"{time.TotalDays:0.0}{(longTime ? (time.TotalDays > 1 ? " days" : " day") : "D")}";
		}
		else if (time.TotalHours > 10)
		{
			return Mathf.Floor(time.TotalHours) + (longTime ? " hours" : "H");
		}
		else if (time.TotalHours > 1.1)
		{
			string timerText = Mathf.FloorToInt(time.TotalHours * 10).ToString();
			return $"{timerText[..^1]}.{timerText[^1]}{(longTime ? " hours" : "H")}";
		}
		else
		{
			return Mathf.Floor(Mathf.Max(time.TotalMinutes, -0.1)) + (longTime ? " mins" : "m");
		}
	}

	public static string Discordify(this DateTime date, DiscordTimeFormat format = DiscordTimeFormat.Relative) => $"<t:{((DateTimeOffset)date).ToUnixTimeSeconds()}:{format switch
	{
		DiscordTimeFormat.ShortTime => 't',
		DiscordTimeFormat.LongTime => 'T',
		DiscordTimeFormat.ShortDate => 'd',
		DiscordTimeFormat.LongDate => 'D',
		DiscordTimeFormat.LongDateShortTime => 'f',
		DiscordTimeFormat.DayNameLongDateShortTime => 'F',
		_ => 'R'
	}}>";

	public enum DiscordTimeFormat
	{
		Relative,
		ShortTime,
		LongTime,
		ShortDate,
		LongDate,
		LongDateShortTime,
		DayNameLongDateShortTime,
	}

	//async helpers

	public static async void StartTask(this Task task)
	{
		try { await task; }
		catch (Exception e) { GD.PushError($"Unhandled async exception: {e}"); }
	}

	public static CancellationTokenSource CancelAndRegenerate(this CancellationTokenSource original, out CancellationToken ct)
	{
		original?.Cancel();
		original?.Dispose();
		var replacement = new CancellationTokenSource();
		ct = replacement.Token;
		return replacement;
	}

	public static async Task<SemaphoreToken> AwaitToken(this SemaphoreSlim source, Action onRelease = null)
	{
		bool immadiate = source.CurrentCount > 0;
		await source.WaitAsync();
		return new SemaphoreToken(source, onRelease, immadiate);
	}

	public struct SemaphoreToken(SemaphoreSlim source, Action onRelease, bool wasImmediate) : IDisposable
	{
		public readonly bool wasImmediate = wasImmediate;

		public void Dispose()
		{
			onRelease?.Invoke();
			source?.Release();
		}
	}

	// Delegate helper (prob unneeded)

#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
	//runs each invocation safely in a try catch statement. Not useful here, but prob will be in BlakebeardLib
	internal static void SafeInvoke<T>(this T deleagte, params object?[]? parameters) where T : Delegate
	{
		foreach (var actDelegate in deleagte.GetInvocationList())
		{
			try
			{
				actDelegate.Method.Invoke(deleagte, parameters);
			}
			catch { }
		}
	}
#pragma warning restore CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.

	//fortnite helpers (wont be needed when we switch to BlakebeardLib)

	public static async Task<GameAccount> EnsureProfile(this Task<GameAccount> accountTask, string profileId, bool force = false)
	{
		var account = await accountTask;
		return await account.EnsureProfile(profileId, force);
	}

	public static string ToAttribute(this OrderRange range) => range switch
	{
		OrderRange.Daily => "daily_purchases",
		OrderRange.Weekly => "weekly_purchases",
		OrderRange.Monthly => "monthly_purchases",
		_ => null,
	};

	public static DateTime ToInterval(this OrderRange range) => range switch
	{
		OrderRange.Daily => RefreshTimerController.GetLastRefreshTime(RefreshTimeType.Daily),
		OrderRange.Weekly => RefreshTimerController.GetLastRefreshTime(RefreshTimeType.Weekly),
		_ => default,
	};
}