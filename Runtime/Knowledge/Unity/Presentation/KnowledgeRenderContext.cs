using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.AssetLoader.Interfaces;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Knowledge.Unity.Presentation
{
  /// <summary>Optional override for the asset service used by browser media and presentation extensions.</summary>
  public sealed class KnowledgePresentationAssets
  {
    public KnowledgePresentationAssets(IRuntimeAssetService service) =>
      Service = service ?? throw new ArgumentNullException(nameof(service));

    internal IRuntimeAssetService Service { get; }
  }

  /// <summary>Native controls and resource ownership for one rendition of an entry section.</summary>
  public sealed class KnowledgeRenderContext
  {
    private readonly KnowledgeBrowserView browser;
    private readonly KnowledgeRenderScope scope;

    internal KnowledgeRenderContext(KnowledgeBrowserView browser, RectTransform root,
      KnowledgeRenderScope scope, KnowledgeId entryId)
    {
      this.browser = browser;
      this.scope = scope;
      Root = root;
      EntryId = entryId;
    }

    public RectTransform Root { get; }
    public KnowledgeId EntryId { get; }
    public CancellationToken Token => scope.Token;
    public float TextScale => browser.TextScale;
    /// <summary>The scrollable document width available for responsive layout.</summary>
    public float AvailableWidth => browser.ContentWidth;
    public string Locale => browser.Locale;
    /// <summary>The stable section requested when the reader opened this entry.</summary>
    public string TargetSection => browser.TargetSection;

    /// <summary>Scrolls a stable section link to this renderer's layout region.</summary>
    public void RegisterAnchor(string sectionId)
    {
      Token.ThrowIfCancellationRequested();
      if (string.IsNullOrWhiteSpace(sectionId)) throw new ArgumentException("Section ID is required.", nameof(sectionId));
      browser.RegisterSectionAnchor(sectionId, Root);
    }

    /// <summary>The zero-based page for this named browser region, retained in navigation history.</summary>
    public int PageIndex
    {
      get => Token.IsCancellationRequested ? 0 : browser.GetRendererPage(Root);
      set
      {
        if (!Token.IsCancellationRequested) browser.SetRendererPage(Root, value);
      }
    }

    public string Localize(string key, string fallback) => browser.Localize(key, fallback);

    public bool TryGetEntry(KnowledgeId id, out KnowledgeEntry entry) =>
      browser.TryGetVisibleEntry(id, out entry);

    public void Own(IDisposable resource)
    {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      OnDispose(resource.Dispose);
    }

    public void OnDispose(Action release)
    {
      if (release == null) throw new ArgumentNullException(nameof(release));
      scope.Own(release);
    }

    public void Text(string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body) => Label(value, style);

    public TextMeshProUGUI Label(string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body) =>
      StyledText(KnowledgeMarkdown.Escape(value), style);

    public void SetLabel(TMP_Text label, string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body)
    {
      Token.ThrowIfCancellationRequested();
      browser.ApplyText(label, KnowledgeMarkdown.Escape(value), style);
    }

    public void Markdown(string value) => MarkdownSectionRenderer.RenderMarkdown(value, this);

    public void Link(KnowledgeReference target) => Link(target, null);

    public void Link(KnowledgeReference target, string label)
    {
      if (!TryGetReference(target, out var entry)) return;

      Button($"reference:{entry.Id}:{target.SectionId}", (label ?? entry.Title) + "  ›",
        () => OpenReference(target));
    }

    /// <summary>Opens a currently readable target through the browser's existing history.</summary>
    public bool OpenReference(KnowledgeReference target)
    {
      if (Token.IsCancellationRequested || !TryGetReference(target, out _)) return false;
      browser.OpenReference(target);
      return true;
    }

    private bool TryGetReference(KnowledgeReference target, out KnowledgeEntry entry) =>
      TryGetEntry(target.EntryId, out entry) &&
      (target.SectionId == null || entry.Sections.Any(section => section.Id == target.SectionId));

    public Button Button(string key, string label, Action activate)
    {
      Token.ThrowIfCancellationRequested();
      if (activate == null) throw new ArgumentNullException(nameof(activate));
      var button = KnowledgeBrowserControls.Button(Root, key, () =>
      {
        if (!Token.IsCancellationRequested) activate();
      });
      browser.StyleButton(button, label);
      return button;
    }

    public KnowledgeRenderContext Row(string name)
    {
      Token.ThrowIfCancellationRequested();
      return WithRoot(KnowledgeBrowserControls.Row(Root, name));
    }

    public KnowledgeRenderContext Column(string name)
    {
      Token.ThrowIfCancellationRequested();
      return WithRoot(KnowledgeBrowserControls.Column(Root, name, 0, 6));
    }

    /// <summary>Creates a body region that can be rebuilt or cancelled independently of the browser.</summary>
    public KnowledgeRenderRegion Region(string name)
    {
      var region = new KnowledgeRenderRegion(browser, Column(name));
      Own(region);
      return region;
    }

    public void RefreshLayout()
    {
      if (!Token.IsCancellationRequested) browser.RefreshRendererLayout();
    }

    internal string CaptureFocus() => browser.CurrentFocusName();

    internal void RefreshLayout(string focus)
    {
      if (!Token.IsCancellationRequested) browser.RefreshRendererLayout(focus);
    }

    /// <summary>Loads through the host asset service. Any returned asset belongs to this rendition.</summary>
    public async UniTask<T> LoadAssetAsync<T>(string key) where T : Object
    {
      var token = Token;
      token.ThrowIfCancellationRequested();
      var assets = browser.Assets;
      if (assets == null || string.IsNullOrWhiteSpace(key)) return null;

      var asset = await assets.LoadAsync<T>(key, token);
      await UniTask.SwitchToMainThread();
      if (asset != null) scope.OwnAsset(asset, () => assets.Release(asset));
      token.ThrowIfCancellationRequested();
      return asset;
    }

    /// <summary>Releases one acquisition early when a renderer no longer needs it.</summary>
    public void ReleaseAsset(Object asset) => scope.ReleaseAsset(asset);

    public void Image(string resource, string alternativeText = null) =>
      RenderImageAsync(resource, alternativeText).Forget(Debug.LogException);

    internal TextMeshProUGUI StyledText(string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body)
    {
      Token.ThrowIfCancellationRequested();
      var label = KnowledgeBrowserControls.Create<TextMeshProUGUI>(Root, "Text");
      browser.ApplyText(label, value, style);
      return label;
    }

    private KnowledgeRenderContext WithRoot(RectTransform root) =>
      new KnowledgeRenderContext(browser, root, scope, EntryId);

    private async UniTask RenderImageAsync(string key, string alternativeText)
    {
      var token = Token;
      string unavailable = Localize("knowledge.image-unavailable", "Image unavailable");
      var image = KnowledgeBrowserControls.Create<Image>(Root, "Image");
      image.raycastTarget = false;
      image.preserveAspect = true;
      var layout = image.gameObject.AddComponent<LayoutElement>();
      layout.preferredHeight = 180 * TextScale;
      var status = Label(alternativeText, KnowledgeTextStyle.Secondary);
      Sprite sprite = null;
      try
      {
        sprite = await LoadAssetAsync<Sprite>(key);
      }
      catch (OperationCanceledException) when (token.IsCancellationRequested)
      {
        return;
      }
      catch (Exception error)
      {
        if (!token.IsCancellationRequested) Debug.LogWarning($"Knowledge image '{key}' could not load. {error.Message}");
      }

      if (token.IsCancellationRequested || image == null) return;
      if (sprite != null)
      {
        image.sprite = sprite;
      }
      else
      {
        image.gameObject.SetActive(false);
        SetLabel(status, string.IsNullOrWhiteSpace(alternativeText) ? unavailable : alternativeText + " · " + unavailable,
          KnowledgeTextStyle.Secondary);
      }
      RefreshLayout();
    }
  }

  public sealed class KnowledgeRenderRegion : IDisposable
  {
    private readonly KnowledgeBrowserView browser;
    private readonly KnowledgeRenderContext parent;
    private KnowledgeRenderScope scope;
    private bool disposed;

    internal KnowledgeRenderRegion(KnowledgeBrowserView browser, KnowledgeRenderContext parent)
    {
      this.browser = browser;
      this.parent = parent;
    }

    public KnowledgeRenderContext Replace()
    {
      parent.Token.ThrowIfCancellationRequested();
      if (disposed) throw new ObjectDisposedException(nameof(KnowledgeRenderRegion));

      Clear();
      scope = new KnowledgeRenderScope();
      return new KnowledgeRenderContext(browser, parent.Root, scope, parent.EntryId);
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      Clear();
    }

    private void Clear()
    {
      scope?.Dispose();
      scope = null;
      var root = parent.Root;
      if (root == null) return;
      for (int i = root.childCount - 1; i >= 0; i--)
      {
        var child = root.GetChild(i).gameObject;
        child.SetActive(false);
        Object.Destroy(child);
      }
    }
  }

  internal sealed class KnowledgeRenderScope : IDisposable
  {
    private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
    private readonly List<Action> resources = new List<Action>();
    private readonly List<AssetLease> assets = new List<AssetLease>();
    private bool disposed;

    public KnowledgeRenderScope() => Token = cancellation.Token;

    public CancellationToken Token { get; }

    public void Own(Action release)
    {
      if (disposed) Release(release);
      else resources.Add(release);
    }

    public void OwnAsset(Object asset, Action release)
    {
      var lease = new AssetLease(asset, release);
      if (!disposed) assets.Add(lease);
      Own(lease.Dispose);
    }

    public void ReleaseAsset(Object asset)
    {
      for (int index = assets.Count - 1; index >= 0; index--)
      {
        var lease = assets[index];
        if (!ReferenceEquals(lease.Asset, asset) || lease.Asset == null) continue;
        assets.RemoveAt(index);
        lease.Dispose();
        return;
      }
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      Release(cancellation.Cancel);
      for (int i = resources.Count - 1; i >= 0; i--) Release(resources[i]);
      resources.Clear();
      assets.Clear();
      cancellation.Dispose();
    }

    private static void Release(Action action)
    {
      try { action(); }
      catch (Exception error) { Debug.LogException(error); }
    }

    private sealed class AssetLease : IDisposable
    {
      private Action release;

      public AssetLease(Object asset, Action release)
      {
        Asset = asset;
        this.release = release;
      }

      public Object Asset { get; }

      public void Dispose()
      {
        var action = release;
        release = null;
        if (action != null) Release(action);
      }
    }
  }
}
