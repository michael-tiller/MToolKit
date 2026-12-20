using System;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Navigation.Views;
using MToolKit.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using SelectableNavigation = UnityEngine.UI.Navigation;

namespace MToolKit.Runtime.Navigation.Services
{
  /// <summary>Read-only focus information for the navigation stack's current input owner.</summary>
  public readonly struct NavigationFocusState
  {
    internal NavigationFocusState(View owner, GameObject selected, GameObject remembered,
      GameObject recoveryTarget, bool navigating, bool isInputOwner)
    {
      Owner = owner;
      Selected = selected;
      Remembered = remembered;
      RecoveryTarget = recoveryTarget;
      IsNavigating = navigating;
      IsInputOwner = isInputOwner;
    }

    public View Owner { get; }
    public GameObject Selected { get; }
    public GameObject Remembered { get; }
    public GameObject RecoveryTarget { get; }
    public Selectable Default => Owner != null ? Owner.DefaultNavigationTarget : null;
    public bool IsNavigating { get; }
    public bool IsInputOwner { get; }
  }

  internal sealed class NativeNavigationFocus : IDisposable
  {
    private NavigationScreenInput owner;
    private NavigationFocusSelectionRelay watchedSelection;
    private InputAction deferredSubmit;
    private bool navigating;
    private bool observing;
    private bool pending;
    private bool restoring;

    internal event Action<InputSystemUIInputModule, ButtonControl> PointerContactChanged;

    internal NavigationFocusState State => Inspect(owner);
    internal bool IsNavigating => navigating;

    internal GameObject GetSelection(NavigationScreenInput scope)
    {
      var current = ReferenceEquals(owner, scope) && EventSystem.current != null
        ? EventSystem.current.currentSelectedGameObject
        : null;
      if (IsEligible(current))
      {
        Remember(current);
        return current;
      }
      return scope.Selection;
    }

    internal NavigationFocusState Inspect(NavigationScreenInput scope)
    {
      if (scope == null) return default;
      bool focused = ReferenceEquals(owner, scope);
      var selected = focused && EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
      if (!IsEligible(selected)) selected = null;
      GameObject recovery = focused && selected == null && CanRecover ? ResolveReplacement() : null;
      return new NavigationFocusState(scope.View, selected, scope.Selection, recovery, navigating, focused);
    }

    private bool CanRecover => owner != null && owner.Eligible &&
      (owner.View is not ModalView modal || modal.NavigationInitialized);

    internal void ChangeOwner(NavigationScreenInput next, bool restoreSelection)
    {
      if (ReferenceEquals(owner, next)) return;
      Watch(null);
      ClearDeferredSubmit();
      owner = next;
      restoring = next != null && restoreSelection;
      if (next != null) Observe();
      Invalidate(next != null ? next.View : null);
    }

    internal void Observe()
    {
      if (observing) return;
      InputSystem.onActionChange += OnActionChange;
      NativeUiInputBoundary.NavigationResumed += OnNavigationResumed;
      observing = true;
    }

    internal void Invalidate(View view)
    {
      if (owner == null || !ReferenceEquals(owner.View, view) || pending) return;
      // The queued callback sees the completed selection or hierarchy change.
      Canvas.willRenderCanvases += SynchronizeSelection;
      pending = true;
    }

    internal void RequestNavigationFocus(View view)
    {
      if (owner == null || !ReferenceEquals(owner.View, view)) return;
      navigating = true;
      Invalidate(view);
    }

    private void SynchronizeSelection()
    {
      Canvas.willRenderCanvases -= SynchronizeSelection;
      pending = false;
      var events = EventSystem.current;
      if (owner == null || events == null) return;
      if (events.alreadySelecting)
      {
        Invalidate(owner.View);
        return;
      }
      if (IsEligible(events.currentSelectedGameObject))
      {
        restoring = false;
        Remember(events.currentSelectedGameObject);
        return;
      }
      if (!events.sendNavigationEvents || !owner.Eligible || deferredSubmit != null ||
          IsEditingText(events.currentSelectedGameObject))
        return;

      GameObject replacement = restoring && IsEligible(owner.Selection) ? owner.Selection : null;
      restoring = false;
      if (replacement == null && navigating && CanRecover)
        replacement = ResolveReplacement();
      if (replacement != null)
      {
        ScrollIntoViewOnSelect.InstallControl(replacement);
        events.SetSelectedGameObject(replacement);
        if (events.currentSelectedGameObject == replacement) Remember(replacement);
      }
      else if (navigating && events.currentSelectedGameObject != null)
        events.SetSelectedGameObject(null);
    }

    private void OnActionChange(object changed, InputActionChange change)
    {
      if (change is not (InputActionChange.ActionPerformed or InputActionChange.ActionCanceled) ||
          changed is not InputAction action) return;
      var events = EventSystem.current;
      if (events == null || events.currentInputModule is not InputSystemUIInputModule module) return;
      if (action == module.leftClick?.action && action.activeControl is ButtonControl contact)
        PointerContactChanged?.Invoke(module, contact);
      if (change != InputActionChange.ActionPerformed) return;
      if (action == module.point?.action || action == module.leftClick?.action ||
          action == module.rightClick?.action || action == module.middleClick?.action ||
          action == module.scrollWheel?.action || action == module.trackedDevicePosition?.action)
      {
        navigating = false;
        return;
      }

      if (action == module.move?.action)
      {
        if (action.ReadValue<Vector2>().sqrMagnitude < .0001f) return;
      }
      else if (action != module.submit?.action && action != module.cancel?.action) return;

      navigating = true;
      if (owner == null || events.alreadySelecting || !events.sendNavigationEvents) return;
      var selected = events.currentSelectedGameObject;
      if (IsEligible(selected))
      {
        Remember(selected);
        return;
      }
      if (IsEditingText(selected)) return;
      if (selected != null) events.SetSelectedGameObject(null);
      if (action == module.submit?.action && deferredSubmit == null)
      {
        // Canvas layout can run during UI dispatch. Wait for the Submit edge
        // to expire as well as the release before providing an activation target.
        deferredSubmit = action;
        InputSystem.onAfterUpdate += ResumeAfterSubmit;
      }
      Invalidate(owner.View);
    }

    private void ResumeAfterSubmit()
    {
      if (deferredSubmit.IsPressed() || deferredSubmit.WasPerformedThisFrame()) return;
      ClearDeferredSubmit();
      if (owner != null) Invalidate(owner.View);
    }

    private void ClearDeferredSubmit()
    {
      if (deferredSubmit == null) return;
      InputSystem.onAfterUpdate -= ResumeAfterSubmit;
      deferredSubmit = null;
    }

    private void OnNavigationResumed(EventSystem events)
    {
      if (events == EventSystem.current && owner != null)
        Invalidate(owner.View);
    }

    private GameObject ResolveReplacement()
    {
      if (IsEligible(owner.Selection)) return owner.Selection;
      var contextual = owner.View.FindNavigationRecoveryTarget(owner.Selection);
      if (contextual != null && IsEligible(contextual.gameObject)) return contextual.gameObject;
      var authored = owner.View.DefaultNavigationTarget;
      if (authored != null && IsEligible(authored.gameObject)) return authored.gameObject;
      foreach (var target in owner.GetComponentsInChildren<Selectable>(false))
        if (IsEligible(target.gameObject)) return target.gameObject;
      return null;
    }

    private bool IsEligible(GameObject target)
    {
      if (owner == null || target == null || !target.activeInHierarchy ||
          !target.transform.IsChildOf(owner.transform) ||
          !ReferenceEquals(target.GetComponentInParent<NavigationScreenInput>(), owner)) return false;
      if (target.TryGetComponent(out Selectable selectable))
        return selectable.IsActive() && selectable.IsInteractable() &&
          selectable.navigation.mode != SelectableNavigation.Mode.None;
      return target.GetComponent<IMoveHandler>() is Behaviour move && move.isActiveAndEnabled ||
             target.GetComponent<ISubmitHandler>() is Behaviour submit && submit.isActiveAndEnabled;
    }

    private static bool IsEditingText(GameObject target) => target != null &&
      (target.GetComponent<TMP_InputField>() is { isFocused: true } ||
       target.GetComponent<InputField>() is { isFocused: true });

    private void Remember(GameObject selected)
    {
      owner.Selection = selected;
      Watch(selected);
    }

    internal void RememberCurrent(GameObject selected)
    {
      if (IsEligible(selected)) Remember(selected);
    }

    private void Watch(GameObject selected)
    {
      if (watchedSelection != null && watchedSelection.gameObject == selected) return;
      if (watchedSelection != null) watchedSelection.Changed -= OnWatchedSelectionChanged;
      watchedSelection = null;
      if (selected == null) return;
      if (!selected.TryGetComponent(out watchedSelection))
        watchedSelection = selected.AddComponent<NavigationFocusSelectionRelay>();
      watchedSelection.Changed += OnWatchedSelectionChanged;
    }

    private void OnWatchedSelectionChanged() => Invalidate(owner != null ? owner.View : null);

    public void Dispose()
    {
      Watch(null);
      ClearDeferredSubmit();
      Canvas.willRenderCanvases -= SynchronizeSelection;
      if (observing)
      {
        InputSystem.onActionChange -= OnActionChange;
        NativeUiInputBoundary.NavigationResumed -= OnNavigationResumed;
      }
      owner = null;
    }
  }

  [DisallowMultipleComponent]
  internal sealed class NavigationFocusSelectionRelay : MonoBehaviour, IDeselectHandler
  {
    internal event Action Changed;
    public void OnDeselect(BaseEventData _) => Changed?.Invoke();
    private void OnDisable() => Changed?.Invoke();
    private void OnCanvasGroupChanged() => Changed?.Invoke();
  }
}
