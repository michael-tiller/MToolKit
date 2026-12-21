using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public interface IKnowledgeNavigationService
  {
    UniTask OpenIndexAsync(CancellationToken cancellationToken = default);
    UniTask OpenEntryAsync(KnowledgeId id, string sectionId = null, CancellationToken cancellationToken = default);
    UniTask OpenCategoryAsync(string category, CancellationToken cancellationToken = default);
    UniTask OpenCollectionAsync(KnowledgeId id, CancellationToken cancellationToken = default);
  }

  public sealed class KnowledgeNavigationService : IKnowledgeNavigationService, IKnowledgeReaderService
  {
    private readonly INavigationService navigation;
    private readonly KnowledgeBrowserView template;
    private readonly ECanvasType canvas;
    private readonly SemaphoreSlim openLock = new(1, 1);

    public KnowledgeNavigationService(INavigationService navigation, KnowledgeBrowserView template,
      ECanvasType canvas = ECanvasType.Overlay)
    {
      this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
      this.template = template != null ? template : throw new ArgumentNullException(nameof(template));
      this.canvas = canvas == ECanvasType.None ? throw new ArgumentOutOfRangeException(nameof(canvas)) : canvas;
    }

    public UniTask OpenIndexAsync(CancellationToken cancellationToken = default) =>
      OpenAsync(KnowledgeRoute.Index, cancellationToken);

    public UniTask OpenEntryAsync(KnowledgeId id, string sectionId = null, CancellationToken cancellationToken = default) =>
      OpenAsync(KnowledgeRoute.Entry(id, sectionId), cancellationToken);

    public UniTask OpenCategoryAsync(string category, CancellationToken cancellationToken = default) =>
      OpenAsync(KnowledgeRoute.Category(category), cancellationToken);

    public UniTask OpenCollectionAsync(KnowledgeId id, CancellationToken cancellationToken = default) =>
      OpenAsync(KnowledgeRoute.Collection(id), cancellationToken);

    public UniTask OpenReaderAsync(KnowledgeId id, KnowledgeReadingMode mode, string sectionId = null,
      CancellationToken cancellationToken = default) =>
      OpenAsync(KnowledgeRoute.Entry(id, sectionId, mode), cancellationToken);

    private async UniTask OpenAsync(KnowledgeRoute route, CancellationToken cancellationToken)
    {
      await openLock.WaitAsync(cancellationToken);
      try
      {
        await UniTask.SwitchToMainThread(cancellationToken);
        if (navigation.TryPeek(canvas, out var top) && top is KnowledgeBrowserView browser && browser != null)
        {
          browser.Open(route);
          return;
        }

        var origin = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        // Navigation commits the push before it yields. Finish attaching the view after that point
        // so late cancellation cannot leave a pushed browser with no route or close action.
        var view = await navigation.PushAsync(canvas, template);
        if (view == null) return;
        try
        {
          view.Attach(route, origin, () => navigation.PopAsync(canvas));
        }
        catch
        {
          await navigation.PopAsync(canvas);
          throw;
        }
      }
      finally
      {
        openLock.Release();
      }
    }
  }
}
