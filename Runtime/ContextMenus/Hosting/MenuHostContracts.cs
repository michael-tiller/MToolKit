using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Presentation;
using MToolKit.Runtime.Input.Contexts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.ContextMenus.Hosting
{
  public sealed class MenuOpenRequest
  {
    public MenuOpenRequest(IReadOnlyList<MenuAction> actions, MenuContext context, Canvas canvas,
      Vector2 screenPosition, string profileName = null, MenuProfile profile = null,
      IEnumerable<InputAction> gameplayActions = null, bool activationHeld = false,
      Func<MenuLabel, string> labelResolver = null, MenuAnchorPolicy? anchorOverride = null,
      Func<bool> backInputAllowed = null, IInputContextLease openingOwner = null,
      InputGestureId openingGesture = default, Action<bool> gestureTransferResult = null,
      MenuWheelGroup wheelGroup = null, InputDevice openingDevice = null,
      InputAction openingAction = null, InputControl openingControl = null)
    {
      WheelGroup = wheelGroup;
      if (wheelGroup != null)
        Actions = wheelGroup.Wheels[wheelGroup.InitialIndex].Actions;
      else
      {
        if (actions == null) throw new ArgumentNullException(nameof(actions));
        var snapshot = new MenuAction[actions.Count];
        for (int i = 0; i < snapshot.Length; i++) snapshot[i] = actions[i];
        Actions = Array.AsReadOnly(snapshot);
      }
      Context = context ?? throw new ArgumentNullException(nameof(context));
      Canvas = canvas != null ? canvas.rootCanvas : throw new ArgumentNullException(nameof(canvas));
      ScreenPosition = screenPosition; ProfileName = profileName; Profile = profile;
      GameplayActions = gameplayActions; ActivationHeld = activationHeld; LabelResolver = labelResolver;
      AnchorOverride = anchorOverride; BackInputAllowed = backInputAllowed;
      OpeningOwner = openingOwner; OpeningGesture = openingGesture;
      OpeningControl = openingControl; OpeningAction = openingAction;
      OpeningDevice = openingControl?.device ?? openingDevice;
      this.gestureTransferResult = gestureTransferResult;
    }
    public IReadOnlyList<MenuAction> Actions { get; }
    public MenuWheelGroup WheelGroup { get; }
    public MenuContext Context { get; }
    public Canvas Canvas { get; }
    public Vector2 ScreenPosition { get; }
    public string ProfileName { get; }
    public MenuProfile Profile { get; }
    public IEnumerable<InputAction> GameplayActions { get; }
    public bool ActivationHeld { get; }
    public Func<MenuLabel, string> LabelResolver { get; }
    public MenuAnchorPolicy? AnchorOverride { get; }
    public Func<bool> BackInputAllowed { get; }
    /// <summary>An optional external control that retains the current selection while handling pointer input.</summary>
    public RectTransform SelectionPreservingControl { get; set; }
    public IInputContextLease OpeningOwner { get; }
    public InputGestureId OpeningGesture { get; }
    /// <summary>The device that initiated the request, used to resolve authored input overrides for this session.</summary>
    public InputDevice OpeningDevice { get; }
    /// <summary>The runtime action that initiated a held open request.</summary>
    public InputAction OpeningAction { get; }
    /// <summary>The physical control that initiated the gesture and owns the resulting release.</summary>
    public InputControl OpeningControl { get; }
    private Action<bool> gestureTransferResult;
    internal void ReportGestureTransfer(bool accepted)
    {
      var callback = gestureTransferResult; gestureTransferResult = null;
      callback?.Invoke(accepted);
    }
  }

  public interface IContextMenuHostService : IDisposable
  {
    bool IsOpen { get; }
    MenuSession Session { get; }
    IContextMenuPresenter Presenter { get; }
    UniTask OpenAsync(MenuOpenRequest request, CancellationToken cancellationToken = default);
    UniTask PrewarmAsync(MenuProfile profile, CancellationToken cancellationToken = default);
    void Close();
  }

}
