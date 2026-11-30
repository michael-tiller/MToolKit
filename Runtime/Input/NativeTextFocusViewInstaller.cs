using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Installs scoped native text-focus ownership in a view or dynamically-created subtree.</summary>
  public interface INativeFocusViewInstaller
  {
    IDisposable Install(Transform root);
  }

  /// <summary>Connects native text selection to the shared contextual input coordinator.</summary>
  /// <remarks>Call Install again for dynamically-created fields. Each returned scope retires only its own installations.</remarks>
  public sealed class NativeTextFocusViewInstaller : INativeFocusViewInstaller, IDisposable
  {
    private readonly IContextualNativeExclusiveOwnership ownership;
    private readonly Dictionary<NativeTextFocusRelay, int> relays = new Dictionary<NativeTextFocusRelay, int>();
    private readonly List<IInputContextLease> activeLeases = new List<IInputContextLease>();
    private IReadOnlyList<NativeFocusClaim> activeClaims = Array.Empty<NativeFocusClaim>();
    private IInputContextLease activeParent;
    private NativeTextFocusRelay selected;
    private NativeTextFocusRelay activeSelected;
    private EventSystem selectedEndpoint;
    private int selectionGeneration;
    private IDisposable changed;
    private IDisposable navigationFocus;
    private NativeUiInputBoundary focusBoundary;
    private bool refreshing, pending, disposed, observingInput;

    public NativeTextFocusViewInstaller(IContextualInputCoordinator coordinator)
    {
      ownership = coordinator as IContextualNativeExclusiveOwnership
        ?? throw new ArgumentException("The coordinator must support native focus ownership.", nameof(coordinator));
      NativeUiInputBoundary.Created += OnBoundaryCreated;
    }

    private void OnBoundaryCreated(EventSystem endpoint, NativeUiInputBoundary boundary)
    { if (ReferenceEquals(selectedEndpoint, endpoint)) Refresh(); }

    public IDisposable Install(Transform root)
    {
      if (disposed) throw new ObjectDisposedException(nameof(NativeTextFocusViewInstaller));
      if (root == null) throw new ArgumentNullException(nameof(root));
      var installed = new List<NativeTextFocusRelay>();
      try
      {
        foreach (var field in root.GetComponentsInChildren<TMP_InputField>(true)) Add(field, installed);
        foreach (var field in root.GetComponentsInChildren<InputField>(true)) Add(field, installed);
        var endpoint = EventSystem.current;
        if (endpoint != null && endpoint.currentSelectedGameObject != null)
        {
          var relay = endpoint.currentSelectedGameObject.GetComponent<NativeTextFocusRelay>();
          if (relay != null && relays.ContainsKey(relay)) Select(relay, endpoint);
        }
        return new Scope(this, installed);
      }
      catch
      {
        Release(installed);
        throw;
      }
    }

    private void Add(Selectable field, List<NativeTextFocusRelay> installed)
    {
      if (field == null) return;
      var relay = field.GetComponent<NativeTextFocusRelay>();
      if (relay == null) relay = field.gameObject.AddComponent<NativeTextFocusRelay>();
      if (installed.Contains(relay)) return;
      relay.Attach(this, field);
      relays.TryGetValue(relay, out var count);
      relays[relay] = count + 1;
      installed.Add(relay);
    }

    internal void Select(NativeTextFocusRelay relay, EventSystem endpoint)
    {
      if (disposed || relay == null || !relays.ContainsKey(relay) || !relay.IsEligible ||
          endpoint == null || !ReferenceEquals(EventSystem.current, endpoint) ||
          !ReferenceEquals(endpoint.currentSelectedGameObject, relay.gameObject)) return;
      selected = relay;
      selectedEndpoint = endpoint;
      selectionGeneration++;
      if (changed == null) changed = ownership.NativeFocusClaimsChanged.Subscribe(_ => Refresh());
      if (!observingInput)
      {
        InputSystem.onActionChange += OnActionChange;
        InputSystem.onDeviceChange += OnDeviceChange;
        observingInput = true;
      }
      Refresh();
    }

    internal void Deselect(NativeTextFocusRelay relay)
    {
      if (!ReferenceEquals(selected, relay)) return;
      if (selectedEndpoint != null && selectedEndpoint.alreadySelecting)
      {
        // Unity dispatches deselection before selecting the next object. Keep
        // the old ownership until that synchronous transition is complete.
        RetireAfterSelection(relay, selectionGeneration).Forget();
        return;
      }
      StopSelection();
    }

    private async UniTask RetireAfterSelection(NativeTextFocusRelay previous, int generation)
    {
      await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
      if (disposed || generation != selectionGeneration || !ReferenceEquals(selected, previous)) return;
      if (selectedEndpoint == null || !ReferenceEquals(selectedEndpoint.currentSelectedGameObject, previous.gameObject))
        StopSelection();
    }

    private void OnActionChange(object action, InputActionChange change)
    {
      if (change == InputActionChange.BoundControlsChanged) Refresh();
    }
    private void OnDeviceChange(InputDevice device, InputDeviceChange change) => Refresh();

    private void Refresh()
    {
      if (disposed || selected == null || selectedEndpoint == null) return;
      if (refreshing) { pending = true; return; }
      refreshing = true;
      try
      {
        do
        {
          pending = false;
          if (selected == null || !selected.IsEligible || selectedEndpoint == null ||
              !ReferenceEquals(EventSystem.current, selectedEndpoint) ||
              !ReferenceEquals(selectedEndpoint.currentSelectedGameObject, selected.gameObject))
          { StopSelection(); return; }
          if (!ownership.TryFindNativeContextParent(selectedEndpoint, selected.gameObject, out var parent))
          { ClearClaims(); continue; }
          var claims = ownership.CaptureNativeFocusClaims(selectedEndpoint, selected.gameObject, parent);
          if (ReferenceEquals(selected, activeSelected) && ReferenceEquals(parent, activeParent) &&
              SameClaims(claims, activeClaims)) { UpdateNavigationFocus(); continue; }
          var replacement = new List<IInputContextLease>();
          try
          {
            foreach (var claim in claims)
              replacement.Add(ownership.RegisterNativeExclusive(selected, new InputContextId(Guid.NewGuid()),
                int.MaxValue, parent, claim.Role, claim.Action, selectedEndpoint, selected.gameObject, claim.Conflicts));
            // Never yield the menu fence unless every native-exclusive claim
            // for this selected field was acquired successfully.
            UpdateNavigationFocus();
          }
          catch
          {
            foreach (var lease in replacement) lease.Dispose();
            throw;
          }
          var previous = new List<IInputContextLease>(activeLeases);
          activeLeases.Clear(); activeLeases.AddRange(replacement);
          activeClaims = claims; activeParent = parent; activeSelected = selected;
          foreach (var lease in previous) lease.Dispose();
        } while (pending && !disposed);
      }
      finally { refreshing = false; }
    }

    private static bool SameClaims(IReadOnlyList<NativeFocusClaim> left, IReadOnlyList<NativeFocusClaim> right)
    {
      if (left.Count != right.Count) return false;
      foreach (var claim in left)
      {
        bool found = false;
        foreach (var other in right)
        {
          if (!claim.Role.Equals(other.Role) || !ReferenceEquals(claim.Action, other.Action) ||
              claim.Conflicts.Count != other.Conflicts.Count) continue;
          bool same = true;
          foreach (var conflict in claim.Conflicts)
          {
            bool present = false;
            foreach (var otherConflict in other.Conflicts)
              if (ReferenceEquals(conflict.Action, otherConflict.Action)) { present = true; break; }
            if (!present) { same = false; break; }
          }
          if (same) { found = true; break; }
        }
        if (!found) return false;
      }
      return true;
    }

    private void ClearClaims()
    {
      navigationFocus?.Dispose(); navigationFocus = null; focusBoundary = null;
      var previous = new List<IInputContextLease>(activeLeases);
      activeLeases.Clear(); activeClaims = Array.Empty<NativeFocusClaim>(); activeParent = null; activeSelected = null;
      foreach (var lease in previous) lease.Dispose();
    }

    private void UpdateNavigationFocus()
    {
      NativeUiInputBoundary.TryGet(selectedEndpoint, out var boundary);
      if (ReferenceEquals(boundary, focusBoundary)) return;
      var replacement = boundary?.AcquireTextFocus();
      var previous = navigationFocus;
      navigationFocus = replacement; focusBoundary = boundary;
      previous?.Dispose();
    }

    private void StopSelection()
    {
      selected = null; selectedEndpoint = null; selectionGeneration++;
      changed?.Dispose(); changed = null;
      if (observingInput)
      {
        InputSystem.onActionChange -= OnActionChange;
        InputSystem.onDeviceChange -= OnDeviceChange;
        observingInput = false;
      }
      ClearClaims();
    }

    private void Release(List<NativeTextFocusRelay> installed)
    {
      foreach (var relay in installed)
      {
        if (ReferenceEquals(relay, null) || !relays.TryGetValue(relay, out var count)) continue;
        if (count > 1) relays[relay] = count - 1;
        else
        {
          relays.Remove(relay);
          if (ReferenceEquals(selected, relay)) StopSelection();
          if (relay != null) relay.Detach(this);
        }
      }
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      NativeUiInputBoundary.Created -= OnBoundaryCreated;
      StopSelection();
      foreach (var relay in new List<NativeTextFocusRelay>(relays.Keys))
        if (relay != null) relay.Detach(this);
      relays.Clear();
    }

    private sealed class Scope : IDisposable
    {
      private NativeTextFocusViewInstaller owner;
      private List<NativeTextFocusRelay> installed;
      public Scope(NativeTextFocusViewInstaller owner, List<NativeTextFocusRelay> installed)
      { this.owner = owner; this.installed = installed; }
      public void Dispose()
      {
        var current = owner; owner = null;
        var entries = installed; installed = null;
        if (current != null) current.Release(entries);
      }
    }
  }

  [DisallowMultipleComponent]
  internal sealed class NativeTextFocusRelay : MonoBehaviour, ISelectHandler, IDeselectHandler
  {
    private NativeTextFocusViewInstaller owner;
    private Selectable field;
    internal bool IsEligible => field != null && field.isActiveAndEnabled && field.IsInteractable() && gameObject.activeInHierarchy;
    internal void Attach(NativeTextFocusViewInstaller installer, Selectable selectable)
    {
      if (owner != null && !ReferenceEquals(owner, installer))
        throw new InvalidOperationException("A native text field cannot have two focus installers.");
      owner = installer; field = selectable;
    }
    internal void Detach(NativeTextFocusViewInstaller installer)
    { if (ReferenceEquals(owner, installer)) { owner.Deselect(this); owner = null; field = null; } }
    public void OnSelect(BaseEventData eventData) => owner?.Select(this, EventSystem.current);
    public void OnDeselect(BaseEventData eventData) => owner?.Deselect(this);
    private void OnEnable() { if (owner != null) owner.Select(this, EventSystem.current); }
    private void OnDisable() => owner?.Deselect(this);
    private void OnDestroy() { owner?.Deselect(this); owner = null; field = null; }
  }

  /// <summary>Associates an installation scope with a navigation view's lifetime.</summary>
  internal sealed class NativeFocusViewLifetime : MonoBehaviour
  {
    private IDisposable scope;
    internal void Bind(IDisposable installation) { scope?.Dispose(); scope = installation; }
    internal void Retire()
    {
      var owned = scope;
      scope = null;
      owned?.Dispose();
    }
    private void OnDestroy() => Retire();
  }
}
