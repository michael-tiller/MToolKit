using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Navigation.DataStructures;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Events;
using MToolKit.Runtime.Navigation.Views;
using MToolKit.Runtime.Settings.Enums;
using UnityEngine.Events;

namespace MToolKit.Runtime.Navigation.Interfaces
{
  public interface IModalService
  {
    /// <summary>
    /// Spawn a <see cref="ModalView"/> (or subclass) on the overlay canvas.
    /// <paramref name="postInit"/> runs after <c>Initialize</c> and lets callers do type-specific
    /// setup (e.g., populating a scroll-list body) without leaking subclass-specific parameters
    /// into the interface. Keep the hook synchronous and side-effect-light — the modal is already
    /// pushed onto the navigation stack by the time it runs.
    /// </summary>
    UniTask CreateModalView<T>(
      CancellationToken token,
      string modalName,
      string title,
      string message,
      EModalButtonType type1,
      string text1,
      UnityAction action1,
      EModalButtonType type2 = EModalButtonType.None,
      string text2 = null,
      UnityAction action2 = null,
      EModalButtonType type3 = EModalButtonType.None,
      string text3 = null,
      UnityAction action3 = null,
      Action<T> postInit = null,
      ECanvasType canvasType = ECanvasType.None)
      where T : ModalView;

    /// <summary>
    /// Pop the top view off the given canvas stack. Modal dismissal must go through the SAME
    /// service that pushed the modal — scene scopes may register a no-op INavigationService,
    /// so callers that only hold IModalService use this instead.
    /// </summary>
    UniTask PopAsync(ECanvasType canvasType, CancellationToken token);

    UniTask CreateTimedModalView(
      CancellationToken token,
      string modalName,
      string title,
      string message,
      EModalButtonType type1,
      string text1,
      UnityAction action1,
      float timeout,
      UnityAction timeoutCallback,
      EModalButtonType type2 = EModalButtonType.None,
      string text2 = null,
      UnityAction action2 = null,
      EModalButtonType type3 = EModalButtonType.None,
      string text3 = null,
      UnityAction action3 = null,
      ECanvasType canvasType = ECanvasType.None);

    public void OnInterstitialAlertRequest(InterstitialAlertRequestMessage msg, CancellationToken token);
  }

  /// <summary>Optional timed-modal capability with an exact instance handoff after initialization.</summary>
  public interface ITimedModalInitializationService
  {
    UniTask CreateTimedModalView(CancellationToken token, string modalName, string title, string message,
      ModalButtonConfig button1, float timeout, UnityAction timeoutCallback, Action<TimedModalView> postInit,
      ModalButtonConfig button2 = default, ModalButtonConfig button3 = default,
      ECanvasType canvasType = ECanvasType.None);
  }
}
