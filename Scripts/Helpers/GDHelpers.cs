
using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

public static class GDHelpers
{
	public static SceneTree MainTree => (SceneTree)Engine.GetMainLoop();

	public static async Task WaitForFrame() => await MainTree.WaitForFrame();
	public static async Task WaitForFrames(int count)
	{
		for (int i = 0; i < count; i++)
		{
			await MainTree.WaitForFrame();
		}
	}
	static async Task WaitForFrame(this SceneTree sceneTree) =>
		await sceneTree.ToSignal(sceneTree, SceneTree.SignalName.ProcessFrame);

	public static async void Defer(Action action, int frames = 1, CancellationToken ct = default)
	{
		await WaitForFrames(frames);
		if (ct.IsCancellationRequested)
			return;
		action?.Invoke();
	}

	public static async Task WaitForTimer(double time, Action<double> timeLeft = null) => await MainTree.WaitForTimer(time, timeLeft);
	static async Task WaitForTimer(this SceneTree sceneTree, double time, Action<double> timeLeft = null) => await sceneTree.CreateTimer(time).WaitForTimer(timeLeft);
	public static async Task WaitForTimer(this SceneTreeTimer timer, Action<double> timeLeft = null)
	{
		if (timeLeft is null)
		{
			await timer.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
			return;
		}
		bool finished = false;
		timer.Timeout += () => finished = true;
		while (!finished)
		{
			timeLeft.Invoke((float)timer.TimeLeft);
			await MainTree.WaitForFrame();
		}
	}
	public static async void DeferTimer(Action action, float time, CancellationToken ct = default)
	{
		await WaitForTimer(time);
		if (ct.IsCancellationRequested)
			return;
		action?.Invoke();
	}

	public static string GlobalisePath(string godotPath)
	{
		if (godotPath.StartsWith("res://") && !OS.HasFeature("editor"))
			return OS.GetExecutablePath().Split("/")[..^1].Join("/") + "/" + ProjectSettings.GlobalizePath(godotPath);
		else
			return ProjectSettings.GlobalizePath(godotPath);
	}

	public static T GetFirstChild<T>(this Node parent) where T : Node
	{
		var childCount = parent.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			if (parent.GetChild(i) is T typedChild)
				return typedChild;
		}
		return null;
	}

	public static bool TryGetWeakRef<T>(this IDictionary<string, WeakRef> refDict, string key, out T resource) where T : Resource
	{
		if (refDict.TryGetValue(key, out var wRef) && wRef?.GetRef().Obj is T cachedResource)
		{
			resource = cachedResource;
			return true;
		}
		resource = null;
		return false;
	}

	//TODO: replace with extension property that sets both Text and Visible
	public static void SetVisibleIfHasContent(this Label label)
	{
		label.Visible = !string.IsNullOrWhiteSpace(label.Text);
	}



	//workaround for bug introduced in 4.3, prob unneeded now?
	public static void FixControlOffsets(this Control control)
	{
		control.OffsetTop = control.OffsetTop;
		control.OffsetBottom = control.OffsetBottom;
		control.OffsetLeft = control.OffsetLeft;
		control.OffsetRight = control.OffsetRight;
	}

	public static void ResetOffsets(this Control control)
	{
		control.OffsetTop = 0;
		control.OffsetBottom = 0;
		control.OffsetLeft = 0;
		control.OffsetRight = 0;
	}

	public static void ResetAnchors(this Control control)
	{
		control.AnchorTop = 0;
		control.AnchorBottom = 1;
		control.AnchorLeft = 0;
		control.AnchorRight = 1;
	}

	public static void SafeConnect(this Node node, StringName signalName, Callable callable)
	{
		//var connections = node.GetSignalConnectionList(signalName);
		//if (!connections?.Any(c => c["callable"].AsCallable().Equals(callable)) ?? false)
		//    node.Connect(signalName, callable);
		if (!node.IsConnected(signalName, callable))
			node.Connect(signalName, callable);
	}

	public static void SafeDisconnect(this Node node, StringName signalName, Callable callable)
	{
		//var connections = node.GetSignalConnectionList(signalName);
		//if (connections?.Any(c => c["callable"].AsCallable().Equals(callable)) ?? false)
		//    node.Disconnect(signalName, callable);
		if (node.IsConnected(signalName, callable))
			node.Disconnect(signalName, callable);
	}

	public static T GetMetaOrDefault<[MustBeVariant] T>(this Node node, string name)
	{
		if (!node.HasMeta(name))
			return default;
		if (node.GetMeta(name).As<T>() is not T realVal)
			return default;
		return realVal;
	}

	public static bool TryGetMeta<[MustBeVariant] T>(this Node node, string name, [MaybeNullWhen(false)] out T value)
	{
		value = default;
		if (!node.HasMeta(name))
			return false;
		if (node.GetMeta(name).As<T>() is not T realVal)
			return false;
		value = realVal;
		return true;
	}

	public static bool DevTextKeybindPressed(this InputEvent e, Key customKey = Key.D) =>
		e is InputEventKey keyEvent &&
		keyEvent.Pressed &&
		keyEvent.ShiftPressed &&
		!keyEvent.CtrlPressed &&
		keyEvent.AltPressed &&
		keyEvent.Keycode == customKey;
}
