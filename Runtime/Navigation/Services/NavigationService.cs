// Navigation/Services/NavigationService.cs

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Views;
using MToolKit.Runtime.UI;
using R3;
using Serilog;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VContainer;
using VContainer.Unity;
using Object = UnityEngine.Object;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;


namespace MToolKit.Runtime.Navigation.Services
{
  public class NavigationService : INavigationService, IScreenInputScope, IDisposable
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<NavigationService>().ForFeature("Navigation.Services"));
    private static ILogger log => logLazy.Value ?? Logger.None;
    private readonly IObjectResolver container;
    private readonly Dictionary<ECanvasType, Stack<IView>> stacks;
    private readonly Dictionary<ECanvasType, Transform> canvases;
    private readonly List<NavigationScreenInput> sceneViews = new();
    private readonly NativeNavigationFocus navigationFocus = new();
    private NavigationScreenInput currentInput;
    private NavigationScreenInput focusedNonmodalView;
    private NavigationScreenInput pointerPressOwner;
    private InputSystemUIInputModule pointerModule;
    private ButtonControl pointerContact;
    private int pointerId;
    private IDisposable gameplaySuppression;
    private NativeUiInputBoundary fallbackBoundary;
    private InputSystemUIInputModule fallbackModule;
    private bool disposed;

    public NavigationService(IObjectResolver container, Dictionary<ECanvasType, Transform> canvases)
    {
      this.container = container;
      this.canvases = canvases;
      stacks = new Dictionary<ECanvasType, Stack<IView>>();
      navigationFocus.PointerContactChanged += OnPointerContactChanged;

      foreach (ECanvasType type in Enum.GetValues(typeof(ECanvasType)))
        stacks[type] = new Stack<IView>();
    }

    /// <summary>Reports the current input owner and selection without changing either.</summary>
    public NavigationFocusState Focus => navigationFocus.State;

    /// <summary>Returns open navigation scopes in stack order within each canvas.</summary>
    public IReadOnlyList<NavigationFocusState> GetOpenFocusScopes()
    {
      var result = new List<NavigationFocusState>();
      foreach (var pair in stacks)
        foreach (var entry in pair.Value)
          if (entry is View view && view != null && view.TryGetComponent(out NavigationScreenInput scope))
            result.Add(navigationFocus.Inspect(scope));
      foreach (var scope in sceneViews)
        if (scope != null && scope.Eligible)
          result.Add(navigationFocus.Inspect(scope));
      return result;
    }

    /// <summary>
    /// Attaches a scene-owned view to the same focus and input routing as stacked views.
    /// Stacked views take precedence. Dispose when the scene closes the view.
    /// </summary>
    public IDisposable RegisterSceneView(View view)
      => RegisterSceneView(view, nonmodal: false);

    /// <summary>Registers a scene window that takes navigation input when explicitly focused or clicked.</summary>
    public IDisposable RegisterNonmodalFocus(View view)
      => RegisterSceneView(view, nonmodal: true);

    /// <summary>Focuses an open scene window in response to a navigation command.</summary>
    public bool FocusNonmodalView(View view)
    {
      if (disposed || view == null || IsExclusive(currentInput) ||
          !view.TryGetComponent(out NavigationScreenInput input) || !input.IsNonmodal ||
          !sceneViews.Contains(input) || !input.Eligible) return false;
      focusedNonmodalView = input;
      RefreshScreenInput();
      navigationFocus.RequestNavigationFocus(view);
      return true;
    }

    private IDisposable RegisterSceneView(View view, bool nonmodal)
    {
      if (disposed) throw new ObjectDisposedException(nameof(NavigationService));
      if (view == null) throw new ArgumentNullException(nameof(view));
      if (!view.TryGetComponent(out NavigationScreenInput input))
        input = view.gameObject.AddComponent<NavigationScreenInput>();
      else if (input.IsBound)
        throw new InvalidOperationException($"View '{view.name}' already participates in navigation.");

      view.BindSceneNavigation(this);
      input.Bind(this, nonmodal);
      sceneViews.Add(input);
      if (nonmodal) navigationFocus.Observe();
      ScrollIntoViewOnSelect.Install(view.transform);
      RefreshScreenInput();
      return Disposable.Create(() =>
      {
        if (!sceneViews.Remove(input)) return;
        if (ReferenceEquals(focusedNonmodalView, input)) focusedNonmodalView = null;
        RefreshScreenInput();
        if (input != null) input.Unbind();
      });
    }

    internal void NotifyNavigationTargetsChanged(View view) => navigationFocus.Invalidate(view);
    internal void RequestNavigationFocus(View view) => navigationFocus.RequestNavigationFocus(view);

    internal GameObject GetNavigationSelection(View view) =>
      view.TryGetComponent(out NavigationScreenInput scope) && scope.IsBound
        ? navigationFocus.GetSelection(scope)
        : null;

    public async UniTask<T> PushAsync<T>(ECanvasType canvasType, T prefab, CancellationToken token = default)
      where T : View
    {
      using var inputTransition = BeginInputTransition();
      // A pushed view can only render if its canvas GameObject is active. Some canvases
      // (e.g. the Overlay canvas) sit dormant during gameplay and must wake when a modal
      // is pushed onto them. Activation only — never deactivate here (other canvas types
      // share this path and may be expected to stay active when their stack is empty).
      var canvasGo = canvases[canvasType]?.gameObject;
      if (canvasGo != null && !canvasGo.activeSelf) canvasGo.SetActive(true);

      var stack = stacks[canvasType];
      bool stagedModal = prefab is ModalView;
      TryGetTop(stack, out var previous);

      string targetName = prefab.name.Replace("(Clone)", "");

      // --- 1) Search the stack for an existing view with same prefab name ---
      // Iterate stack directly to avoid ToArray() allocation in hot path
      // Stack enumerator iterates top-to-bottom (LIFO), which matches ToArray() behavior
      T foundView = null;

      foreach (var item in stack)
      {
        if (item is T candidate && candidate != null)
        {
          string candidateName = candidate.gameObject.name.Replace("(Clone)", "");
          if (candidateName == targetName)
          {
            foundView = candidate;
            break;
          }
        }
      }

      // Existing views keep their state when they move within the stack.
      if (foundView != null)
      {
        token.ThrowIfCancellationRequested();
        if (previous != null && previous != foundView)
        {
          Cover(previous);
          var above = new Stack<IView>();
          while (TryGetTop(stack, out var item) && item != foundView)
            above.Push(stack.Pop());
          if (stack.Count > 0) stack.Pop();
          while (above.Count > 0) stack.Push(above.Pop());
          stack.Push(foundView);
        }
        foundView.Show();
        RefreshScreenInput();
        return foundView;
      }

      GameObject staging = null;
      T newView = null;
      NativeFocusViewLifetime focusLifetime = null;
      bool placed = false;
      try
      {
        var parent = canvases[canvasType];
        if (stagedModal)
        {
          token.ThrowIfCancellationRequested();
          // Keep the clone inactive and retain its identity before injection.
          // A failed injection must never activate an untracked popup.
          staging = new GameObject("Pending modal placement");
          staging.SetActive(false);
          staging.transform.SetParent(parent, false);
          newView = Object.Instantiate(prefab, staging.transform, false);
        }
        else newView = container.Instantiate(prefab, parent);

        newView.name = newView.name.Replace("(Clone)", "");
        container.InjectGameObject(newView.gameObject);
        ScrollIntoViewOnSelect.Install(newView.transform);
        // Install focus before Show can select a native text field.
        if (container.TryResolve<INativeFocusViewInstaller>(out var focusInstaller))
        {
          var focusScope = focusInstaller.Install(newView.transform);
          try
          {
            focusLifetime = newView.gameObject.AddComponent<NativeFocusViewLifetime>();
            focusLifetime.Bind(focusScope);
          }
          catch
          {
            focusScope.Dispose();
            throw;
          }
        }

        if (stagedModal)
        {
          token.ThrowIfCancellationRequested();
          newView.gameObject.SetActive(false);
          newView.transform.SetParent(parent, false);
        }
        // A covered view remains in the stack. Hide retires self-destructing views.
        if (TryGetTop(stack, out var covered)) Cover(covered);
        stack.Push(newView);
        placed = true;
        if (newView is not InterstitialAlertView)
          newView.gameObject.AddComponent<NavigationScreenInput>().Bind(this);
        RefreshScreenInput();
        newView.Show();
        RefreshScreenInput();
        await UniTask.Yield(token);
        return newView;
      }
      catch when (stagedModal)
      {
        focusLifetime?.Retire();
        if (placed) RetireFailedModal(canvasType, newView);
        else if (newView != null) Object.Destroy(newView.gameObject);
        throw;
      }
      finally
      {
        if (staging != null) Object.Destroy(staging);
      }
    }

    internal void RetireFailedModal(ECanvasType canvasType, View modal)
    {
      using var inputTransition = BeginInputTransition();
      var stack = stacks[canvasType];
      var views = stack.ToArray();
      int index = Array.FindIndex(views, view => ReferenceEquals(view, modal));
      if (index < 0) return;

      stack.Clear();
      for (int i = views.Length - 1; i >= 0; i--)
        if (i != index) stack.Push(views[i]);

      // Deactivate before Unity's deferred destroy so no visible frame or
      // input callback escapes once the opening lease is released.
      if (modal != null)
      {
        modal.gameObject.SetActive(false);
        Object.Destroy(modal.gameObject);
      }

      // A newer popup is unaffected. Recheck the stack after deactivation,
      // because retiring a view can synchronously change navigation.
      if (index == 0 && views.Length > 1 && stack.Count > 0 &&
          ReferenceEquals(stack.Peek(), views[1]) && views[1] is View next && next != null)
        next.Show();
      RefreshScreenInput();
    }

    public async UniTask PopAsync(ECanvasType canvasType, CancellationToken token = default)
    {
      log.ForMethod().Debug("PopAsync called for canvas: {0}", canvasType);

      var stack = stacks[canvasType];
      if (!TryGetTop(stack, out var closing))
      {
        log.ForMethod().Warning("Stack is empty for canvas: {0}", canvasType);
        return;
      }

      using var inputTransition = BeginInputTransition();
      stack.Pop();
      closing.Hide();
      if (TryGetTop(stack, out var next)) next.Show();

      RefreshScreenInput();
      await UniTask.Yield();
    }

    public async UniTask ClearStackAsync(ECanvasType canvasType, CancellationToken token = default)
    {
      while (TryGetTop(stacks[canvasType], out _))
        await PopAsync(canvasType, token);
    }

    public bool TryPeek(ECanvasType canvasType, out IView view)
    {
      bool found = TryGetTop(stacks[canvasType], out var top);
      view = top;
      return found;
    }

    private static bool TryGetTop(Stack<IView> stack, out View view)
    {
      while (stack.Count > 0)
      {
        if (stack.Peek() is View live && live != null)
        {
          view = live;
          return true;
        }
        stack.Pop();
      }
      view = null;
      return false;
    }

    private void Cover(View view)
    {
      var events = EventSystem.current;
      if (events != null) navigationFocus.RememberCurrent(events.currentSelectedGameObject);
      view.gameObject.SetActive(false);
    }

    /// <summary>
    ///   Remove an entry from the stack
    /// </summary>
    /// <param name="canvas"></param>
    /// <param name="view"></param>
    public void Cleanup(ECanvasType canvas, View view)
    {
      if (view == null || view.gameObject == null) return;

      if (view.SelfDestruct)
      {
        if (view.TryGetComponent(out NavigationScreenInput input)) input.Retire();
        view.gameObject.SetActive(false);
        Object.Destroy(view.gameObject);
      }
      else
        view.gameObject.SetActive(false);
    }

    public bool CanReceiveScreenInput(View view)
      => view.TryGetComponent(out NavigationScreenInput input) ? ReferenceEquals(input, currentInput) : currentInput == null;

    private IDisposable BeginInputTransition()
    {
      var events = EventSystem.current;
      if (disposed || currentInput == null || events == null ||
          events.currentInputModule is not InputSystemUIInputModule module) return null;
      if (NativeUiInputBoundary.TryGet(events, out var boundary))
        return boundary.AcquireNavigationOwnership();
      if (fallbackBoundary == null || fallbackModule != module)
      {
        fallbackBoundary?.Dispose();
        fallbackModule = module;
        fallbackBoundary = NativeUiInputBoundary.ForExistingBindings(events, module);
      }
      return fallbackBoundary.AcquireNavigationOwnership();
    }

    internal void RefreshScreenInput(bool restoreSelection = true)
    {
      if (disposed) return;
      var previousInput = currentInput;
      var next = FindScreenInput();
      bool exclusive = IsExclusive(next);
      foreach (var input in sceneViews)
        if (input != null && input.IsNonmodal && input != previousInput && input != next)
          input.SetFocused(false, exclusive);
      if (ReferenceEquals(previousInput, next))
      {
        navigationFocus.Invalidate(next != null ? next.View : null);
        return;
      }

      using var inputTransition = BeginInputTransition();
      var events = EventSystem.current;
      var selected = events != null ? events.currentSelectedGameObject : null;
      bool previousHadSelection = previousInput != null && selected != null &&
                                   selected.transform.IsChildOf(previousInput.transform);
      if (previousHadSelection) navigationFocus.RememberCurrent(selected);
      currentInput = next;
      if (previousInput != null) previousInput.SetFocused(false, !previousInput.IsNonmodal || exclusive);
      if (next != null)
      {
        next.SetFocused(true);
        if (gameplaySuppression == null && container.TryResolve<IInputActionSource>(out var source) &&
            source is IInputOwnershipSource owned)
          gameplaySuppression = owned.Ownership.AcquireModal();
      }
      else
      {
        gameplaySuppression?.Dispose();
        gameplaySuppression = null;
      }

      navigationFocus.ChangeOwner(next, restoreSelection && (next == null || !next.IsNonmodal ||
        navigationFocus.IsNavigating));
      if (events == null || events.alreadySelecting) return;
      var currentSelection = events.currentSelectedGameObject;
      bool hasNextSelection = currentSelection != null && next != null &&
                              currentSelection.transform.IsChildOf(next.transform);
      if (hasNextSelection && currentSelection == selected) return;
      if (!hasNextSelection && currentSelection != null && (previousHadSelection || next != null))
        events.SetSelectedGameObject(null);
    }

    private NavigationScreenInput FindScreenInput()
    {
      NavigationScreenInput next = null;
      int highestLayer = int.MinValue;
      int highestOrder = int.MinValue;
      foreach (var pair in stacks)
      {
        foreach (var item in pair.Value)
        {
          if (item is not View view || view == null || !view.isActiveAndEnabled ||
              !view.TryGetComponent(out NavigationScreenInput input) || !input.Eligible) continue;
          var canvas = canvases.TryGetValue(pair.Key, out var root) && root != null
            ? root.GetComponentInParent<Canvas>() : null;
          int layer = canvas != null ? SortingLayer.GetLayerValueFromID(canvas.sortingLayerID) : 0;
          int order = canvas != null ? canvas.sortingOrder : (int)pair.Key;
          if (layer > highestLayer || (layer == highestLayer && order >= highestOrder))
          {
            next = input;
            highestLayer = layer;
            highestOrder = order;
          }
          break;
        }
      }
      if (next == null)
        for (int index = sceneViews.Count - 1; index >= 0; index--)
        {
          var input = sceneViews[index];
          if (input != null && !input.IsNonmodal && input.Eligible && input.View.isActiveAndEnabled)
            return input;
        }
      if (next != null) return next;
      if (focusedNonmodalView != null && focusedNonmodalView.Eligible && focusedNonmodalView.View.isActiveAndEnabled)
        return focusedNonmodalView;
      focusedNonmodalView = null;
      return null;
    }

    private static bool IsExclusive(NavigationScreenInput input) => input != null && !input.IsNonmodal;

    private void OnPointerContactChanged(InputSystemUIInputModule module, ButtonControl contact)
    {
      if (disposed || IsExclusive(currentInput) || !sceneViews.Exists(input => input != null && input.IsNonmodal))
        return;
      if (contact.isPressed)
      {
        ClearPointerContact();
        pointerContact = contact;
        pointerModule = module;
        pointerPressOwner = currentInput;
        pointerId = contact.parent is TouchControl touch ? touch.touchId.ReadValue() : contact.device.deviceId;
      }
      else if (ReferenceEquals(pointerContact, contact))
      {
        // Wait until native UI has processed the gesture while gameplay is still fenced.
        Canvas.willRenderCanvases -= FinishPointerContact;
        Canvas.willRenderCanvases += FinishPointerContact;
      }
    }

    private void FinishPointerContact()
    {
      var module = pointerModule;
      var ownerAtPress = pointerPressOwner;
      int device = pointerId;
      ClearPointerContact();
      if (module == null || !ReferenceEquals(ownerAtPress, currentInput) || IsExclusive(currentInput)) return;
      var hit = module.GetLastRaycastResult(device).gameObject;
      var scope = hit != null ? hit.GetComponentInParent<NavigationScreenInput>() : null;
      if (scope == focusedNonmodalView) return;
      focusedNonmodalView = scope != null && scope.IsNonmodal && scope.Eligible && sceneViews.Contains(scope)
        ? scope
        : null;
      RefreshScreenInput(restoreSelection: false);
    }

    private void ClearPointerContact()
    {
      Canvas.willRenderCanvases -= FinishPointerContact;
      pointerContact = null;
      pointerModule = null;
      pointerPressOwner = null;
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      ClearPointerContact();
      navigationFocus.PointerContactChanged -= OnPointerContactChanged;
      navigationFocus.Dispose();
      foreach (var input in sceneViews)
        if (input != null)
          input.Unbind();
      sceneViews.Clear();
      gameplaySuppression?.Dispose();
      gameplaySuppression = null;
      fallbackBoundary?.Dispose();
      fallbackBoundary = null;
      fallbackModule = null;
      currentInput = null;
    }
  }

  // A separate lifetime also sees canvas activation and deactivation from Unity and other owners.
  internal sealed class NavigationScreenInput : MonoBehaviour
  {
    private NavigationService owner;
    private CanvasGroup inputGate;
    private bool suppressingInput;
    private bool restoreEnabled;
    private bool restoreInteractable;
    private bool restoreBlocksRaycasts;
    private bool retired;
    private bool focused;
    private View view;
    internal View View => view;
    internal GameObject Selection { get; set; }
    internal bool Eligible => !retired && isActiveAndEnabled;
    internal bool IsBound => owner != null;
    internal bool IsNonmodal { get; private set; }

    internal void Bind(NavigationService service, bool nonmodal = false)
    {
      owner = service;
      retired = false;
      IsNonmodal = nonmodal;
      view = GetComponent<View>();
      if (!TryGetComponent(out inputGate)) inputGate = gameObject.AddComponent<CanvasGroup>();
      SetFocused(false, !nonmodal);
    }

    internal void SetFocused(bool value, bool blockPointer = true)
    {
      if (!value && blockPointer && !suppressingInput)
      {
        restoreEnabled = inputGate.enabled;
        restoreInteractable = inputGate.interactable;
        restoreBlocksRaycasts = inputGate.blocksRaycasts;
        suppressingInput = true;
        inputGate.interactable = false;
        inputGate.blocksRaycasts = false;
        inputGate.enabled = true;
      }
      else if (value || !blockPointer) RestoreInputGate();
      if (focused == value) return;
      focused = value;
      view.NotifyScreenInputChanged(value);
    }

    internal void Retire()
    {
      retired = true;
      SetFocused(false);
      owner.RefreshScreenInput();
    }

    internal void Unbind()
    {
      owner = null;
      SetFocused(false);
      RestoreInputGate();
      Selection = null;
      if (view != null) view.BindSceneNavigation(null);
    }

    private void RestoreInputGate()
    {
      if (!suppressingInput) return;
      suppressingInput = false;
      inputGate.enabled = restoreEnabled;
      inputGate.interactable = restoreInteractable;
      inputGate.blocksRaycasts = restoreBlocksRaycasts;
    }

    private void OnEnable() => owner?.RefreshScreenInput();
    private void OnDisable() => owner?.RefreshScreenInput();
    private void OnTransformChildrenChanged() => owner?.NotifyNavigationTargetsChanged(view);
  }
}
