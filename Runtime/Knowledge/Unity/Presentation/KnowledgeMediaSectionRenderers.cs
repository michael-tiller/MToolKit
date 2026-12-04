using System;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
#if MTOOLKIT_KNOWLEDGE_VIDEO
using UnityEngine.Video;
#endif
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Presentation
{
  /// <summary>Displays a transcript and plays a logical AudioClip in the owning renderer scope.</summary>
  public sealed class AudioSectionRenderer : IKnowledgeSectionRenderer
  {
    private readonly AudioMixerGroup mixer;

    public AudioSectionRenderer(AudioMixerGroup mixer = null) => this.mixer = mixer;

    public string Kind => "audio";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      context.Markdown(section.Content);
      BuildAsync(section, context).Forget(Debug.LogException);
    }

    private async UniTask BuildAsync(KnowledgeSection section, KnowledgeRenderContext context)
    {
      var status = context.Label(context.Localize("knowledge.audio.loading", "Loading audio…"));
      var clip = await KnowledgeMediaAssets.LoadAsync<AudioClip>(section.Resource, context);
      if (context.Token.IsCancellationRequested) return;
      if (clip == null)
      {
        context.SetLabel(status, context.Localize("knowledge.audio.unavailable", "Audio unavailable."));
        context.RefreshLayout();
        return;
      }

      var player = KnowledgeMediaAssets.CreateAudioSource(context.Root, mixer);
      player.clip = clip;
      var playback = new KnowledgeAudioTrack(player);
      context.Own(playback);
      KnowledgePlaybackControls.Add(context, section, status, playback);
    }
  }

#if MTOOLKIT_KNOWLEDGE_VIDEO
  /// <summary>Plays a logical VideoClip in the same renderer scope as its textual alternative.</summary>
  public sealed class VideoSectionRenderer : IKnowledgeSectionRenderer
  {
    private readonly AudioMixerGroup mixer;

    public VideoSectionRenderer(AudioMixerGroup mixer = null) => this.mixer = mixer;

    public string Kind => "video";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      context.Markdown(section.Content);
      BuildAsync(section, context).Forget(Debug.LogException);
    }

    private async UniTask BuildAsync(KnowledgeSection section, KnowledgeRenderContext context)
    {
      var status = context.Label(context.Localize("knowledge.video.loading", "Loading video…"));
      var clip = await KnowledgeMediaAssets.LoadAsync<VideoClip>(section.Resource, context);
      if (context.Token.IsCancellationRequested) return;
      if (clip == null)
      {
        context.SetLabel(status, context.Localize("knowledge.video.unavailable", "Video unavailable."));
        context.RefreshLayout();
        return;
      }

      var source = KnowledgeMediaAssets.CreateAudioSource(context.Root, mixer);
      var player = source.gameObject.AddComponent<VideoPlayer>();
      player.playOnAwake = false;
      player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
      player.renderMode = VideoRenderMode.APIOnly;
      player.source = VideoSource.VideoClip;
      player.clip = clip;
      player.audioOutputMode = clip.audioTrackCount == 0 ? VideoAudioOutputMode.None : VideoAudioOutputMode.AudioSource;
      if (clip.audioTrackCount > 0)
      {
        player.controlledAudioTrackCount = 1;
        player.EnableAudioTrack(0, true);
        player.SetTargetAudioSource(0, source);
      }

      var playback = new KnowledgeVideoTrack(player);
      context.Own(playback);
      if (!await PrepareAsync(player, context.Token))
      {
        if (!context.Token.IsCancellationRequested)
        {
          playback.Dispose();
          context.ReleaseAsset(clip);
          context.SetLabel(status, context.Localize("knowledge.video.unavailable", "Video unavailable."));
          context.RefreshLayout();
        }
        return;
      }

      if (context.Token.IsCancellationRequested) return;
      var videoBox = new GameObject("Knowledge video layout", typeof(RectTransform), typeof(LayoutElement));
      videoBox.transform.SetParent(context.Root, false);
      var image = new GameObject("Knowledge video frame", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
      image.transform.SetParent(videoBox.transform, false);
      var frame = image.GetComponent<RawImage>();
      frame.texture = player.texture;
      frame.color = frame.texture == null ? Color.clear : Color.white;
      frame.raycastTarget = false;
      var dimensions = videoBox.GetComponent<LayoutElement>();
      float aspect = clip.width > 0 ? (float)clip.height / clip.width : .5625f;
      aspect = Mathf.Max(.01f, aspect);
      dimensions.preferredHeight = Mathf.Min(Mathf.Max(72f, context.AvailableWidth) * aspect, 280f * context.TextScale);
      var fitter = image.GetComponent<AspectRatioFitter>();
      fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
      fitter.aspectRatio = 1f / aspect;
      player.sendFrameReadyEvents = true;
      void ShowFrame(VideoPlayer active, long _)
      {
        if (frame == null || frame.texture == active.texture) return;
        frame.texture = active.texture;
        frame.color = frame.texture == null ? Color.clear : Color.white;
      }
      player.frameReady += ShowFrame;
      var controls = KnowledgePlaybackControls.Add(context, section, status, playback);
      void HandleError(VideoPlayer active, string error)
      {
        active.errorReceived -= HandleError;
        active.frameReady -= ShowFrame;
        frame.texture = null;
        videoBox.SetActive(false);
        controls.ShowUnavailable(context.Localize("knowledge.video.unavailable", "Video unavailable."));
        playback.Dispose();
        context.ReleaseAsset(clip);
        Debug.LogWarning($"Knowledge video '{section.Resource}' could not play. {error}");
      }
      player.errorReceived += HandleError;
      context.OnDispose(() =>
      {
        if (player != null)
        {
          player.errorReceived -= HandleError;
          player.frameReady -= ShowFrame;
        }
        if (frame != null) frame.texture = null;
      });
    }

    private static async UniTask<bool> PrepareAsync(VideoPlayer player, CancellationToken token)
    {
      var completion = new UniTaskCompletionSource<bool>();
      void Prepared(VideoPlayer source) => completion.TrySetResult(source.isPrepared);
      void Failed(VideoPlayer _, string error) => completion.TrySetResult(false);

      using var race = CancellationTokenSource.CreateLinkedTokenSource(token);
      player.prepareCompleted += Prepared;
      player.errorReceived += Failed;
      try
      {
        player.Prepare();
        var result = await UniTask.WhenAny(completion.Task.AttachExternalCancellation(race.Token),
          UniTask.Delay(TimeSpan.FromSeconds(10), ignoreTimeScale: true, cancellationToken: race.Token));
        return result.hasResultLeft && result.result;
      }
      catch (OperationCanceledException) when (token.IsCancellationRequested)
      {
        return false;
      }
      catch (Exception error)
      {
        Debug.LogWarning($"Knowledge video could not prepare. {error.Message}");
        return false;
      }
      finally
      {
        race.Cancel();
        if (player != null)
        {
          player.prepareCompleted -= Prepared;
          player.errorReceived -= Failed;
        }
      }
    }
  }
#else
  /// <summary>Shows the textual alternative in Unity projects without the Video module.</summary>
  public sealed class VideoSectionRenderer : IKnowledgeSectionRenderer
  {
    public VideoSectionRenderer(AudioMixerGroup mixer = null) { }

    public string Kind => "video";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      context.Markdown(section.Content);
      context.Text(context.Localize("knowledge.video.unavailable", "Video unavailable."));
    }
  }
#endif

  internal static class KnowledgeMediaAssets
  {
    public static async UniTask<T> LoadAsync<T>(string key, KnowledgeRenderContext context) where T : Object
    {
      if (string.IsNullOrWhiteSpace(key))
        return null;

      try
      {
        return await context.LoadAssetAsync<T>(key);
      }
      catch (OperationCanceledException) when (context.Token.IsCancellationRequested) { }
      catch (Exception error)
      {
        if (!context.Token.IsCancellationRequested)
          Debug.LogWarning($"Knowledge media '{key}' could not load. {error.Message}");
      }
      return null;
    }

    public static AudioSource CreateAudioSource(Transform parent, AudioMixerGroup mixer)
    {
      var host = new GameObject("Knowledge recording player");
      host.transform.SetParent(parent, false);
      var source = host.AddComponent<AudioSource>();
      source.playOnAwake = false;
      source.spatialBlend = 0;
      source.ignoreListenerPause = true;
      source.outputAudioMixerGroup = mixer;
      return source;
    }
  }

  internal interface IKnowledgePlayback : IDisposable
  {
    bool Playing { get; }
    bool CanSeek { get; }
    double Duration { get; }
    double Position { get; set; }
    void Play();
    void Pause();
    void Resume();
    void Stop();
  }

  internal sealed class KnowledgeAudioTrack : IKnowledgePlayback
  {
    private AudioSource source;

    public KnowledgeAudioTrack(AudioSource source) => this.source = source;

    public bool Playing => source != null && source.isPlaying;
    public bool CanSeek => source != null && source.clip != null && source.clip.samples > 0;
    public double Duration => source != null && source.clip != null ? source.clip.length : 0;
    public double Position { get => source != null ? source.time : 0; set { if (source != null) source.time = (float)value; } }
    public void Play() => source?.Play();
    public void Pause() => source?.Pause();
    public void Resume() => source?.UnPause();
    public void Stop() => source?.Stop();

    public void Dispose()
    {
      if (source == null) return;
      source.Stop();
      source.clip = null;
      Object.Destroy(source.gameObject);
      source = null;
    }
  }

#if MTOOLKIT_KNOWLEDGE_VIDEO
  internal sealed class KnowledgeVideoTrack : IKnowledgePlayback
  {
    private VideoPlayer player;

    public KnowledgeVideoTrack(VideoPlayer player) => this.player = player;

    public bool Playing => player != null && player.isPlaying;
    public bool CanSeek => player != null && player.canSetTime;
    public double Duration => player != null ? player.length : 0;
    public double Position { get => player != null ? player.time : 0; set { if (player != null) player.time = value; } }
    public void Play() => player?.Play();
    public void Pause() => player?.Pause();
    public void Resume() => player?.Play();
    public void Stop()
    {
      if (player == null) return;
      // Keep the clip prepared so Stop preserves the option to seek and replay.
      player.Pause();
      if (CanSeek) Position = 0;
      else player.Stop();
    }

    public void Dispose()
    {
      if (player == null) return;
      player.Stop();
      player.clip = null;
      Object.Destroy(player.gameObject);
      player = null;
    }
  }
#endif

  internal sealed class KnowledgePlaybackControls
  {
    private readonly KnowledgeRenderContext context;
    private readonly TMP_Text status;
    private readonly IKnowledgePlayback playback;
    private readonly KnowledgeRenderContext toolbar;
    private readonly Button toggle;
    private readonly Button stop;
    private bool paused;
    private bool observing;
    private bool unavailable;

    private KnowledgePlaybackControls(KnowledgeRenderContext context, KnowledgeSection section, TMP_Text status,
      IKnowledgePlayback playback)
    {
      this.context = context;
      this.status = status;
      this.playback = playback;
      toolbar = context.Column(section.Kind + ":" + section.Id);
      toggle = toolbar.Button(section.Kind + ":play:" + section.Id, context.Localize("knowledge.media.play", "Play"), Toggle);
      stop = toolbar.Button(section.Kind + ":stop:" + section.Id, context.Localize("knowledge.media.stop", "Stop"), Stop);
      if (playback.CanSeek)
      {
        toolbar.Button(section.Kind + ":rewind:" + section.Id, context.Localize("knowledge.media.rewind", "Back 5 seconds"), () => Seek(-5));
        toolbar.Button(section.Kind + ":forward:" + section.Id, context.Localize("knowledge.media.forward", "Forward 5 seconds"), () => Seek(5));
      }
      Refresh();
      context.RefreshLayout();
    }

    public static KnowledgePlaybackControls Add(KnowledgeRenderContext context, KnowledgeSection section, TMP_Text status,
      IKnowledgePlayback playback) => new(context, section, status, playback);

    public void ShowUnavailable(string message)
    {
      unavailable = true;
      toolbar.Root.gameObject.SetActive(false);
      context.SetLabel(status, message);
      context.RefreshLayout();
    }

    private void Toggle()
    {
      if (playback.Playing)
      {
        playback.Pause();
        paused = true;
      }
      else
      {
        if (paused) playback.Resume();
        else playback.Play();
        paused = false;
        if (!observing) ObserveAsync().Forget(Debug.LogException);
      }
      Refresh();
    }

    private void Stop()
    {
      playback.Stop();
      paused = false;
      Refresh();
    }

    private void Seek(double delta)
    {
      if (!playback.CanSeek) return;
      playback.Position = Math.Max(0, Math.Min(playback.Position + delta, playback.Duration - .001));
      Refresh();
    }

    private async UniTask ObserveAsync()
    {
      observing = true;
      try
      {
        do
        {
          await UniTask.Delay(TimeSpan.FromMilliseconds(120), ignoreTimeScale: true, cancellationToken: context.Token);
          if (!unavailable) Refresh();
        } while (!unavailable && playback.Playing);
      }
      catch (OperationCanceledException) when (context.Token.IsCancellationRequested) { }
      finally
      {
        observing = false;
      }
    }

    private void Refresh()
    {
      if (unavailable || context.Token.IsCancellationRequested) return;
      var progress = Clock(playback.Position) + " / " + Clock(playback.Duration);
      if (status.text != progress) context.SetLabel(status, progress);
      bool playing = playback.Playing;
      stop.interactable = playing || paused || playback.Position > 0;
      var label = toggle.GetComponentInChildren<TMP_Text>();
      var action = playing ? context.Localize("knowledge.media.pause", "Pause")
        : paused ? context.Localize("knowledge.media.resume", "Resume") : context.Localize("knowledge.media.play", "Play");
      if (label.text != action) context.SetLabel(label, action);
    }

    private static string Clock(double seconds) => double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0
      ? "0:00"
      : TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
  }
}
