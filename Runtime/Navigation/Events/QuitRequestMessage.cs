// MessageBus/Messages/QuitRequestMessage.cs

using System;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Views;

namespace MToolKit.Runtime.Navigation.Events
{
  public readonly struct QuitRequestMessage : INavigationMessage
  {
    public QuitRequestMessage(Action<ModalView> postInit) => PostInit = postInit;

    public Action<ModalView> PostInit { get; }
  }
}
