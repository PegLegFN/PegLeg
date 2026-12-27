using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

public partial class TokenClaimAnimation : Control
{
	static TokenClaimAnimation instance;
	public static event Action OnTokenClaimComplete;

	[Export]
	ModalWindow modalWindow;
	[Export]
	Control cancelButton;
	[ExportGroup("Animation")]
	[Export]
	Control spaceObject;
	[Export]
	Control bgText;
	[Export]
	Control tokenFrame;
	[Export]
	Control tokenIcon;
	[Export]
	Control progressFrame;
	[Export]
	Label progressLabel;
	[Export]
	Label warningLabel;
	[ExportGroup("Music")]
	[Export]
	float bpm;
	[Export]
	AudioStreamPlayer startPlayer;
	[Export]
	AudioStreamPlayer basePlayer;
	[Export]
	AudioStreamPlayer activePlayer;
	[Export]
	AudioStreamPlayer endPlayer;
	[ExportGroup("SFX")]
	[Export]
	AudioStreamPlayer cartLandPlayer;
	[Export]
	AudioStreamPlayer openFXPlayer;
	[Export]
	AudioStreamPlayer finishFXPlayer;
	[ExportGroup("Cart")]
	[Export]
	Control cartScale;
	[Export]
	Control cart;
	[Export]
	CosmeticOfferEntryNew offerEntry;

	float beatDuration = 0.01f;
	public override async void _Ready()
	{
		instance = this;
		beatDuration = 0.9f / (bpm / 60);

		offerEntry.OffsetBottom = -200;
		offerEntry.OffsetTransformScale = Vector2.One;
		offerEntry.Modulate = Colors.White;
	}

	public override void _ExitTree()
	{
		if (instance == this)
			instance = null;
	}

	int latestBeat = -1;
	public override void _Process(double delta)
	{
		if (!basePlayer.Playing)
		{
			latestBeat = -1;
			return;
		}

		double curTime = basePlayer.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix();
		int thisBeat = (int)(curTime * bpm / 60);
		if (thisBeat == latestBeat)
			return;
		latestBeat = thisBeat;
		CheckOfferQueue();
		waitingForBPM = false;
	}

	bool waitingForBPM = false;

	CancellationTokenSource claimCTSource;

	public static void StartClaiming(GameOffer[] offers) => instance?.StartClaimingInst(offers);
	async void StartClaimingInst(GameOffer[] offers)
	{
		//claim larger bundles first to save time
		offers = [.. offers.OrderByDescending(o => o.itemGrants.Length)];
		progressLabel.Text = $"0/{offers.Length} Offers Claimed";
		warningLabel.Visible = false;

		//open animation
		modalWindow.SetWindowOpen(true);
		MusicController.StopMusic();
		basePlayer.Play();
		activePlayer.Play();
		tokenFrame.OffsetTransformPositionRatio = Vector2.Down;
		tokenFrame.OffsetTransformScale = new(0.5f, 1.0f);
		tokenIcon.OffsetTransformPositionRatio = Vector2.Up * 0.25f;
		tokenIcon.OffsetTransformScale = Vector2.One * 1.2f;
		bgText.Modulate = Colors.Transparent;
		bgText.OffsetTransformPositionRatio = Vector2.Left;
		offerEntry.Modulate = Colors.Transparent;
		cartScale.Scale = Vector2.Zero;
		cartScale.OffsetTransformPositionRatio = Vector2.Zero;
		cartScale.Modulate = Colors.White;
		cart.Rotation = 0;
		startPlayer.VolumeLinear = 1;
		cancelButton.Visible = true;
		spaceObject.CustomMinimumSize = Vector2.Zero;
		progressFrame.AnchorLeft = 0.5f;
		progressFrame.AnchorRight = 0.5f;
		progressFrame.Modulate = Colors.Transparent;
		progressLabel.OffsetTransformScale = Vector2.One * 1.1f;
		progressLabel.SelfModulate = Colors.Transparent;

		Tween openTween = CreateTween().SetParallel();

		//only play intro music when more than 30 offers
		if (offers.Length > 30)
		{
			startPlayer.Play();
			basePlayer.VolumeLinear = 0;
			activePlayer.VolumeLinear = 0;
			openTween.TweenProperty(basePlayer, "volume_linear", 1, 2).SetDelay(6);
		}
		else
		{
			basePlayer.VolumeLinear = 1;
			activePlayer.VolumeLinear = 0;
		}

		openTween.TweenProperty(bgText, "offset_transform_position_ratio", Vector2.Zero, 1f).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(bgText, "modulate", Colors.White, 1.0f);

		openTween.TweenProperty(tokenFrame, "offset_transform_position_ratio", Vector2.Zero, 0.3f).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
		openTween.TweenProperty(tokenFrame, "offset_transform_scale", Vector2.One, 0.3f).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		openTween.TweenProperty(tokenFrame, "modulate", Colors.White, 0.3f);

		openTween.TweenProperty(tokenIcon, "offset_transform_position_ratio", Vector2.Zero, 0.4f).SetDelay(0.3f).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		openTween.TweenProperty(tokenIcon, "offset_transform_scale", Vector2.One, 0.4f).SetDelay(0.3f).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		openTween.TweenProperty(tokenIcon, "modulate", Colors.White, 0.2f).SetDelay(0.3f).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
		Helpers.DeferTimer(() => openFXPlayer.Play(), 0.3f);

		openTween.TweenProperty(spaceObject, "custom_minimum_size", Vector2.Down * 250, 1).SetDelay(0.75).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quint);

		openTween.TweenProperty(progressFrame, "anchor_left", -0.05f, 0.5).SetDelay(0.75).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(progressFrame, "anchor_right", 1.05f, 0.5).SetDelay(0.75).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(progressFrame, "anchor_left", 0.0f, 0.5).SetDelay(1.25).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(progressFrame, "anchor_right", 1.0f, 0.5).SetDelay(1.25).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(progressFrame, "modulate", Colors.White, 0.5);

		openTween.TweenProperty(progressLabel, "offset_transform_scale", Vector2.One, 0.5).SetDelay(0.75).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quint);
		openTween.TweenProperty(progressLabel, "self_modulate", Colors.White, 0.5).SetDelay(0.75);

		openTween.TweenProperty(cartScale, "scale", Vector2.One, 0.5).SetDelay(1.0);

		LoadOfferImagesFor(offers);

		await Helpers.WaitForTimer(2);

		claimCTSource = claimCTSource.CancelAndRegenerate(out var ct);
		//wait for bulk purchase task
		await GameAccount.ActiveAccount.TokenPurchaseOffers(offers,
			(current, success) =>
			{
				activePlayer.VolumeLinear = basePlayer.VolumeLinear * Mathf.Clamp(0.25f + ((float)current / offers.Length), 0, 1);
				progressLabel.Text = $"{success}/{offers.Length} Offers Claimed";
				warningLabel.Visible = current > success;
				warningLabel.Text = $"{current-success} Failed Claims";
			},
			queuedOfferAnims.Enqueue,
			ct
		);
		cancelButton.Visible = false;
		openTween.Kill();

		queuedOfferAnims.Clear();
		waitingForBPM = true;
		while (waitingForBPM)
			await Helpers.WaitForFrame();

		//fade out music & play end music
		await Helpers.WaitForTimer(beatDuration * 0.75f);
		endPlayer.Play();
		finishFXPlayer.Play();
		Tween completeTween = CreateTween().SetParallel();

		completeTween.TweenProperty(spaceObject, "custom_minimum_size", Vector2.Zero, 1).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quint);

		completeTween.TweenProperty(cartScale, "offset_transform_position_ratio", Vector2.Right, 0.8f).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
		completeTween.TweenProperty(cartScale, "modulate", Colors.Transparent, 0.8f).SetEase(Tween.EaseType.In);
		completeTween.TweenProperty(cart, "rotation_degrees", -30, 0.8f).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);

		completeTween.TweenProperty(startPlayer, "volume_linear", 0.0, 0.5f);
		completeTween.TweenProperty(basePlayer, "volume_linear", 0.0, 0.5f);
		completeTween.TweenProperty(activePlayer, "volume_linear", 0.0, 0.5f);

		await Helpers.WaitForTimer(7);

		basePlayer.Stop();
		activePlayer.Stop();

		//close animation
		modalWindow.SetWindowOpen(false);
		MusicController.ResumeMusic();
		OnTokenClaimComplete?.Invoke();
	}

	static async void LoadOfferImagesFor(GameOffer[] offers)
	{
		for (int i = 0; i < offers.Length; i++)
		{
			if (i % 5 == 0)
				await Helpers.WaitForTimer(0.25);
			await offers[i].FetchDisplayAssetImageTask();
		}
	}

	public void CancelClaim()
	{
		claimCTSource?.Cancel();
		cancelButton.Visible = false;
	}

	Queue<GameOffer> queuedOfferAnims = [];
	Tween offerTween = null;
	public void CheckOfferQueue()
	{
		if (!queuedOfferAnims.TryDequeue(out var offer))
			return;
		//if queue has item and animation isnt playing, dequeue and play animation
		offerEntry.OffsetBottom = -200;
		offerEntry.OffsetTransformScale = Vector2.One;
		offerEntry.Modulate = Colors.White;
		offerEntry.SetOffer(offer);

		offerTween?.Kill();
		offerTween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quad);
		offerTween.TweenProperty(offerEntry, "offset_bottom", 0, beatDuration).SetTrans(Tween.TransitionType.Linear);
		offerTween.TweenProperty(offerEntry, "offset_transform_scale", new Vector2(0.1f, 0.75f), beatDuration).SetEase(Tween.EaseType.In);
		offerTween.TweenProperty(offerEntry, "modulate", Colors.Transparent, beatDuration*0.2f).SetDelay(beatDuration*0.8f);
		offerTween.Finished += StartCartTween;
	}

	Tween cartTween = null;
	void StartCartTween()
	{
		cartLandPlayer.Play();
		cartTween?.Kill();
		cartTween = CreateTween().SetTrans(Tween.TransitionType.Quad);
		cartTween.TweenProperty(cart, "offset_transform_scale", new Vector2(1, 0.8f), beatDuration * 0.2f).SetTrans(Tween.TransitionType.Linear);
		cartTween.TweenProperty(cart, "offset_transform_scale", Vector2.One, beatDuration * 0.5f).SetEase(Tween.EaseType.Out);
	}
}
