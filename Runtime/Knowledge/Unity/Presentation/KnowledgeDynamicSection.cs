using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public interface IKnowledgeDynamicResolver
  {
    string Key { get; }
    event Action Invalidated;
    UniTask RenderAsync(KnowledgeDynamicRequest request, KnowledgeRenderContext context);
  }

  public readonly struct KnowledgeDynamicRequest
  {
    internal KnowledgeDynamicRequest(KnowledgeId entryId, string sectionId, IReadOnlyDictionary<string, string> parameters)
    {
      EntryId = entryId;
      SectionId = sectionId;
      Parameters = parameters;
    }

    public KnowledgeId EntryId { get; }
    public string SectionId { get; }
    public IReadOnlyDictionary<string, string> Parameters { get; }
  }

  internal sealed class DynamicSectionRenderer : IKnowledgeSectionRenderer
  {
    private readonly Dictionary<string, IKnowledgeDynamicResolver> resolvers =
      new Dictionary<string, IKnowledgeDynamicResolver>(StringComparer.Ordinal);

    public DynamicSectionRenderer(IEnumerable<IKnowledgeDynamicResolver> extensions)
    {
      if (extensions == null) return;
      foreach (var resolver in extensions)
      {
        if (resolver == null || string.IsNullOrWhiteSpace(resolver.Key) || !resolvers.TryAdd(resolver.Key, resolver))
          throw new ArgumentException("Each dynamic knowledge resolver needs a unique key.", nameof(extensions));
      }
    }

    public string Kind => "dynamic";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      if (!resolvers.TryGetValue(section.Resource, out var resolver))
      {
        context.Text(context.Localize("knowledge.resolver-missing", "No resolver is registered for this section.") +
          " " + section.Resource, KnowledgeTextStyle.Secondary);
        return;
      }

      IReadOnlyDictionary<string, string> parameters;
      try { parameters = KnowledgeSectionPayload.ParseParameters(section.Content); }
      catch (KnowledgePayloadException error)
      {
        context.Text(error.Message, KnowledgeTextStyle.Secondary);
        return;
      }

      var request = new KnowledgeDynamicRequest(context.EntryId, section.Id, parameters);
      var region = context.Region("Dynamic content");
      void Refresh() => ResolveAsync(resolver, request, context, region).Forget(Debug.LogException);
      resolver.Invalidated += Refresh;
      context.OnDispose(() => resolver.Invalidated -= Refresh);
      Refresh();
    }

    private static async UniTask ResolveAsync(IKnowledgeDynamicResolver resolver, KnowledgeDynamicRequest request,
      KnowledgeRenderContext context, KnowledgeRenderRegion region)
    {
      await UniTask.SwitchToMainThread();
      if (context.Token.IsCancellationRequested) return;
      var focus = context.CaptureFocus();
      var target = region.Replace();
      try
      {
        await resolver.RenderAsync(request, target);
      }
      catch (OperationCanceledException) when (target.Token.IsCancellationRequested)
      {
        return;
      }
      catch (Exception error)
      {
        await UniTask.SwitchToMainThread();
        if (target.Token.IsCancellationRequested) return;
        target = region.Replace();
        target.Text(target.Localize("knowledge.dynamic-unavailable", "This section is unavailable."),
          KnowledgeTextStyle.Secondary);
        Debug.LogWarning($"Knowledge resolver '{resolver.Key}' failed for '{request.EntryId}#{request.SectionId}': {error.Message}");
      }

      await UniTask.SwitchToMainThread();
      if (!target.Token.IsCancellationRequested) target.RefreshLayout(focus);
    }
  }
}
