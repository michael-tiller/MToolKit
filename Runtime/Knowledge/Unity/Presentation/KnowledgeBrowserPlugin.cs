using MToolKit.Runtime.Core.Abstractions;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using UnityEngine;
using VContainer;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public sealed class KnowledgeBrowserPlugin : AbstractGamePlugin
  {
    [SerializeField] private KnowledgeBrowserView browser = null;
    [SerializeField] private ECanvasType canvas = ECanvasType.Overlay;

    public override void Register(IContainerBuilder builder)
    {
      builder.Register<IKnowledgeNavigationService>(
        resolver => new KnowledgeNavigationService(resolver.Resolve<INavigationService>(), browser, canvas),
        Lifetime.Singleton);
    }
  }
}
