using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Interfaces;
using MToolKit.Runtime.Input.Prompts;
using R3;
using Serilog;
using Serilog.Core;
using Sirenix.OdinInspector;
using UnityEngine.InputSystem;
using ILogger = Serilog.ILogger;

namespace MToolKit.Runtime.Input
{
  /// <summary>
  ///   Centralized service for managing input rebinding using Unity's interactive rebinding extensions
  ///   Provides conflict detection and binding management with proper interactive rebinding
  /// </summary>
  [Serializable]
  public class InputRebinderService : IDisposable, IInputRebinderService, IScopedInputRebinderService, IInputBindingChangeSource
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<InputRebinderService>().ForFeature("Core.Services.InputRebinderService"));
    private static ILogger log => logLazy.Value ?? Logger.None;

    public Subject<(InputAction action, int bindingIndex, string newPath)> OnBindingChanged { get; } = new();
    public Observable<(InputAction action, int bindingIndex, string newPath)> BindingChanges => OnBindingChanged;
    public Subject<string> OnBindingConflictDetected { get; } = new();
    public Subject<(InputAction action, int bindingIndex)> OnRebindingStarted { get; } = new();
    public Subject<(InputAction action, int bindingIndex, bool completed)> OnRebindingCompleted { get; } = new();
    public Subject<(string conflictingPath, InputAction conflictingAction, int conflictingBindingIndex)> OnBindingConflictFound { get; } = new();

    [ShowInInspector]
    [ReadOnly]
    private readonly Dictionary<InputAction, ActionRegistration> registeredActions = new(ActionReferenceComparer.Instance);

    [ShowInInspector]
    [ReadOnly]
    private InputActionRebindingExtensions.RebindingOperation currentRebindingOperation;

    [ShowInInspector]
    [ReadOnly]
    private bool isRebinding;
    private bool disposed;
    private CaptureGeneration activeCapture;

    private List<(InputAction action, bool enabled)> capturedActionStates;
    private readonly IInputActionSource actionSource;
    private readonly IInputBindingConflictPolicy conflictPolicy;
    private readonly List<ConflictPolicyLease> conflictPolicies = new();
    private int conflictPolicyGeneration;
    private readonly InputOwnershipService ownership;
    private IDisposable captureLease;
    private readonly Dictionary<InputAction, List<BindingPolicyLease>> bindingPolicies = new();
    private List<StagedCompositeBinding> compositeDraft;

    public InputRebinderService() : this(null) { }

    public InputRebinderService(IInputActionSource source) : this(source, null) { }

    /// <summary>Use an explicit coexistence policy when checking binding conflicts.</summary>
    public InputRebinderService(IInputActionSource source, IInputBindingConflictPolicy conflictPolicy)
    {
      actionSource = source;
      this.conflictPolicy = conflictPolicy;
      ownership = (source as IInputOwnershipSource)?.Ownership;
    }

    private sealed class CaptureGeneration : IInputRebindingCapture
    {
      private InputRebinderService service;
      internal readonly InputRebindingOwner Owner;
      internal CaptureGeneration(InputRebinderService service, InputRebindingOwner owner,
        InputAction action, ActionRegistration retainedRegistration)
      { this.service = service; Owner = owner; Action = action; RetainedRegistration = retainedRegistration; }
      internal InputAction Action { get; }
      internal ActionRegistration RetainedRegistration { get; }
      public bool IsActive => service != null;
      public bool? Result { get; private set; }
      public event Action<bool> Completed;
      public void Dispose()
      {
        var current = service;
        if (current != null) current.CancelCapture(this);
      }
      internal void Finish(bool result)
      {
        if (service == null) return;
        service = null;
        Result = result;
        var callback = Completed;
        Completed = null;
        callback?.Invoke(result);
      }
    }

    private void CancelCapture(CaptureGeneration capture)
    {
      if (ReferenceEquals(activeCapture, capture)) currentRebindingOperation?.Cancel();
    }

    /// <summary>Begin one owner-bound capture; disposing its handle cancels only that generation.</summary>
    public bool TryStartScopedRebinding(InputRebindingOwner owner, InputAction action, int bindingIndex,
      out IInputRebindingCapture capture, string[] excludeControls = null, InputRebindOrigin origin = InputRebindOrigin.Player)
      => TryStartScopedRebinding(owner, action, bindingIndex, out capture, excludeControls, origin, null);

    internal bool TryStartScopedRebinding(InputRebindingOwner owner, InputAction action, int bindingIndex,
      out IInputRebindingCapture capture, string[] excludeControls, InputRebindOrigin origin, string requiredControlPath)
    {
      if (owner == null) throw new ArgumentNullException(nameof(owner));
      bool started = StartCapture(owner, action, bindingIndex, origin, excludeControls, true, out var generation, requiredControlPath);
      capture = generation;
      return started;
    }
    /// <summary>The execution source used to resolve authored action references, when supplied.</summary>
    public IInputActionSource ActionSource => actionSource;

    /// <summary>Contributes a coexistence policy until the returned lease is disposed.</summary>
    /// <remarks>All active policies must agree that actions are exclusive before a conflict is exempted.</remarks>
    public IDisposable RegisterConflictPolicy(IInputBindingConflictPolicy policy)
      => AddConflictPolicy(new ConflictPolicyLease(this, policy ?? throw new ArgumentNullException(nameof(policy)), null));

    /// <summary>Contributes binding-level shortcut exemptions without voting on action-level exclusivity.</summary>
    public IDisposable RegisterShortcutConflictPolicy(IInputShortcutConflictPolicy policy)
      => AddConflictPolicy(new ConflictPolicyLease(this, null, policy ?? throw new ArgumentNullException(nameof(policy))));

    private IDisposable AddConflictPolicy(ConflictPolicyLease lease)
    {
      if (disposed) throw new ObjectDisposedException(nameof(InputRebinderService));
      conflictPolicies.Add(lease);
      conflictPolicyGeneration++;
      return lease;
    }

    private sealed class ConflictPolicyLease : IDisposable
    {
      private InputRebinderService owner;
      internal ConflictPolicyLease(InputRebinderService owner, IInputBindingConflictPolicy actionPolicy,
        IInputShortcutConflictPolicy shortcutPolicy)
      {
        this.owner = owner;
        ActionPolicy = actionPolicy;
        ShortcutPolicy = shortcutPolicy;
      }
      internal IInputBindingConflictPolicy ActionPolicy { get; }
      internal IInputShortcutConflictPolicy ShortcutPolicy { get; }
      internal bool IsActive => owner != null;
      internal void Retire() => owner = null;
      public void Dispose()
      {
        var service = owner;
        if (service == null) return;
        owner = null;
        service.conflictPolicies.Remove(this);
        service.conflictPolicyGeneration++;
      }
    }

    private bool ActionsAreExclusivelyOwned(InputAction first, InputAction second)
    {
      int generation = conflictPolicyGeneration;
      bool hasPolicy = conflictPolicy != null;
      if (hasPolicy && conflictPolicy.CanCoexist(first, second)) return false;
      var leases = conflictPolicies.ToArray();
      foreach (var lease in leases)
      {
        if (lease.ActionPolicy == null) continue;
        if (!lease.IsActive || lease.ActionPolicy.CanCoexist(first, second)) return false;
        hasPolicy = true;
      }
      // A policy changing during evaluation cannot establish a stable exemption.
      return hasPolicy && generation == conflictPolicyGeneration;
    }

    /// <summary>Apply an authored binding policy for the returned owner's lifetime.</summary>
    public IDisposable RegisterBindingPolicy(InputAction action, InputBindingPolicy policy)
    {
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null) throw new ArgumentNullException(nameof(action));
      if (!bindingPolicies.TryGetValue(action, out var policies))
      {
        policies = new List<BindingPolicyLease>();
        bindingPolicies.Add(action, policies);
      }
      var lease = new BindingPolicyLease(this, action, policy);
      policies.Add(lease);
      return lease;
    }

    private bool MayRebind(InputAction action, InputRebindOrigin origin)
    {
      if (origin != InputRebindOrigin.Player && origin != InputRebindOrigin.Internal) return false;
      if (!bindingPolicies.TryGetValue(action, out var policies)) return true;
      foreach (var lease in policies)
        if (!lease.Policy.InternallyBindable || (origin == InputRebindOrigin.Player && !lease.Policy.PlayerMayRebind))
          return false;
      return true;
    }

    private sealed class BindingPolicyLease : IDisposable
    {
      private InputRebinderService owner;
      private readonly InputAction action;
      internal BindingPolicyLease(InputRebinderService owner, InputAction action, InputBindingPolicy policy)
      { this.owner = owner; this.action = action; Policy = policy; }
      internal InputBindingPolicy Policy { get; }
      public void Dispose()
      {
        var service = owner;
        if (service == null) return;
        owner = null;
        if (!service.bindingPolicies.TryGetValue(action, out var policies)) return;
        policies.Remove(this);
        if (policies.Count == 0) service.bindingPolicies.Remove(action);
      }
    }

    private readonly struct StagedCompositeBinding
    {
      internal StagedCompositeBinding(int index, Guid id, string path)
      { Index = index; Id = id; Path = path; }
      internal int Index { get; }
      internal Guid Id { get; }
      internal string Path { get; }
    }

    [ShowInInspector]
    [ReadOnly]
    private string hash => GetHashCode().ToString();

    /// <summary>
    ///   Register an input action for rebinding management
    /// </summary>
    /// <param name="action">The input action to register</param>
    public void RegisterAction(InputAction action)
    {
      ThrowIfDisposed();
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null)
      {
        log.ForMethod().Error("Cannot register null input action");
        return;
      }

      GetOrCreateRegistration(action).Permanent = true;
    }

    /// <summary>Registers this execution instance until the returned owner releases it.</summary>
    public IDisposable RegisterScopedAction(InputAction action)
    {
      ThrowIfDisposed();
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null) throw new ArgumentNullException(nameof(action));
      var registration = GetOrCreateRegistration(action);
      registration.Scopes++;
      return new ScopedRegistration(this, action, registration);
    }

    private ActionRegistration GetOrCreateRegistration(InputAction action)
    {
      if (registeredActions.TryGetValue(action, out var registration)) return registration;
      registration = new ActionRegistration();
      registeredActions.Add(action, registration);
      log.ForMethod().Verbose("Registered action {ActionName} for rebinding", action.name);
      return registration;
    }

    private void ReleaseScopedAction(InputAction action, ActionRegistration registration)
    {
      if (disposed || !registeredActions.TryGetValue(action, out var current)
        || !ReferenceEquals(current, registration)) return;
      registration.Scopes--;
      if (registration.Permanent || registration.Scopes > 0 || registration.Captures > 0) return;

      var operation = currentRebindingOperation;
      try
      {
        // Cancel before the host can destroy its input asset; callbacks still see a valid action.
        if (operation != null && ReferenceEquals(operation.action, action)) operation.Cancel();
      }
      finally
      {
        if (operation != null && ReferenceEquals(currentRebindingOperation, operation)
          && ReferenceEquals(operation.action, action)) CleanupRebindingOperation(false);
        // A cancellation callback may have acquired a new scope or made this registration permanent.
        if (registeredActions.TryGetValue(action, out current) && ReferenceEquals(current, registration)
          && !registration.Permanent && registration.Scopes == 0 && registration.Captures == 0)
          registeredActions.Remove(action);
      }
    }

    /// <summary>
    ///   Start an interactive rebinding operation for a specific action and binding index
    ///   Handles both regular bindings and composite bindings properly
    /// </summary>
    /// <param name="action">The action to rebind</param>
    /// <param name="bindingIndex">The binding index to rebind</param>
    /// <param name="excludeControls">Controls to exclude from rebinding (e.g., "Mouse" to exclude mouse movement)</param>
    /// <returns>True if rebinding was started successfully</returns>
    public bool StartInteractiveRebinding(InputAction action, int bindingIndex, string[] excludeControls = null)
      => StartInteractiveRebinding(action, bindingIndex, InputRebindOrigin.Player, excludeControls);

    /// <summary>Start a player or internal capture, subject to every active authored policy.</summary>
    public bool StartInteractiveRebinding(InputAction action, int bindingIndex, InputRebindOrigin origin, string[] excludeControls = null)
      => StartCapture(new InputRebindingOwner(), action, bindingIndex, origin, excludeControls, false, out _);

    private bool StartCapture(InputRebindingOwner owner, InputAction action, int bindingIndex, InputRebindOrigin origin,
      string[] excludeControls, bool retainRegistration, out CaptureGeneration generation, string requiredControlPath = null)
    {
      generation = null;
      ThrowIfDisposed();
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null)
      {
        log.ForMethod().Error("Cannot start interactive rebinding: action is null");
        return false;
      }

      if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
      {
        log.ForMethod().Error("Invalid binding index {BindingIndex} for action {ActionName}", bindingIndex, action.name);
        return false;
      }

      if (!MayRebind(action, origin)) return false;

      if (isRebinding || activeCapture != null)
      {
        log.ForMethod().Warning("Cannot start rebinding: another rebinding operation is already in progress");
        return false;
      }

      // Owner-bound captures retain a transient claim; only the legacy API
      // implicitly registers an otherwise unknown action permanently.
      if (!registeredActions.ContainsKey(action))
      {
        if (retainRegistration) GetOrCreateRegistration(action);
        else RegisterAction(action);
      }

      var registration = retainRegistration ? registeredActions[action] : null;
      var current = new CaptureGeneration(this, owner, action, registration);
      if (registration != null) registration.Captures++;
      generation = current;
      activeCapture = current;
      try
      {
        InputBinding binding = action.bindings[bindingIndex];
        bool started = binding.isComposite
          ? StartCompositeRebinding(action, bindingIndex, excludeControls, requiredControlPath)
          : StartSingleBindingRebinding(action, bindingIndex, excludeControls, requiredControlPath);
        if (!started)
        {
          CleanupRebindingOperation(false);
          generation = null;
        }
        return started;
      }
      catch
      {
        if (ReferenceEquals(activeCapture, current)) CleanupRebindingOperation(false);
        generation = null;
        throw;
      }
    }

    /// <summary>
    ///   Start rebinding for a single (non-composite) binding
    /// </summary>
    private bool StartSingleBindingRebinding(InputAction action, int bindingIndex, string[] excludeControls, string requiredControlPath)
    {
      CaptureAndDisableActions(action);
      InputBinding previousBinding = action.bindings[bindingIndex];

      // Configure the rebinding operation
      currentRebindingOperation = action.PerformInteractiveRebinding(bindingIndex)
        .OnCancel(operation =>
        {
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          log.ForMethod().Information("Rebinding cancelled for {ActionName} binding {BindingIndex}", action.name, bindingIndex);
          CleanupRebindingOperation(false);
          OnRebindingCompleted.OnNext((action, bindingIndex, false));
        })
        .OnComplete(operation =>
        {
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          string newPath = operation.action.bindings[bindingIndex].effectivePath;

          // Check for conflicts
          bool conflict = CheckBindingConflict(action, bindingIndex, newPath);
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          if (conflict)
          {
            log.ForMethod().Warning("Binding conflict detected for {ActionName} binding {BindingIndex} with path {NewPath}",
              action.name, bindingIndex, newPath);
            action.ApplyBindingOverride(bindingIndex, previousBinding);
            CleanupRebindingOperation(false);
            OnRebindingCompleted.OnNext((action, bindingIndex, false));
          }
          else
          {
            log.ForMethod().Information("Rebinding completed for {ActionName} binding {BindingIndex} to {NewPath}",
              action.name, bindingIndex, newPath);
            CleanupRebindingOperation(true);
            OnBindingChanged.OnNext((action, bindingIndex, newPath));
            OnRebindingCompleted.OnNext((action, bindingIndex, true));
          }
        });

      // Add exclusions if specified
      if (excludeControls != null)
        foreach (string control in excludeControls)
          currentRebindingOperation.WithControlsExcluding(control);

      if (!string.IsNullOrEmpty(requiredControlPath))
        currentRebindingOperation.WithControlsHavingToMatchPath(requiredControlPath);

      // Start the rebinding operation
      currentRebindingOperation.Start();
      isRebinding = true;

      OnRebindingStarted.OnNext((action, bindingIndex));

      log.ForMethod().Information("Started interactive rebinding for {ActionName} binding {BindingIndex}",
        action.name, bindingIndex);
      return true;
    }

    /// <summary>
    ///   Start rebinding for a composite binding (rebinds each part in sequence)
    /// </summary>
    private bool StartCompositeRebinding(InputAction action, int bindingIndex, string[] excludeControls, string requiredControlPath)
    {
      // Find the first part of the composite
      int firstPartIndex = bindingIndex + 1;
      if (firstPartIndex >= action.bindings.Count || !action.bindings[firstPartIndex].isPartOfComposite)
      {
        log.ForMethod().Error("Invalid composite binding structure for {ActionName} binding {BindingIndex}", action.name, bindingIndex);
        return false;
      }

      compositeDraft = new List<StagedCompositeBinding>();
      // Start rebinding the first part
      return StartCompositePartRebinding(action, firstPartIndex, excludeControls, requiredControlPath);
    }

    /// <summary>
    ///   Start rebinding for a specific part of a composite binding
    /// </summary>
    private bool StartCompositePartRebinding(InputAction action, int partIndex, string[] excludeControls, string requiredControlPath)
    {
      CaptureAndDisableActions(action);
      string selectedPath = null;
      Guid bindingId = action.bindings[partIndex].id;

      // Configure the rebinding operation for this part
      currentRebindingOperation = action.PerformInteractiveRebinding(partIndex)
        .OnApplyBinding((_, path) => selectedPath = path)
        .OnCancel(operation =>
        {
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          log.ForMethod().Information("Composite rebinding cancelled for {ActionName} part {PartIndex}", action.name, partIndex);
          CleanupRebindingOperation(false);
          OnRebindingCompleted.OnNext((action, partIndex, false));
        })
        .OnComplete(operation =>
        {
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          string newPath = selectedPath;

          int nextPartIndex = partIndex + 1;
          bool hasNextPart = IsCompositePart(action, nextPartIndex);
          bool validPart = !string.IsNullOrEmpty(newPath) && IsCompositePart(action, partIndex)
            && action.bindings[partIndex].id == bindingId;
          if (validPart) compositeDraft.Add(new StagedCompositeBinding(partIndex, bindingId, newPath));

          // A shortcut must be checked using the two staged parts rather than either old part.
          bool isShortcut = validPart && TryGetShortcutParts(action, partIndex, out _, out _);
          bool conflict = !validPart || (isShortcut
            ? !hasNextPart && CheckBindingConflict(action, partIndex, newPath, compositeDraft)
            : CheckBindingConflict(action, partIndex, newPath));
          if (!ReferenceEquals(currentRebindingOperation, operation)) return;
          if (conflict)
          {
            log.ForMethod().Warning("Binding conflict detected for {ActionName} part {PartIndex} with path {NewPath}",
              action.name, partIndex, newPath);
            CleanupRebindingOperation(false);
            OnRebindingCompleted.OnNext((action, partIndex, false));
            return;
          }

          log.ForMethod().Information("Composite part rebinding completed for {ActionName} part {PartIndex} to {NewPath}",
            action.name, partIndex, newPath);
          if (hasNextPart)
          {
            currentRebindingOperation.Dispose();
            currentRebindingOperation = null;
            StartCompositePartRebinding(action, nextPartIndex, excludeControls, requiredControlPath);
          }
          else
          {
            // Commit all parts before publishing any change to the settings store or prompts.
            var completed = compositeDraft.ToArray();
            var previous = new InputBinding[completed.Length];
            int attempted = 0;
            try
            {
              for (int i = 0; i < completed.Length; i++)
              {
                var staged = completed[i];
                if (staged.Index >= action.bindings.Count || action.bindings[staged.Index].id != staged.Id)
                  throw new InvalidOperationException("Composite bindings changed during capture.");
                previous[i] = action.bindings[staged.Index];
              }
              for (int i = 0; i < completed.Length; i++)
              {
                attempted = i + 1;
                action.ApplyBindingOverride(completed[i].Index, new InputBinding
                {
                  overridePath = completed[i].Path,
                  overrideInteractions = previous[i].overrideInteractions,
                  overrideProcessors = previous[i].overrideProcessors
                });
              }
            }
            catch
            {
              for (int i = 0; i < attempted; i++)
              {
                var staged = completed[i];
                if (staged.Index >= action.bindings.Count || action.bindings[staged.Index].id != staged.Id) continue;
                var prior = previous[i];
                if (!prior.hasOverrides) action.RemoveBindingOverride(staged.Index);
                else action.ApplyBindingOverride(staged.Index, new InputBinding
                {
                  overridePath = prior.overridePath,
                  overrideInteractions = prior.overrideInteractions,
                  overrideProcessors = prior.overrideProcessors
                });
              }
              CleanupRebindingOperation(false);
              throw;
            }
            CleanupRebindingOperation(true);
            foreach (var staged in completed)
              OnBindingChanged.OnNext((action, staged.Index, action.bindings[staged.Index].effectivePath));
            OnRebindingCompleted.OnNext((action, partIndex, true));
          }
        });

      // Add exclusions if specified
      if (excludeControls != null)
        foreach (string control in excludeControls)
          currentRebindingOperation.WithControlsExcluding(control);

      if (!string.IsNullOrEmpty(requiredControlPath))
        currentRebindingOperation.WithControlsHavingToMatchPath(requiredControlPath);

      // Start the rebinding operation
      currentRebindingOperation.Start();
      isRebinding = true;

      OnRebindingStarted.OnNext((action, partIndex));

      log.ForMethod().Information("Started composite part rebinding for {ActionName} part {PartIndex}",
        action.name, partIndex);
      return true;
    }

    /// <summary>
    ///   Cancel the current rebinding operation
    /// </summary>
    public void CancelRebinding()
    {
      if (currentRebindingOperation != null)
        currentRebindingOperation.Cancel();
    }

    /// <summary>
    ///   Check if a rebinding operation is currently in progress
    /// </summary>
    public bool IsRebinding => isRebinding;

    /// <summary>
    ///   Remove a binding override for a specific action and binding index
    /// </summary>
    /// <param name="action">The action to reset</param>
    /// <param name="bindingIndex">The binding index to reset</param>
    public void RemoveBindingOverride(InputAction action, int bindingIndex)
      => RemoveBindingOverride(action, bindingIndex, InputRebindOrigin.Player);

    /// <summary>Remove an override when the specified origin is permitted.</summary>
    public void RemoveBindingOverride(InputAction action, int bindingIndex, InputRebindOrigin origin)
    {
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null)
      {
        log.ForMethod().Error("Cannot remove binding override: action is null");
        return;
      }

      if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
      {
        log.ForMethod().Error("Invalid binding index {BindingIndex} for action {ActionName}", bindingIndex, action.name);
        return;
      }

      if (!MayRebind(action, origin)) return;

      int last = LastBindingIndexInSlot(action, bindingIndex);
      for (int i = bindingIndex; i <= last; i++)
        action.RemoveBindingOverride(i);
      for (int i = bindingIndex; i <= last; i++)
        OnBindingChanged.OnNext((action, i, action.bindings[i].effectivePath));

      log.ForMethod().Information("Removed binding override for {ActionName} binding {BindingIndex}",
        action.name, bindingIndex);
    }

    // A Settings slot may refer to a single binding or the root of a composite.
    internal static int LastBindingIndexInSlot(InputAction action, int index)
    {
      if (!action.bindings[index].isComposite) return index;
      int last = index;
      while (last + 1 < action.bindings.Count && action.bindings[last + 1].isPartOfComposite) last++;
      return last;
    }

    /// <summary>
    ///   Reset all bindings for an action to their original values
    /// </summary>
    /// <param name="action">The action to reset</param>
    public void ResetActionBindings(InputAction action)
      => ResetActionBindings(action, InputRebindOrigin.Player);

    /// <summary>Reset an action when the specified origin is permitted.</summary>
    public void ResetActionBindings(InputAction action, InputRebindOrigin origin)
    {
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null)
      {
        log.ForMethod().Error("Cannot reset bindings: action is null");
        return;
      }

      if (!MayRebind(action, origin)) return;

      // Simply remove all overrides - Unity will fall back to original bindings
      action.RemoveAllBindingOverrides();
      for (int index = 0; index < action.bindings.Count; index++)
        OnBindingChanged.OnNext((action, index, action.bindings[index].effectivePath));

      log.ForMethod().Information("Reset bindings for action {ActionName}", action.name);
    }

    /// <summary>
    ///   Reset all registered actions to their original bindings
    /// </summary>
    public void ResetAllBindings()
      => ResetAllBindings(InputRebindOrigin.Player);

    /// <summary>Reset eligible registered actions for the specified origin.</summary>
    public void ResetAllBindings(InputRebindOrigin origin)
    {
      var actions = new List<InputAction>(registeredActions.Keys);
      foreach (InputAction action in actions)
        if (registeredActions.ContainsKey(action)) ResetActionBindings(action, origin);

      log.ForMethod().Information("Reset all action bindings");
    }

    /// <summary>
    ///   Check if a binding conflicts with existing bindings
    /// </summary>
    /// <param name="action">The action being rebound</param>
    /// <param name="bindingIndex">The binding index being changed</param>
    /// <param name="newBindingPath">The new binding path</param>
    /// <returns>True if there's a conflict</returns>
    public bool CheckBindingConflict(InputAction action, int bindingIndex, string newBindingPath)
      => CheckBindingConflict(action, bindingIndex, newBindingPath, null);

    private bool CheckBindingConflict(InputAction action, int bindingIndex, string newBindingPath,
      IReadOnlyList<StagedCompositeBinding> draft)
    {
      action = actionSource?.ResolveRuntimeAction(action) ?? action;
      if (action == null || string.IsNullOrEmpty(newBindingPath))
        return false;

      var shortcut = GetShortcut(action, bindingIndex, newBindingPath, draft);
      bool isCompositePart = IsCompositePart(action, bindingIndex);
      foreach (InputAction registeredAction in registeredActions.Keys)
      {
        if (ReferenceEquals(registeredAction, action) ||
            ActionsAreExclusivelyOwned(action, registeredAction)) continue;

        for (int i = 0; i < registeredAction.bindings.Count; i++)
        {
          var binding = registeredAction.bindings[i];
          if (binding.isComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
          var other = GetShortcut(registeredAction, i, null, null);
          if (shortcut.IsKnown && other.IsKnown)
          {
            if (i != other.TriggerIndex || !shortcut.IsComplete || !other.IsComplete
                || !SamePath(shortcut.Trigger, other.Trigger) || !ModifiersOverlap(shortcut.Modifier, other.Modifier)) continue;
          }
          else if (shortcut.IsKnown && !binding.isPartOfComposite)
          {
            if (!ConflictsWithStandalone(action, shortcut, registeredAction, binding.effectivePath)) continue;
          }
          else if (other.IsKnown && !isCompositePart)
          {
            bool isModifier = i != other.TriggerIndex;
            bool overlaps = isModifier ? ModifiersOverlap(other.Modifier, newBindingPath) : SamePath(other.Trigger, newBindingPath);
            if (!other.IsComplete || !overlaps || ShortcutOverlapIsAllowed(registeredAction, action, newBindingPath, isModifier)) continue;
          }
          else if (!SamePath(binding.effectivePath, newBindingPath)) continue;

          string conflictMessage = $"Binding conflict: {newBindingPath} is already used by {registeredAction.name}";
          OnBindingConflictDetected.OnNext(conflictMessage);
          OnBindingConflictFound.OnNext((newBindingPath, registeredAction, i));
          return true;
        }
      }

      return false;
    }

    private bool ConflictsWithStandalone(InputAction chordAction, ModifierShortcut chord, InputAction standalone, string path)
      => chord.IsComplete && ((SamePath(chord.Trigger, path) && !ShortcutOverlapIsAllowed(chordAction, standalone, path, false))
                           || (ModifiersOverlap(chord.Modifier, path) && !ShortcutOverlapIsAllowed(chordAction, standalone, path, true)));

    private bool ShortcutOverlapIsAllowed(InputAction shortcut, InputAction standalone, string path, bool isModifier)
    {
      int generation = conflictPolicyGeneration;
      foreach (var lease in conflictPolicies.ToArray())
        if (lease.IsActive && lease.ShortcutPolicy?.AllowsShortcutOverlap(shortcut, standalone, path, isModifier) == true)
          return generation == conflictPolicyGeneration;
      return false;
    }

    private readonly struct ModifierShortcut
    {
      internal readonly string Modifier;
      internal readonly string Trigger;
      internal readonly int TriggerIndex;
      internal bool IsKnown => Modifier != null;
      internal bool IsComplete => !string.IsNullOrEmpty(Modifier) && !string.IsNullOrEmpty(Trigger);

      internal ModifierShortcut(string modifier, string trigger, int triggerIndex)
      {
        Modifier = modifier ?? string.Empty;
        Trigger = trigger ?? string.Empty;
        TriggerIndex = triggerIndex;
      }
    }

    private static ModifierShortcut GetShortcut(InputAction action, int partIndex, string proposedPath,
      IReadOnlyList<StagedCompositeBinding> draft)
    {
      if (!TryGetShortcutParts(action, partIndex, out int modifier, out int trigger)) return default;
      return new ModifierShortcut(
        ProposedPath(action, modifier, partIndex, proposedPath, draft),
        ProposedPath(action, trigger, partIndex, proposedPath, draft),
        trigger);
    }

    private static bool TryGetShortcutParts(InputAction action, int partIndex, out int modifier, out int trigger)
    {
      modifier = -1;
      trigger = -1;
      if (!IsCompositePart(action, partIndex)) return false;

      int root = partIndex - 1;
      while (root > 0 && IsCompositePart(action, root)) root--;
      if (root < 0 || !action.bindings[root].isComposite) return false;

      string type = InputBindingResolver.CompositeType(action.bindings[root].effectivePath);
      bool legacy = SamePath(type, "ButtonWithOneModifier");
      if (!legacy && !SamePath(type, "OneModifier")) return false;
      if (!IsCompositePart(action, root + 2) || IsCompositePart(action, root + 3)) return false;

      int first = root + 1;
      int second = root + 2;
      if (SamePath(action.bindings[second].name, "modifier"))
        (first, second) = (second, first);
      if (!SamePath(action.bindings[first].name, "modifier")
          || !SamePath(action.bindings[second].name, legacy ? "button" : "binding")) return false;

      modifier = first;
      trigger = second;
      return true;
    }

    private static string ProposedPath(InputAction action, int index, int proposedIndex, string proposedPath,
      IReadOnlyList<StagedCompositeBinding> draft)
    {
      if (index == proposedIndex && proposedPath != null)
        return proposedPath;
      if (draft != null)
        foreach (var part in draft)
          if (part.Index == index) return part.Path;
      return action.bindings[index].effectivePath;
    }

    private static bool IsCompositePart(InputAction action, int index)
      => index >= 0 && index < action.bindings.Count && action.bindings[index].isPartOfComposite;

    private static bool SamePath(string first, string second)
      => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool ModifiersOverlap(string first, string second)
      => SamePath(first, second) || IsSharedModifier(first, second) || IsSharedModifier(second, first);

    private static bool IsSharedModifier(string shared, string side)
    {
      const string keyboard = "<Keyboard>/";
      if (shared?.StartsWith(keyboard, StringComparison.OrdinalIgnoreCase) != true) return false;
      string name = shared.Substring(keyboard.Length);
      return (SamePath(name, "ctrl") || SamePath(name, "shift") || SamePath(name, "alt"))
        && (SamePath(side, keyboard + "left" + name) || SamePath(side, keyboard + "right" + name));
    }

    /// <summary>
    ///   Resolve a binding conflict by explicitly unbinding the conflicting slot.
    /// </summary>
    /// <param name="conflictingAction">The action that has the conflicting binding</param>
    /// <param name="conflictingBindingIndex">The binding index that conflicts</param>
    /// <returns>True if the conflict was resolved</returns>
    public bool ResolveBindingConflict(InputAction conflictingAction, int conflictingBindingIndex)
      => ResolveBindingConflict(conflictingAction, conflictingBindingIndex, InputRebindOrigin.Player);

    /// <summary>Resolve a conflict only when the specified origin is permitted to edit it.</summary>
    public bool ResolveBindingConflict(InputAction conflictingAction, int conflictingBindingIndex, InputRebindOrigin origin)
    {
      conflictingAction = actionSource?.ResolveRuntimeAction(conflictingAction) ?? conflictingAction;
      if (conflictingAction == null || conflictingBindingIndex < 0 || conflictingBindingIndex >= conflictingAction.bindings.Count)
      {
        log.ForMethod().Error("Invalid parameters for conflict resolution");
        return false;
      }

      if (!MayRebind(conflictingAction, origin)) return false;

      string bindingPath = conflictingAction.bindings[conflictingBindingIndex].effectivePath;
      InputBinding previous = conflictingAction.bindings[conflictingBindingIndex];
      conflictingAction.ApplyBindingOverride(conflictingBindingIndex, new InputBinding
      {
        overridePath = string.Empty,
        overrideInteractions = previous.overrideInteractions,
        overrideProcessors = previous.overrideProcessors
      });

      log.ForMethod().Information("Resolved binding conflict by removing {BindingPath} from {ActionName} binding {BindingIndex}",
        bindingPath, conflictingAction.name, conflictingBindingIndex);

      OnBindingChanged.OnNext((conflictingAction, conflictingBindingIndex, conflictingAction.bindings[conflictingBindingIndex].effectivePath));
      return true;
    }

    /// <summary>
    ///   Get all actions that have a specific binding path
    /// </summary>
    /// <param name="bindingPath">The binding path to search for</param>
    /// <returns>List of (action, bindingIndex) tuples that use this path</returns>
    public List<(InputAction action, int bindingIndex)> GetActionsUsingBindingPath(string bindingPath)
    {
      List<(InputAction action, int bindingIndex)> result = new();

      if (string.IsNullOrEmpty(bindingPath))
        return result;

      foreach (InputAction registeredAction in registeredActions.Keys)
        for (int i = 0; i < registeredAction.bindings.Count; i++)
        {
          InputBinding binding = registeredAction.bindings[i];
          if (binding.effectivePath == bindingPath)
            result.Add((registeredAction, i));
        }

      return result;
    }

    /// <summary>
    ///   Get all registered actions
    /// </summary>
    public IReadOnlyCollection<InputAction> RegisteredActions => registeredActions.Keys;

    /// <summary>
    ///   Clean up the current rebinding operation
    /// </summary>
    private void CleanupRebindingOperation(bool result)
    {
      var operation = currentRebindingOperation;
      var lease = captureLease;
      var states = capturedActionStates;
      var generation = activeCapture;
      currentRebindingOperation = null;
      captureLease = null;
      capturedActionStates = null;
      compositeDraft = null;
      // Keep the generation reserved until restoration is finished so callbacks
      // during restoration cannot create a competing operation into these fields.
      try
      {
        try { operation?.Dispose(); }
        finally
        {
          try { lease?.Dispose(); }
          finally
          {
            if (states != null)
              foreach (var state in states)
                if (state.enabled) state.action.Enable();
                else state.action.Disable();
          }
        }
      }
      finally
      {
        activeCapture = null;
        isRebinding = false;
        ReleaseCaptureRegistration(generation);
        generation?.Finish(result);
      }
    }

    private void ReleaseCaptureRegistration(CaptureGeneration generation)
    {
      var registration = generation?.RetainedRegistration;
      if (registration == null || !registeredActions.TryGetValue(generation.Action, out var current)
        || !ReferenceEquals(current, registration)) return;
      registration.Captures--;
      if (!registration.Permanent && registration.Scopes == 0 && registration.Captures == 0)
        registeredActions.Remove(generation.Action);
    }
    private void CaptureAndDisableActions(InputAction action)
    {
      if (ownership != null)
      {
        if (captureLease == null) captureLease = ownership.AcquireCapture(action);
        return;
      }
      if (capturedActionStates == null)
      {
        capturedActionStates = new List<(InputAction action, bool enabled)>();
        if (action.actionMap != null)
          foreach (InputAction mapAction in action.actionMap.actions)
            capturedActionStates.Add((mapAction, mapAction.enabled));
        else
          capturedActionStates.Add((action, action.enabled));
      }

      if (action.actionMap != null) action.actionMap.Disable();
      else action.Disable();
    }

    private void ThrowIfDisposed()
    {
      if (disposed) throw new ObjectDisposedException(nameof(InputRebinderService));
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      try { currentRebindingOperation?.Cancel(); }
      finally
      {
        try { if (activeCapture != null) CleanupRebindingOperation(false); }
        finally
        {
          registeredActions.Clear();
          bindingPolicies.Clear();
          foreach (var policy in conflictPolicies) policy.Retire();
          conflictPolicies.Clear();
          conflictPolicyGeneration++;
          OnBindingChanged?.Dispose();
          OnBindingConflictDetected?.Dispose();
          OnRebindingStarted?.Dispose();
          OnRebindingCompleted?.Dispose();
          OnBindingConflictFound?.Dispose();
        }
      }
    }

    private sealed class ActionRegistration
    {
      public bool Permanent;
      public int Scopes;
      public int Captures;
    }

    private sealed class ScopedRegistration : IDisposable
    {
      private InputRebinderService owner;
      private readonly InputAction action;
      private readonly ActionRegistration registration;
      public ScopedRegistration(InputRebinderService owner, InputAction action, ActionRegistration registration)
      { this.owner = owner; this.action = action; this.registration = registration; }
      public void Dispose()
      {
        var current = owner;
        if (current == null) return;
        owner = null;
        current.ReleaseScopedAction(action, registration);
      }
    }

    private sealed class ActionReferenceComparer : IEqualityComparer<InputAction>
    {
      public static readonly ActionReferenceComparer Instance = new();
      public bool Equals(InputAction first, InputAction second) => ReferenceEquals(first, second);
      public int GetHashCode(InputAction action) => RuntimeHelpers.GetHashCode(action);
    }
  }

  /// <summary>Determines whether two actions may be active together.</summary>
  public interface IInputBindingConflictPolicy
  {
    bool CanCoexist(InputAction first, InputAction second);
  }

  /// <summary>Opts specific standalone overlaps into an application's shortcut dispatch precedence.</summary>
  public interface IInputShortcutConflictPolicy
  {
    bool AllowsShortcutOverlap(InputAction shortcut, InputAction standalone, string path, bool isModifier);
  }

  /// <summary>Distinguishes player rebinding from internal binding tools.</summary>
  public enum InputRebindOrigin { Player, Internal }

  /// <summary>
  ///   Enum for specifying allowed control types during rebinding
  /// </summary>
  [Flags]
  public enum EInputControlType
  {
    Keyboard = 1 << 0,
    Mouse = 1 << 1,
    Gamepad = 1 << 2,
    All = Keyboard | Mouse | Gamepad
  }
}
