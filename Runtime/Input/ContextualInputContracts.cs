using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Prompts;
using R3;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace MToolKit.Runtime.Input.Contexts
{
  public readonly struct InputRoleId : IEquatable<InputRoleId>
  {
    public InputRoleId(Guid value) => Value = value;
    public Guid Value { get; }
    public bool Equals(InputRoleId other) => Value.Equals(other.Value);
    public override bool Equals(object obj) => obj is InputRoleId other && Equals(other);
    public override int GetHashCode() => Value.GetHashCode();
  }

  public readonly struct InputCommandId : IEquatable<InputCommandId>
  {
    public InputCommandId(Guid value) => Value = value;
    public Guid Value { get; }
    public bool Equals(InputCommandId other) => Value.Equals(other.Value);
    public override bool Equals(object obj) => obj is InputCommandId other && Equals(other);
    public override int GetHashCode() => Value.GetHashCode();
  }

  public readonly struct InputContextId : IEquatable<InputContextId>
  {
    public InputContextId(Guid value) => Value = value;
    public Guid Value { get; }
    public bool Equals(InputContextId other) => Value.Equals(other.Value);
    public override bool Equals(object obj) => obj is InputContextId other && Equals(other);
    public override int GetHashCode() => Value.GetHashCode();
  }

  public enum InputCommandOrigin { KeyboardOrGamepad, Pointer, Touch, Programmatic }
  public enum InputPropagation { Stop, ContinueAfterInvocation }
  public enum InputInvocationResult { Invoked, Unavailable, NotOwned, Cancelled }

  /// <summary>Origin and exact physical control for a command invocation, when available.</summary>
  public readonly struct InputCommandInvocationContext
  {
    public InputCommandInvocationContext(InputCommandOrigin origin, InputControl control)
    { Origin = origin; Control = control; }
    public InputCommandOrigin Origin { get; }
    /// <summary>The physical triggering control, or null for direct invocations; its device may have been removed.</summary>
    public InputControl Control { get; }
  }

  public readonly struct InputCommandState
  {
    public InputCommandState(bool visible, bool enabled, string label = null, string disabledReason = null)
      : this(visible, enabled, label, disabledReason, null, null) { }

    public InputCommandState(bool visible, bool enabled, string label, string disabledReason,
      string labelLocalizationKey, string disabledReasonLocalizationKey)
    {
      Visible = visible;
      Enabled = enabled;
      Label = label;
      DisabledReason = disabledReason;
      LabelLocalizationKey = labelLocalizationKey;
      DisabledReasonLocalizationKey = disabledReasonLocalizationKey;
    }
    public bool Visible { get; }
    public bool Enabled { get; }
    public string Label { get; }
    public string DisabledReason { get; }
    public string LabelLocalizationKey { get; }
    public string DisabledReasonLocalizationKey { get; }
  }

  public sealed class InputCommand
  {
    public InputCommand(InputCommandId id, object target, InputCommandState state,
      Func<object, InputCommandOrigin, CancellationToken, UniTask<InputInvocationResult>> invoke)
    {
      Id = id;
      Target = target;
      State = state;
      Invoke = invoke ?? throw new ArgumentNullException(nameof(invoke));
    }

    internal InputCommandId Id { get; }
    internal object Target { get; }
    internal InputCommandState State { get; }
    internal Func<object, InputCommandOrigin, CancellationToken, UniTask<InputInvocationResult>> Invoke { get; }
    internal Func<object, InputCommandInvocationContext, CancellationToken, UniTask<InputInvocationResult>> InvokeWithContext { get; private set; }

    public static InputCommand Create<TTarget>(InputCommandId id, TTarget target, InputCommandState state,
      Func<TTarget, InputCommandOrigin, CancellationToken, UniTask<InputInvocationResult>> invoke)
      where TTarget : class => new InputCommand(id, target, state,
        (actualTarget, origin, cancellation) => invoke((TTarget)actualTarget, origin, cancellation));

    public static InputCommand CreateWithContext<TTarget>(InputCommandId id, TTarget target, InputCommandState state,
      Func<TTarget, InputCommandInvocationContext, CancellationToken, UniTask<InputInvocationResult>> invoke)
      where TTarget : class
    {
      if (invoke == null) throw new ArgumentNullException(nameof(invoke));
      var command = Create<TTarget>(id, target, state,
        (actualTarget, origin, cancellation) => invoke(actualTarget, new InputCommandInvocationContext(origin, null), cancellation));
      command.InvokeWithContext = (actualTarget, context, cancellation) => invoke((TTarget)actualTarget, context, cancellation);
      return command;
    }
  }

  /// <summary>A specific authored or execution action whose overlapping controls conflict with a claim.</summary>
  public readonly struct InputActionConflict
  {
    public InputActionConflict(InputAction action) => Action = action ?? throw new ArgumentNullException(nameof(action));
    public InputActionConflict(InputActionReference action)
      => Action = action != null && action.action != null ? action.action : throw new ArgumentNullException(nameof(action));
    public InputAction Action { get; }
  }

  public sealed class InputContextClaim
  {
    public InputContextClaim(InputRoleId role, InputAction action, InputCommand command,
      InputPropagation propagation = InputPropagation.Stop)
    {
      Role = role;
      Action = action ?? throw new ArgumentNullException(nameof(action));
      Command = command ?? throw new ArgumentNullException(nameof(command));
      Propagation = propagation;
      Conflicts = Array.Empty<InputActionConflict>();
    }

    public InputContextClaim(InputRoleId role, InputAction action, InputCommand command,
      IReadOnlyList<InputActionConflict> conflicts, InputPropagation propagation = InputPropagation.Stop)
      : this(role, action, command, propagation)
      => Conflicts = conflicts == null ? throw new ArgumentNullException(nameof(conflicts)) : new List<InputActionConflict>(conflicts);

    public InputContextClaim(InputRoleId role, InputAction action, InputCommand command,
      InputGestureId gesture, InputActivationDefinition activation,
      InputPropagation propagation = InputPropagation.Stop) : this(role, action, command, propagation)
    {
      Gesture = gesture;
      Activation = activation ?? throw new ArgumentNullException(nameof(activation));
    }

    public InputContextClaim(InputRoleId role, InputAction action, InputCommand command,
      InputGestureId gesture, InputActivationDefinition activation, IReadOnlyList<InputActionConflict> conflicts,
      InputPropagation propagation = InputPropagation.Stop) : this(role, action, command, gesture, activation, propagation)
      => Conflicts = conflicts == null ? throw new ArgumentNullException(nameof(conflicts)) : new List<InputActionConflict>(conflicts);

    internal InputRoleId Role { get; }
    internal InputAction Action { get; }
    internal InputCommand Command { get; }
    internal InputPropagation Propagation { get; }
    internal InputGestureId Gesture { get; }
    internal InputActivationDefinition Activation { get; }
    internal IReadOnlyList<InputActionConflict> Conflicts { get; }
    internal IInputValueHandler ValueHandler { get; set; }
    // Native-exclusive claims participate in ownership but never invoke a command.
    internal NativeFocusTarget NativeTarget { get; set; }
  }

  internal sealed class NativeFocusTarget
  {
    public NativeFocusTarget(UnityEngine.EventSystems.EventSystem endpoint, UnityEngine.GameObject selected)
    { Endpoint = endpoint; Selected = selected; }
    public UnityEngine.EventSystems.EventSystem Endpoint { get; }
    public UnityEngine.GameObject Selected { get; }
    public bool IsSelected => Endpoint != null && Endpoint.isActiveAndEnabled &&
      ReferenceEquals(UnityEngine.EventSystems.EventSystem.current, Endpoint) && Selected != null &&
      Selected.activeInHierarchy && ReferenceEquals(Endpoint.currentSelectedGameObject, Selected);
    // Unity calls old OnDeselect before selecting the replacement. Retain the
    // old owner until the synchronous selection transition has completed.
    public bool IsCurrent => IsSelected || (Endpoint != null && Endpoint.isActiveAndEnabled &&
      ReferenceEquals(UnityEngine.EventSystems.EventSystem.current, Endpoint) && Endpoint.alreadySelecting &&
      Selected != null && Selected.activeInHierarchy);
  }

  public sealed class InputContextSpec
  {
    public InputContextSpec(object owner, InputContextId id, int priority, bool modal, bool focused,
      IReadOnlyList<InputContextClaim> claims, IInputContextLease parent = null,
      IReadOnlyCollection<InputRoleId> allowedPropagation = null, CancellationToken lifetime = default,
      IReadOnlyList<InputCommand> directCommands = null)
    {
      Owner = owner ?? throw new ArgumentNullException(nameof(owner));
      Id = id;
      Priority = priority;
      Modal = modal;
      Focused = focused;
      Claims = new List<InputContextClaim>(claims ?? throw new ArgumentNullException(nameof(claims)));
      Parent = parent;
      AllowedPropagation = allowedPropagation == null ? null : new List<InputRoleId>(allowedPropagation);
      Lifetime = lifetime;
      DirectCommands = directCommands == null ? (IReadOnlyList<InputCommand>)Array.Empty<InputCommand>() : new List<InputCommand>(directCommands);
    }
    internal object Owner { get; }
    internal InputContextId Id { get; }
    internal int Priority { get; }
    internal bool Modal { get; }
    internal bool Focused { get; }
    internal IReadOnlyList<InputContextClaim> Claims { get; }
    internal IInputContextLease Parent { get; }
    internal IReadOnlyCollection<InputRoleId> AllowedPropagation { get; }
    internal CancellationToken Lifetime { get; }
    internal IReadOnlyList<InputCommand> DirectCommands { get; }
  }

  public readonly struct InputInvocationFault
  {
    internal InputInvocationFault(InputContextId context, InputCommandId command,
      InputCommandOrigin origin, Exception exception)
    {
      Context = context;
      Command = command;
      Origin = origin;
      Exception = exception;
    }
    public InputContextId Context { get; }
    public InputCommandId Command { get; }
    public InputCommandOrigin Origin { get; }
    public Exception Exception { get; }
  }

  public interface IInputContextLease : IDisposable
  {
    InputContextId Context { get; }
    bool IsActive { get; }
    bool TryReplace(InputContextSpec replacement, out string error);
  }

  /// <summary>Updates command presentation and availability without replacing their ownership generation.</summary>
  public interface IInputContextStateUpdater
  {
    bool TryUpdateCommandStates(IReadOnlyDictionary<InputCommandId, InputCommandState> updates, out string error);
  }
  /// <summary>Captures state-update authority for exactly the current context generation.</summary>
  public interface IInputContextStateUpdaterSource
  {
    IInputContextStateUpdater CaptureStateUpdater();
  }

  // Internal inspection establishes only a live scoped claim, not complete consumer coverage.
  internal interface IInputGatedOwnerInspection
  {
    bool TryCaptureOwnership(IInputActionSource expectedSource, InputAction owningAction, Guid owningBindingId,
      InputAction gatedAction, Guid gatedBindingId, out Func<bool> isCurrent);
  }

  /// <summary>Observes consuming ownership of one exact execution action.</summary>
  public interface IContextualActionOwnershipWatch
  {
    /// <summary>Subscribes and synchronously reports the initial ownership state on the coordinator thread.</summary>
    IDisposable ObserveOwnedAction(InputAction authoredOrRuntime, Action<bool> observer);
  }

  /// <summary>One contextual operation to protect while a native control owns focus.</summary>
  public readonly struct NativeFocusClaim
  {
    internal NativeFocusClaim(InputRoleId role, InputAction action, IReadOnlyList<InputActionConflict> conflicts)
    { Role = role; Action = action; Conflicts = conflicts; }
    public InputRoleId Role { get; }
    public InputAction Action { get; }
    public IReadOnlyList<InputActionConflict> Conflicts { get; }
  }

  /// <summary>Registers a scoped native-selected control as an exclusive semantic input owner.</summary>
  public interface IContextualNativeExclusiveOwnership
  {
    IInputContextLease RegisterNativeExclusive(object owner, InputContextId context, int priority,
      IInputContextLease parent, InputRoleId role, InputAction action, UnityEngine.EventSystems.EventSystem endpoint,
      UnityEngine.GameObject selectedControl, IReadOnlyList<InputActionConflict> conflicts);

    /// <summary>Finds the safe enclosing context for the currently selected native control.</summary>
    /// <returns>False when the endpoint is invalid or the active modal cannot be associated with the control.</returns>
    bool TryFindNativeContextParent(UnityEngine.EventSystems.EventSystem endpoint, UnityEngine.GameObject selectedControl,
      out IInputContextLease parent);

    /// <summary>Invalidates the native-focus snapshot when contexts or command states change.</summary>
    Observable<Unit> NativeFocusClaimsChanged { get; }

    /// <summary>Returns eligible contextual roles and exact actions without including native owners.</summary>
    IReadOnlyList<NativeFocusClaim> CaptureNativeFocusClaims(UnityEngine.EventSystems.EventSystem endpoint,
      UnityEngine.GameObject selectedControl, IInputContextLease parent);
  }

  public interface IContextualInputCoordinator : IDisposable
  {
    IInputContextLease Register(InputContextSpec spec);
    Observable<InputInvocationFault> InvocationFaults { get; }
    UniTask<InputInvocationResult> TryInvokeAsync(IInputContextLease context, InputCommandId command,
      InputCommandOrigin origin, CancellationToken cancellation = default);
  }

  // Internal observation authority: presentation never reconstructs a claim from an ID.
  internal readonly struct InputContributionAuthority
  {
    internal InputContributionAuthority(object owner, object candidate, long version)
    { Owner = owner; Candidate = candidate; Version = version; }
    internal object Owner { get; }
    internal object Candidate { get; }
    internal long Version { get; }
  }

  internal readonly struct InputContextContribution
  {
    internal InputContextContribution(InputContributionAuthority authority, InputContextId context,
      InputRoleId? role, InputCommand command, InputAction action,
      InputActivationDefinition activation, CancellationToken lifetime, InputCommandState state,
      ResolvedActivationState activationState, InputGestureId? gesture = null)
    {
      Authority = authority; Context = context; Role = role; CommandId = command.Id; Gesture = gesture;
      Target = command.Target; State = state; Action = action;
      Activation = activation; Lifetime = lifetime; ActivationState = activationState;
    }
    internal InputContributionAuthority Authority { get; }
    internal InputContextId Context { get; }
    internal InputRoleId? Role { get; }
    internal InputGestureId? Gesture { get; }
    internal InputCommandId CommandId { get; }
    internal object Target { get; }
    internal InputCommandState State { get; }
    internal InputAction Action { get; }
    internal InputActivationDefinition Activation { get; }
    internal ResolvedActivationState ActivationState { get; }
    internal CancellationToken Lifetime { get; }
  }

  /// <summary>Schedules nonblocking cleanup on the coordinator's owning thread.</summary>
  /// <remarks>A dispatcher must remain available for the lifetime of registrations it accepts.</remarks>
  public interface IInputOwnerDispatcher
  {
    bool IsAvailable { get; }
    bool IsOwnerThread { get; }
    bool TryPost(Action action);
  }

  public sealed class ContextualInputCoordinator : IContextualInputCoordinator, IContextualActionOwnershipWatch, IContextualNativeExclusiveOwnership, IInputStateChangeMonitor
  {
    private readonly Subject<InputInvocationFault> faults = new Subject<InputInvocationFault>();
    private readonly Subject<Unit> contextChanged = new Subject<Unit>();
    private readonly IInputActionSource source;
    private readonly InputOwnershipService sourceOwnership;
    private readonly InputActionConflictBoundary conflictBoundary;
    private bool captureActive;
    private readonly IDisposable conflictResolver;
    private readonly IInputOwnerDispatcher ownerDispatcher;
    private readonly IInputGestureScheduler gestureScheduler;
    private readonly int ownerThread;
    private readonly List<Lease> leases = new List<Lease>();
    private readonly HashSet<object> directClaims = new HashSet<object>();
    private readonly Dictionary<InputAction, int> subscriptions = new Dictionary<InputAction, int>();
    private readonly Dictionary<InputControl, Gesture> gestures = new Dictionary<InputControl, Gesture>();
    private readonly Dictionary<InputAction, ValueGesture> valueGestures = new Dictionary<InputAction, ValueGesture>();
    private readonly Dictionary<InputAction, ValueGesture> pendingValueTerminals = new Dictionary<InputAction, ValueGesture>();
    private readonly Dictionary<InputAction, ValueActionFence> valueActionFences = new Dictionary<InputAction, ValueActionFence>();
    private readonly Dictionary<InputAction, long> valueEventVersions = new Dictionary<InputAction, long>();
    private readonly Dictionary<InputAction, ValueGesture> pendingValueInterruptions = new Dictionary<InputAction, ValueGesture>();
    private readonly Dictionary<long, ValueGesture> valueMonitors = new Dictionary<long, ValueGesture>();
    private readonly List<ActiveInvocation> activeInvocations = new List<ActiveInvocation>();
    private long nextMonitorIndex, nextValueEventVersion;
    private bool watchingGestureDevices;
    private bool watchingTransferFocus;
    private bool watchingReconnectState;
    private bool watchingActivationActions;
    private bool watchingValueDevices;
    private bool watchingValueInterruptionUpdates;
    private bool disposed;
    private long nextSerial;
    private long ownershipVersion;

    public ContextualInputCoordinator(IInputActionSource source)
    {
      this.source = source ?? throw new ArgumentNullException(nameof(source));
      sourceOwnership = (source as IInputOwnershipSource)?.Ownership;
      conflictBoundary = sourceOwnership?.Conflicts;
      if (conflictBoundary != null) conflictResolver = conflictBoundary.Register(OwnsConflictingAction);
      ownerThread = Thread.CurrentThread.ManagedThreadId;
      var unityContext = PlayerLoopHelper.UnitySynchronizationContext;
      if (unityContext != null && PlayerLoopHelper.MainThreadId == ownerThread)
        ownerDispatcher = new UnityOwnerDispatcher(unityContext, ownerThread);
      if (sourceOwnership != null)
      {
        captureActive = sourceOwnership.IsCapturing;
        sourceOwnership.Changed += OnSourceOwnershipChanged;
      }
    }

    public ContextualInputCoordinator(IInputActionSource source, IInputOwnerDispatcher dispatcher) : this(source)
      => ownerDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    public ContextualInputCoordinator(IInputActionSource source, IInputOwnerDispatcher dispatcher,
      IInputGestureScheduler scheduler) : this(source, dispatcher)
    {
      gestureScheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
    }

    public Observable<InputInvocationFault> InvocationFaults => faults;
    internal Observable<Unit> ContextChanged => contextChanged;
    public Observable<Unit> NativeFocusClaimsChanged => contextChanged;

    public IDisposable ObserveOwnedAction(InputAction authoredOrRuntime, Action<bool> observer)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Action ownership must be observed on the owner thread.");
      if (disposed) throw new ObjectDisposedException(nameof(ContextualInputCoordinator));
      if (authoredOrRuntime == null) throw new ArgumentNullException(nameof(authoredOrRuntime));
      if (observer == null) throw new ArgumentNullException(nameof(observer));
      var action = source.ResolveRuntimeAction(authoredOrRuntime);
      if (action == null) throw new ArgumentException("The action could not be resolved.", nameof(authoredOrRuntime));
      var watch = new ActionOwnershipWatch(this, action, observer);
      try { watch.Start(); }
      catch { watch.Dispose(); throw; }
      return watch;
    }

    private bool HasConsumingActionOwner(InputAction action)
    {
      if (disposed) return false;
      // Capture owns native Cancel even if the previously focused contextual
      // owner is temporarily ineligible. The rebinder sees raw input itself.
      if (sourceOwnership != null && sourceOwnership.IsCapturing) return true;
      var modal = ActiveModal();
      foreach (var lease in leases)
      {
        if (!IsHierarchyActive(lease)) continue;
        foreach (var claim in lease.Claims)
        {
          if (!ReferenceEquals(claim.Action, action) || !IsNativeTargetCurrent(claim)) continue;
          var candidate = new Candidate(lease, claim, modal);
          if (!CanInvoke(candidate, false) || HasPreferredNativeOwner(candidate, modal)) continue;
          // A native owner consumes contextual competitors while yielding this
          // exact action back to its native endpoint.
          if (claim.Claim.NativeTarget != null) continue;
          var state = candidate.State;
          if (!state.Visible || !state.Enabled || claim.Claim.Propagation != InputPropagation.ContinueAfterInvocation)
            return true;
        }
      }
      return false;
    }

    private sealed class ActionOwnershipWatch : IDisposable
    {
      private readonly ContextualInputCoordinator owner;
      private readonly InputAction action;
      private readonly Action<bool> observer;
      private IDisposable subscription;
      private bool disposed, initializing, refreshing, refreshPending, hasValue, lastValue;
      internal ActionOwnershipWatch(ContextualInputCoordinator owner, InputAction action, Action<bool> observer)
      { this.owner = owner; this.action = action; this.observer = observer; }
      internal void Start()
      {
        subscription = owner.contextChanged.Subscribe(_ => Refresh());
        initializing = true;
        try { Refresh(); }
        finally { initializing = false; }
      }
      private void Refresh()
      {
        if (disposed) return;
        if (refreshing) { refreshPending = true; return; }
        refreshing = true;
        try
        {
          do
          {
            refreshPending = false;
            bool value = owner.HasConsumingActionOwner(action);
            if (hasValue && value == lastValue) continue;
            try { observer(value); }
            catch (Exception exception)
            {
              if (initializing) throw;
              Serilog.Log.Error(exception, "Native action ownership observer failed");
              continue;
            }
            hasValue = true;
            lastValue = value;
          } while (refreshPending && !disposed);
        }
        finally { refreshing = false; }
      }
      public void Dispose()
      {
        if (disposed) return;
        if (Thread.CurrentThread.ManagedThreadId != owner.ownerThread)
          throw new InvalidOperationException("Action ownership observations must be disposed on the owner thread.");
        disposed = true;
        subscription?.Dispose();
        subscription = null;
      }
    }

    internal IReadOnlyList<InputContextContribution> CaptureContributions(IInputContextLease view)
    {
      if (disposed || !(view is Lease root) || !ReferenceEquals(root.Coordinator, this) || !IsHierarchyActive(root))
        return Array.Empty<InputContextContribution>();
      var result = new List<InputContextContribution>();
      var modal = ActiveModal();
      foreach (var lease in leases)
      {
        if (!IsHierarchyActive(lease) ||
            !(ReferenceEquals(lease, root) || (lease.Spec.Focused && IsDescendant(lease, root)))) continue;
        foreach (var claim in lease.Claims)
        {
          if (claim.Claim.NativeTarget != null) continue;
          var candidate = new Candidate(lease, claim, modal);
          if (!CanInvoke(candidate, false)) continue;
          result.Add(new InputContextContribution(new InputContributionAuthority(this, candidate, ownershipVersion),
            lease.Context, claim.Claim.Role, candidate.Command, claim.Action,
            claim.Claim.Activation ?? claim.Claim.ValueHandler?.Repeat, candidate.Token, candidate.State,
            claim.ActivationState, claim.Claim.Gesture));
        }
        foreach (var command in lease.Spec.DirectCommands)
        {
          var candidate = new Candidate(lease, command, modal);
          if (!CanInvoke(candidate, false)) continue;
          result.Add(new InputContextContribution(new InputContributionAuthority(this, candidate, ownershipVersion),
            lease.Context, null, command, null, null, candidate.Token, candidate.State, default));
        }
      }
      return result.AsReadOnly();
    }

    internal UniTask<InputInvocationResult> TryInvokeContributionAsync(InputContributionAuthority authority,
      InputCommandOrigin origin, CancellationToken cancellation = default)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Contextual input invocation must begin on the owner thread.");
      if (disposed || !ReferenceEquals(authority.Owner, this) || authority.Version != ownershipVersion ||
          !(authority.Candidate is Candidate candidate) || !CanInvoke(candidate, false))
        return UniTask.FromResult(InputInvocationResult.NotOwned);
      if (RequiresGesture(candidate, origin)) return UniTask.FromResult(InputInvocationResult.Unavailable);
      return InvokeCandidateAsync(candidate, origin, cancellation, CancellationToken.None, false);
    }

    // Direct contacts retain the exact candidate, generation and modal boundary from press to click.
    internal bool TryBeginDirect(IInputContextLease context, InputCommandId id, out object authority,
      out object holdAuthority, out InputActivationDefinition activation)
    {
      authority = null;
      holdAuthority = null;
      activation = null;
      if (Thread.CurrentThread.ManagedThreadId != ownerThread || disposed || !(context is Lease lease) ||
          !ReferenceEquals(lease.Coordinator, this) || !IsHierarchyActive(lease)) return false;
      ResolvedClaim selected = null;
      foreach (var claim in lease.Claims)
      {
        if (claim.Claim.NativeTarget != null || !claim.Claim.Command.Id.Equals(id)) continue;
        if (selected != null) return false;
        selected = claim;
      }
      InputCommand direct = null;
      if (selected == null)
        foreach (var command in lease.Spec.DirectCommands) if (command.Id.Equals(id)) { direct = command; break; }
      if (selected == null && direct == null) return false;
      var modal = ActiveModal();
      var candidate = selected != null ? new Candidate(lease, selected, modal) : new Candidate(lease, direct, modal);
      if (selected?.Claim.ValueHandler != null) return false;
      activation = selected?.Claim.Activation;
      Candidate hold = null;
      if (activation is InputTapHoldActivation tapHold)
      {
        if (!tapHold.TryGetRoles(out var tapRole, out var holdRole)) return false;
        Candidate tap = null;
        foreach (var claim in lease.Claims)
        {
          if (claim.Claim.NativeTarget != null ||
              !claim.Claim.Gesture.Equals(selected.Claim.Gesture) ||
              !ReferenceEquals(claim.Action, selected.Action) ||
              !ReferenceEquals(claim.Claim.Activation, tapHold)) continue;
          if (claim.Claim.Role.Equals(tapRole)) tap = new Candidate(lease, claim, modal);
          if (claim.Claim.Role.Equals(holdRole)) hold = new Candidate(lease, claim, modal);
        }
        if (tap == null || hold == null || (!IsDirectAvailable(tap) && !IsDirectAvailable(hold))) return false;
        candidate = tap;
      }
      else if (!IsDirectAvailable(candidate)) return false;
      var key = (object)candidate.Claim ?? candidate.Command;
      if (directClaims.Contains(key) || (hold != null && directClaims.Contains(hold.Claim))) return false;
      directClaims.Add(key);
      if (hold != null) directClaims.Add(hold.Claim);
      authority = candidate;
      holdAuthority = hold;
      return true;
    }

    internal IInputGestureScheduler DirectScheduler => gestureScheduler;

    internal void DispatchDirectDeadline(Action continuation)
    {
      if (Thread.CurrentThread.ManagedThreadId == ownerThread) continuation();
      else if (ownerDispatcher != null && ownerDispatcher.IsAvailable) ownerDispatcher.TryPost(continuation);
    }

    private static bool RequiresGesture(Candidate candidate, InputCommandOrigin origin)
    {
      var activation = candidate.Claim?.Claim.Activation;
      if (activation is InputHoldActivation) return origin != InputCommandOrigin.Programmatic;
      return (origin == InputCommandOrigin.Pointer || origin == InputCommandOrigin.Touch) &&
        (activation is InputReleaseCommitActivation || activation is InputTapHoldActivation);
    }

    internal CancellationToken DirectLifetime(object authority) => ((Candidate)authority).Token;
    internal void RetireDirect(object authority)
    {
      if (authority is Candidate candidate) directClaims.Remove((object)candidate.Claim ?? candidate.Command);
    }

    private bool IsDirectAvailable(Candidate candidate)
      => !disposed && candidate != null && CanInvoke(candidate, false) && candidate.State.Visible && candidate.State.Enabled;

    internal bool DirectIsCurrent(object authority) => IsDirectAvailable(authority as Candidate);

    // A handoff is accepted only during the exact opening invocation. A modal
    // registration may already have cancelled its old dispatch token, but the
    // held control and its physical fence still belong to this Gesture.
    internal bool TryTransferGesture(IInputContextLease openingOwner, InputGestureId id,
      IInputContextLease destinationOwner, InputCommandId release, InputCommandId? cancellation)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread || disposed ||
          !(openingOwner is Lease opening) || !(destinationOwner is Lease destination) ||
          !ReferenceEquals(opening.Coordinator, this) || !ReferenceEquals(destination.Coordinator, this) ||
          !IsHierarchyActive(opening) || !IsHierarchyActive(destination) || sourceOwnership?.IsCapturing == true ||
          (cancellation.HasValue && cancellation.Value.Equals(release))) return false;
      Gesture matched = null;
      foreach (var current in gestures.Values)
      {
        var pressed = current.PressCandidate;
        if (!current.Executing || !current.Dispatched || current.TransferUsed || current.DeviceLost ||
            current.PhysicalReleased || pressed == null || !ReferenceEquals(pressed.Lease, opening) ||
            pressed.Generation != opening.Generation || !pressed.Claim.Claim.Gesture.Equals(id) ||
            !(current.Control is ButtonControl button) || !button.isPressed) continue;
        // Unity calls canceled handlers before it publishes ActionDisabled.
        if (pressed.Claim.Action.phase == InputActionPhase.Canceled) continue;
        if (current.PressCancelled &&
            (!ReferenceEquals(current.SuppressingModal, destination) ||
             current.SuppressingModalGeneration != destination.Generation ||
             !ReferenceEquals(ActiveModal(), destination) ||
             sourceOwnership?.CanContinueModalHandoff(pressed.Claim.Action) != true)) continue;
        if (matched != null) return false;
        matched = current;
      }
      if (matched == null || !TryTransferCandidate(destination, release, out var releaseCandidate)) return false;
      Candidate cancellationCandidate = null;
      if (cancellation.HasValue && !TryTransferCandidate(destination, cancellation.Value, out cancellationCandidate)) return false;
      matched.TransferUsed = true;
      matched.Transfer = new GestureTransfer(releaseCandidate, cancellationCandidate);
      RefreshTransferFocusSubscription();
      RefreshActivationActionSubscription();
      return true;
    }

    private bool TryTransferCandidate(Lease lease, InputCommandId id, out Candidate candidate)
    {
      candidate = null;
      foreach (var item in lease.Claims)
      {
        if (!item.Claim.Command.Id.Equals(id)) continue;
        if (item.Claim.NativeTarget != null || item.Claim.ValueHandler != null) return false;
        candidate = new Candidate(lease, item, ActiveModal());
        break;
      }
      if (candidate == null)
        foreach (var command in lease.Spec.DirectCommands)
          if (command.Id.Equals(id)) { candidate = new Candidate(lease, command, ActiveModal()); break; }
      return candidate != null && CanInvoke(candidate, false) && candidate.State.Visible && candidate.State.Enabled;
    }

    private void FinishTransferredGesture(Gesture gesture, bool cancelled)
    {
      var transfer = gesture.Transfer;
      if (transfer == null) return;
      gesture.Transfer = null; // Retire before callbacks can reenter.
      RefreshTransferFocusSubscription();
      RefreshActivationActionSubscription();
      var target = cancelled ? transfer.Cancellation : transfer.Release;
      if (target == null || !CanInvoke(target, false) || !target.State.Visible || !target.State.Enabled) return;
      ObserveTransferredInvocation(target, gesture.Origin, gesture.Control).Forget();
    }

    private async UniTask ObserveTransferredInvocation(Candidate candidate, InputCommandOrigin origin, InputControl control)
    {
      try { await InvokeCandidateAsync(candidate, origin, CancellationToken.None, CancellationToken.None, false, sourceControl: control); }
      catch (Exception exception) { Serilog.Log.Error(exception, "Transferred input invocation failed."); }
    }

    private void RefreshTransferFocusSubscription()
    {
      bool needed = false;
      if (!disposed)
        foreach (var gesture in gestures.Values)
          if (gesture.Transfer != null) { needed = true; break; }
      if (needed == watchingTransferFocus) return;
      if (needed) UnityEngine.Application.focusChanged += OnTransferFocusChanged;
      else UnityEngine.Application.focusChanged -= OnTransferFocusChanged;
      watchingTransferFocus = needed;
    }

    private void OnTransferFocusChanged(bool focused)
    {
      if (focused || disposed) return;
      foreach (var gesture in new List<Gesture>(gestures.Values))
        FinishTransferredGesture(gesture, true);
    }

    internal void PublishDirectState(object authority, object holdAuthority, ResolvedActivationState state)
    {
      bool SetState(object target)
      {
        if (!(target is Candidate candidate) || candidate.Claim == null || !IsHierarchyActive(candidate.Lease) ||
            candidate.Lease.Generation != candidate.Generation || !candidate.Lease.Claims.Contains(candidate.Claim))
          return false;
        candidate.Claim.ActivationState = state;
        return true;
      }
      if (SetState(authority) | SetState(holdAuthority)) PublishStateChange();
    }

    internal UniTask<InputInvocationResult> InvokeDirectAsync(object authority, InputCommandOrigin origin,
      CancellationToken cancellation, CancellationToken gestureCancellation)
    {
      if (!DirectIsCurrent(authority)) return UniTask.FromResult(InputInvocationResult.NotOwned);
      return InvokeCandidateAsync((Candidate)authority, origin, cancellation, gestureCancellation, false);
    }

    private void OnSourceOwnershipChanged()
    {
      if (disposed || sourceOwnership == null) return;
      bool capturing = sourceOwnership.IsCapturing;
      if (captureActive == capturing) return;
      captureActive = capturing;
      try
      {
        // Capture can end inside an earlier action callback in the same input
        // update. Fence currently actuated controls before later callbacks run.
        QuarantineHeldContextControls();
        if (capturing)
        {
          foreach (var gesture in new List<Gesture>(gestures.Values))
          {
            gesture.SuppressingModal = null;
            FinishTransferredGesture(gesture, true);
            CancelActivation(gesture, InputActivationCancellationReason.CaptureInterrupted);
            CancelPressActivation(gesture, InputActivationCancellationReason.CaptureInterrupted);
            gesture.Cancel();
          }
          foreach (var value in new List<ValueGesture>(valueGestures.Values))
            StopValueGesture(value, InputActivationCancellationReason.CaptureInterrupted);
          ReconcileOwnership();
        }
        PublishOwnershipChange();
      }
      catch (Exception exception)
      {
        // An observer must not throw through acquisition and strand the capture.
        Serilog.Log.Error(exception, "Contextual input could not reconcile rebinding capture");
      }
    }

    private void QuarantineHeldContextControls()
    {
      if (sourceOwnership == null) return;
      foreach (var action in new List<InputAction>(subscriptions.Keys))
        foreach (var control in action.controls) sourceOwnership.QuarantineControl(control);
    }

    private void PublishOwnershipChange()
    {
      ownershipVersion++;
      if (disposed) return;
      try { contextChanged.OnNext(Unit.Default); }
      catch (Exception exception) { Serilog.Log.Error(exception, "Contextual input observer failed"); }
    }

    private void PublishStateChange()
    {
      if (disposed) return;
      try { contextChanged.OnNext(Unit.Default); }
      catch (Exception exception) { Serilog.Log.Error(exception, "Contextual input observer failed"); }
    }

    public IInputContextLease RegisterNativeExclusive(object owner, InputContextId context, int priority,
      IInputContextLease parent, InputRoleId role, InputAction action, UnityEngine.EventSystems.EventSystem endpoint,
      UnityEngine.GameObject selectedControl, IReadOnlyList<InputActionConflict> conflicts)
    {
      if (owner == null) throw new ArgumentNullException(nameof(owner));
      if (action == null) throw new ArgumentNullException(nameof(action));
      var target = new NativeFocusTarget(endpoint, selectedControl);
      if (!target.IsSelected || endpoint.currentInputModule == null)
        throw new InvalidOperationException("The native endpoint must currently select the active control.");
      var modal = ActiveModal();
      if (modal != null && (!(parent is Lease parentLease) || !IsHierarchyActive(parentLease) ||
          !WithinModal(parentLease, modal)))
        throw new InvalidOperationException("The native owner requires a parent inside the active modal.");
      var command = InputCommand.Create<UnityEngine.GameObject>(new InputCommandId(Guid.NewGuid()), selectedControl,
        new InputCommandState(true, true), (_, __, ___) => UniTask.FromResult(InputInvocationResult.NotOwned));
      var claim = new InputContextClaim(role, action, command, conflicts ?? Array.Empty<InputActionConflict>())
      { NativeTarget = target };
      return Register(new InputContextSpec(owner, context, priority, false, true, new[] { claim }, parent));
    }

    public bool TryFindNativeContextParent(UnityEngine.EventSystems.EventSystem endpoint, UnityEngine.GameObject selectedControl,
      out IInputContextLease parent)
    {
      parent = null;
      if (disposed || Thread.CurrentThread.ManagedThreadId != ownerThread ||
          !new NativeFocusTarget(endpoint, selectedControl).IsSelected || endpoint.currentInputModule == null) return false;
      var modal = ActiveModal();
      if (modal != null && !OwnerContains(modal.Spec.Owner, selectedControl, out _)) return false;
      Lease best = null;
      int bestDistance = int.MaxValue;
      foreach (var candidate in leases)
      {
        if (!IsHierarchyActive(candidate) || IsNativeLease(candidate) ||
            (modal != null && !WithinModal(candidate, modal)) ||
            !OwnerContains(candidate.Spec.Owner, selectedControl, out var distance)) continue;
        if (distance < bestDistance || (distance == bestDistance &&
            (best == null || candidate.Spec.Priority > best.Spec.Priority ||
             (candidate.Spec.Priority == best.Spec.Priority && candidate.Serial > best.Serial))))
        { best = candidate; bestDistance = distance; }
      }
      parent = best;
      return modal == null || best != null;
    }

    public IReadOnlyList<NativeFocusClaim> CaptureNativeFocusClaims(UnityEngine.EventSystems.EventSystem endpoint,
      UnityEngine.GameObject selectedControl, IInputContextLease parent)
    {
      if (!TryFindNativeContextParent(endpoint, selectedControl, out var currentParent) ||
          !ReferenceEquals(parent, currentParent)) return Array.Empty<NativeFocusClaim>();
      var modal = ActiveModal();
      var values = new List<NativeFocusClaim>();
      foreach (var lease in leases)
      {
        if (!IsHierarchyActive(lease)) continue;
        foreach (var claim in lease.Claims)
        {
          if (claim.Claim.NativeTarget != null || !HasNonPointerControl(claim)) continue;
          var candidate = new Candidate(lease, claim, modal);
          if (!CanInvokeIgnoringNative(candidate)) continue;
          int index = values.FindIndex(value => value.Role.Equals(claim.Claim.Role) &&
            ReferenceEquals(value.Action, claim.Action));
          var conflicts = new List<InputActionConflict>();
          if (index >= 0) conflicts.AddRange(values[index].Conflicts);
          foreach (var conflict in claim.Conflicts)
          {
            bool exists = false;
            foreach (var previous in conflicts) if (ReferenceEquals(previous.Action, conflict)) { exists = true; break; }
            if (!exists) conflicts.Add(new InputActionConflict(conflict));
          }
          var value = new NativeFocusClaim(claim.Claim.Role, claim.Action, conflicts.AsReadOnly());
          if (index < 0) values.Add(value); else values[index] = value;
        }
      }
      return values.AsReadOnly();
    }

    private static bool HasNonPointerControl(ResolvedClaim claim)
    {
      foreach (var control in claim.Action.controls)
        if (!(control.device is UnityEngine.InputSystem.Pointer)) return true;
      return false;
    }

    private bool HasPreferredNativeOwner(Candidate candidate, Lease modal)
    {
      if (candidate.Claim.Claim.NativeTarget != null) return false;
      foreach (var owner in leases)
      {
        if (!IsHierarchyActive(owner)) continue;
        foreach (var claim in owner.Claims)
        {
          if (claim.Claim.NativeTarget == null || !IsNativeTargetCurrent(claim) ||
              !ReferenceEquals(claim.Action, candidate.Claim.Action) ||
              !claim.Claim.Role.Equals(candidate.Claim.Claim.Role) ||
              (!WithinModal(owner, modal) && !AllowsPropagation(modal, claim.Claim.Role))) continue;
          if (IsDescendant(owner, candidate.Lease)) return true;
          if (IsDescendant(candidate.Lease, owner)) continue;
          bool inModal = WithinModal(owner, modal);
          if ((inModal && !candidate.InModal) || (inModal == candidate.InModal &&
              (owner.Spec.Priority > candidate.Lease.Spec.Priority ||
               (owner.Spec.Priority == candidate.Lease.Spec.Priority && owner.Serial > candidate.Lease.Serial))))
            return true;
        }
      }
      return false;
    }

    private bool CanInvokeIgnoringNative(Candidate candidate)
    {
      var lease = candidate.Lease;
      if (disposed || !IsHierarchyActive(lease) || lease.Generation != candidate.Generation ||
          candidate.Token.IsCancellationRequested) return false;
      var modal = ActiveModal();
      if (!ReferenceEquals(modal, candidate.Modal) || (modal != null && modal.Generation != candidate.ModalGeneration))
        return false;
      if (HasFocusedDescendantClaim(lease, candidate.Claim.Claim.Role, modal, true) ||
          HasPreferredFocusedSibling(candidate, modal, true)) return false;
      if (WithinModal(lease, modal)) return true;
      return AllowsPropagation(modal, candidate.Claim.Claim.Role);
    }

    private static bool IsNativeLease(Lease lease)
    {
      foreach (var claim in lease.Claims) if (claim.Claim.NativeTarget != null) return true;
      return false;
    }

    private static bool OwnerContains(object owner, UnityEngine.GameObject selected, out int distance)
    {
      distance = 0;
      var root = owner is UnityEngine.GameObject gameObject ? gameObject :
        owner is UnityEngine.Component component && component != null ? component.gameObject : null;
      if (root == null || selected == null) return false;
      for (var current = selected.transform; current != null; current = current.parent, distance++)
        if (ReferenceEquals(current.gameObject, root)) return true;
      return false;
    }

    private static bool IsNativeTargetCurrent(ResolvedClaim claim)
      => claim.Claim.NativeTarget == null || claim.Claim.NativeTarget.IsCurrent;

    public IInputContextLease Register(InputContextSpec spec)
    {
      if (disposed) throw new ObjectDisposedException(nameof(ContextualInputCoordinator));
      if (spec == null) throw new ArgumentNullException(nameof(spec));
      if (spec.Lifetime.CanBeCanceled &&
          (ownerDispatcher == null || !ownerDispatcher.IsAvailable || !ownerDispatcher.IsOwnerThread))
        throw new InvalidOperationException("A verified owner-thread dispatcher is required for a cancellable context lifetime.");
      if (spec.Parent != null &&
          (!(spec.Parent is Lease parent) || !ReferenceEquals(parent.Coordinator, this) || !parent.IsActive))
        throw new ArgumentException("The parent must be an active lease from this coordinator.", nameof(spec));

      var claims = PrepareClaims(spec);
      AddSubscriptions(claims);
      var lease = new Lease(this, spec, claims, ++nextSerial);
      leases.Add(lease);
      lease.BindOwnerLifetime();
      if (lease.IsActive) lease.UpdateModalOwnership(spec.Modal);
      ReconcileOwnership();
      PublishOwnershipChange();
      return lease;
    }

    private List<ResolvedClaim> PrepareClaims(InputContextSpec spec)
    {
      var claims = new List<ResolvedClaim>(spec.Claims.Count);
      var roles = new HashSet<InputRoleId>();
      var commands = new HashSet<InputCommandId>();
      foreach (var claim in spec.Claims)
      {
        if (claim == null) throw new ArgumentException("A claim cannot be null.", nameof(spec));
        if (!roles.Add(claim.Role)) throw new ArgumentException("A role cannot be claimed twice.", nameof(spec));
        if (!commands.Add(claim.Command.Id)) throw new ArgumentException("A command ID cannot be contributed twice.", nameof(spec));
        var action = source.ResolveRuntimeAction(claim.Action);
        if (action == null) throw new ArgumentException("A claim could not be resolved.", nameof(spec));
        if (claim.ValueHandler != null)
        {
          if (action.type != InputActionType.Value && action.type != InputActionType.PassThrough)
            throw new ArgumentException("A typed value claim requires a Value or PassThrough action.", nameof(spec));
          var repeat = claim.ValueHandler.Repeat;
          if (repeat != null && (!IsFinitePositive(repeat.InitialDelaySeconds) || !IsFinitePositive(repeat.RepeatIntervalSeconds) ||
              float.IsNaN(repeat.ActuationThreshold) || float.IsInfinity(repeat.ActuationThreshold) || repeat.ActuationThreshold < 0f ||
              float.IsNaN(repeat.DirectionCosineThreshold) || float.IsInfinity(repeat.DirectionCosineThreshold) ||
              repeat.DirectionCosineThreshold < -1f || repeat.DirectionCosineThreshold > 1f))
            throw new ArgumentException("The authored repeat policy is invalid.", nameof(spec));
        }
        var controls = new List<InputControl>();
        foreach (var control in action.controls) controls.Add(control);
        var conflicts = new List<InputAction>();
        foreach (var conflict in claim.Conflicts)
        {
          var conflictingAction = source.ResolveRuntimeAction(conflict.Action);
          if (conflictingAction == null) throw new ArgumentException("A conflicting action could not be resolved.", nameof(spec));
          if (!conflicts.Contains(conflictingAction)) conflicts.Add(conflictingAction);
        }
        claims.Add(new ResolvedClaim(claim, action, controls, conflicts));
      }
      foreach (var command in spec.DirectCommands)
      {
        if (command == null || !commands.Add(command.Id))
          throw new ArgumentException("Direct commands must be non-null and have unique IDs within the context.", nameof(spec));
      }
      ValidateActivationGroups(claims);
      return claims;
    }

    private static void ValidateActivationGroups(List<ResolvedClaim> claims)
    {
      foreach (var claim in claims)
      {
        var activation = claim.Claim.Activation;
        if (activation == null) continue;
        if (claim.Claim.Gesture.Value == Guid.Empty)
          throw new ArgumentException("An activation requires a stable gesture ID.");
        if (claim.Claim.ValueHandler != null)
        {
          if (!(activation is InputContinuousValueActivation) && !(activation is InputRepeatActivation))
            throw new ArgumentException("A typed value claim requires a continuous or repeat activation.");
          int count = 0;
          foreach (var item in claims)
            if (item.Claim.Gesture.Equals(claim.Claim.Gesture)) count++;
          if (count != 1) throw new ArgumentException("A value gesture requires exactly one claim.");
          continue;
        }
        if (activation is InputTimedHoldActivation timing &&
            (!IsFinitePositive(timing.HoldSeconds) || float.IsNaN(timing.ProgressIntervalSeconds) ||
             float.IsInfinity(timing.ProgressIntervalSeconds) || timing.ProgressIntervalSeconds < 0f))
          throw new ArgumentException("Hold timing must use a positive duration and a non-negative progress interval.");
        if (activation is InputReleaseCommitActivation || activation is InputPressActivation ||
            activation is InputHoldActivation)
        {
          int count = 0;
          foreach (var item in claims)
            if (item.Claim.Gesture.Equals(claim.Claim.Gesture)) count++;
          if (count != 1) throw new ArgumentException("A single-command gesture requires exactly one claim.");
          continue;
        }
        if (!(activation is InputTapHoldActivation tapHold) || !tapHold.TryGetRoles(out var tap, out var hold) ||
            !IsFinitePositive(tapHold.TapLimitSeconds))
          throw new ArgumentException("The authored activation policy is unsupported or invalid.");
        int matches = 0;
        bool hasTap = false, hasHold = false;
        foreach (var item in claims)
        {
          if (!item.Claim.Gesture.Equals(claim.Claim.Gesture)) continue;
          if (!ReferenceEquals(item.Action, claim.Action) || !ReferenceEquals(item.Claim.Activation, activation))
            throw new ArgumentException("A tap/hold gesture must share its action and activation definition.");
          matches++;
          hasTap |= item.Claim.Role.Equals(tap);
          hasHold |= item.Claim.Role.Equals(hold);
        }
        if (matches != 2 || !hasTap || !hasHold)
          throw new ArgumentException("A tap/hold gesture requires its two authored roles.");
      }
    }

    private static bool IsFinitePositive(float value)
      => value > 0 && !float.IsNaN(value) && !float.IsInfinity(value);

    private void AddSubscriptions(List<ResolvedClaim> claims)
    {
      int added = 0;
      try
      {
        foreach (var claim in claims)
        {
          if (subscriptions.TryGetValue(claim.Action, out var count))
            subscriptions[claim.Action] = count + 1;
          else
          {
            claim.Action.performed += OnPerformed;
            claim.Action.canceled += OnValueCanceled;
            subscriptions.Add(claim.Action, 1);
          }
          added++;
        }
      }
      catch
      {
        for (int i = 0; i < added; i++) RemoveSubscription(claims[i].Action);
        throw;
      }
    }

    private void RemoveSubscription(InputAction action)
    {
      var count = subscriptions[action] - 1;
      if (count > 0) subscriptions[action] = count;
      else
      {
        action.performed -= OnPerformed;
        action.canceled -= OnValueCanceled;
        subscriptions.Remove(action);
        valueEventVersions.Remove(action);
        if (valueActionFences.TryGetValue(action, out var fence)) fence.Dispose();
      }
    }

    // Snapshot control state only around a potentially reentrant cancellation.
    // These values identify changes; they are never dispatched as action values.
    private sealed class ValueMutationWatch : IDisposable
    {
      private static readonly object Unknown = new object();
      private readonly InputAction action;
      private readonly Dictionary<InputControl, object> controls = new Dictionary<InputControl, object>();
      internal ValueMutationWatch(InputAction action)
      {
        this.action = action;
        foreach (var control in action.controls)
        {
          if (!control.device.added || controls.ContainsKey(control)) continue;
          controls.Add(control, Read(control));
        }
      }
      internal bool HasOtherChanges(InputControl original)
      {
        // A rebind or device change can change the resolved controls during the
        // callback. Treat that as ambiguous instead of trusting the old source.
        if (action.controls.Count != controls.Count) return true;
        foreach (var control in action.controls)
        {
          if (!controls.TryGetValue(control, out var previous)) return true;
          if (ReferenceEquals(control, original)) continue;
          var current = Read(control);
          if (ReferenceEquals(previous, Unknown) || ReferenceEquals(current, Unknown) || !Equals(previous, current)) return true;
        }
        return false;
      }
      private static object Read(InputControl control)
      {
        if (!control.device.added) return Unknown;
        try { return control.ReadValueAsObject(); }
        catch (Exception) { return Unknown; }
      }
      public void Dispose() { }
    }

    // A nested competing source cannot be reliably re-arbitrated by Unity until
    // another input event. Fence the entire action until all resolved controls
    // are neutral; only a subsequent real action event can rearm it.
    private sealed class ValueActionFence : IInputStateChangeMonitor, IDisposable
    {
      private readonly ContextualInputCoordinator owner;
      private readonly InputAction action;
      private readonly List<InputControl> controls = new List<InputControl>();
      private bool disposed;
      private bool waitingForUpdateEnd;
      private bool monitorFailed;
      private bool refreshingControls;
      internal ValueActionFence(ContextualInputCoordinator owner, InputAction action)
      {
        this.owner = owner; this.action = action;
        InputSystem.onDeviceChange += OnDeviceChange;
        InputSystem.onActionChange += OnActionChange;
        RefreshControls();
      }
      private void OnDeviceChange(InputDevice device, InputDeviceChange change)
      {
        if (change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected ||
            change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
        { RefreshControls(); TryRetire(); }
      }
      private void OnActionChange(object target, InputActionChange change)
      {
        if (change != InputActionChange.BoundControlsChanged || disposed) return;
        var map = action.actionMap;
        if (!ReferenceEquals(target, action) && !ReferenceEquals(target, map) &&
            (map == null || !ReferenceEquals(target, map.asset))) return;
        RefreshControls();
        TryRetire();
      }
      private void RefreshControls()
      {
        if (disposed || monitorFailed || refreshingControls) return;
        refreshingControls = true;
        try
        {
          // Retain previously resolved controls too: an old held source must
          // release even if a rebind removes it from the action.
          foreach (var control in action.controls)
          {
            if (!control.device.added || controls.Contains(control)) continue;
            InputState.AddChangeMonitor(control, this);
            controls.Add(control);
          }
        }
        catch (Exception exception)
        {
          // Without complete monitoring we cannot safely rearm. Keep the
          // action fenced until its owning context is retired.
          monitorFailed = true;
          Serilog.Log.Error(exception, "Unable to monitor contextual value action {Action}; it remains fenced until its context is retired.", action.name);
        }
        finally { refreshingControls = false; }
      }
      public void NotifyControlStateChanged(InputControl control, double time, InputEventPtr eventPtr, long monitorIndex) => TryRetire();
      public void NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex) { }
      internal void CheckInitialNeutral() => TryRetire();
      private void TryRetire()
      {
        if (disposed || waitingForUpdateEnd || !AllNeutral()) return;
        // The current state change may still have other action monitors to
        // dispatch. Keep them fenced through the end of this input update.
        waitingForUpdateEnd = true;
        InputSystem.onAfterUpdate += OnAfterUpdate;
      }
      private bool AllNeutral()
      {
        if (monitorFailed) return false;
        foreach (var control in controls)
          if (control.device.added && InputOwnershipService.IsHeld(control)) return false;
        return true;
      }
      private void OnAfterUpdate()
      {
        InputSystem.onAfterUpdate -= OnAfterUpdate;
        waitingForUpdateEnd = false;
        RefreshControls();
        if (!disposed && AllNeutral()) Dispose();
      }
      public void Dispose()
      {
        if (disposed) return;
        disposed = true;
        if (waitingForUpdateEnd) InputSystem.onAfterUpdate -= OnAfterUpdate;
        waitingForUpdateEnd = false;
        InputSystem.onDeviceChange -= OnDeviceChange;
        InputSystem.onActionChange -= OnActionChange;
        foreach (var control in controls)
          if (control.device.added) InputState.RemoveChangeMonitor(control, this);
        controls.Clear();
        if (owner.valueActionFences.TryGetValue(action, out var current) && ReferenceEquals(current, this))
          owner.valueActionFences.Remove(action);
      }
    }

    private bool Replace(Lease lease, InputContextSpec replacement, out string error)
    {
      error = null;
      if (disposed || !lease.IsActive) { error = "The lease is no longer active."; return false; }
      foreach (var existing in lease.Claims)
        if (existing.Claim.NativeTarget != null)
        { error = "A native-exclusive registration must be retired rather than replaced."; return false; }
      if (replacement == null || !ReferenceEquals(replacement.Owner, lease.Spec.Owner) ||
          !replacement.Id.Equals(lease.Spec.Id) || !ReferenceEquals(replacement.Parent, lease.Spec.Parent) ||
          replacement.Lifetime != lease.Spec.Lifetime)
      {
        error = "Replacement must retain its owner, context, parent and owner lifetime.";
        return false;
      }

      List<ResolvedClaim> prepared;
      try
      {
        prepared = PrepareClaims(replacement);
        AddSubscriptions(prepared);
      }
      catch (Exception exception)
      {
        error = exception.Message;
        return false;
      }

      // Replacement exposes a fresh generation while the old physical value may
      // still be held. Fence only this owner's active controls until neutral.
      // Keep the old lease intact if registering a fence fails.
      try
      {
        if (sourceOwnership != null)
          foreach (var value in new List<ValueGesture>(valueGestures.Values))
            if (ReferenceEquals(value.Candidate.Lease, lease) && value.Candidate.Generation == lease.Generation)
              sourceOwnership.QuarantineControl(value.Control);
      }
      catch (Exception exception)
      {
        foreach (var claim in prepared) RemoveSubscription(claim.Action);
        error = exception.Message;
        return false;
      }

      var oldClaims = lease.Claims;
      var oldCancellation = lease.ReplaceSnapshot(replacement, prepared);
      lease.UpdateModalOwnership(replacement.Modal);
      foreach (var claim in oldClaims) RemoveSubscription(claim.Action);
      try { oldCancellation.Cancel(); }
      catch (AggregateException exception) { UnityEngine.Debug.LogException(exception); }
      RetirePendingValueTerminals(lease, true);
      ReconcileOwnership();
      PublishOwnershipChange();
      return true;
    }

    public UniTask<InputInvocationResult> TryInvokeAsync(IInputContextLease context, InputCommandId command,
      InputCommandOrigin origin, CancellationToken cancellation = default)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Contextual input invocation must begin on the owner thread.");
      if (disposed || !(context is Lease lease) || !ReferenceEquals(lease.Coordinator, this) ||
          !IsHierarchyActive(lease)) return UniTask.FromResult(InputInvocationResult.NotOwned);
      if (cancellation.IsCancellationRequested) return UniTask.FromResult(InputInvocationResult.Cancelled);

      ResolvedClaim selected = null;
      foreach (var claim in lease.Claims)
      {
        if (claim.Claim.NativeTarget != null || !claim.Claim.Command.Id.Equals(command)) continue;
        if (selected != null) return UniTask.FromResult(InputInvocationResult.NotOwned);
        selected = claim;
      }
      InputCommand direct = null;
      if (selected == null)
        foreach (var contributed in lease.Spec.DirectCommands)
          if (contributed.Id.Equals(command)) { direct = contributed; break; }
      if (selected == null && direct == null) return UniTask.FromResult(InputInvocationResult.NotOwned);
      var candidate = selected != null ? new Candidate(lease, selected, ActiveModal()) : new Candidate(lease, direct, ActiveModal());
      if (!CanInvoke(candidate, false)) return UniTask.FromResult(InputInvocationResult.NotOwned);
      if (RequiresGesture(candidate, origin)) return UniTask.FromResult(InputInvocationResult.Unavailable);
      return InvokeCandidateAsync(candidate, origin, cancellation, CancellationToken.None, false);
    }

    private void OnPerformed(InputAction.CallbackContext context)
    {
      if (disposed || context.control == null) return;
      if (sourceOwnership != null)
      {
        if (sourceOwnership.IsCapturing)
        {
          sourceOwnership.QuarantineControl(context.control);
          return;
        }
        if (sourceOwnership.IsControlQuarantined(context.control)) return;
      }
      var candidates = BuildCandidates(context.control);
      if (candidates.Count > 0 && candidates[0].Claim.Claim.ValueHandler != null)
      {
        if (ReferenceEquals(candidates[0].Claim.Action, context.action)) OnValuePerformed(context, candidates[0]);
        return;
      }
      if (!(context.control is ButtonControl button)) return;
      if (!gestures.TryGetValue(context.control, out var gesture))
      {
        // A newly enabled pass-through action can first report the release of a
        // held opener. Only a pressed control can begin a physical gesture.
        if (!button.isPressed) return;
        gesture = new Gesture(context.control, candidates, ++nextMonitorIndex, context.time);
        InputState.AddChangeMonitor(context.control, this, gesture.MonitorIndex);
        gestures.Add(context.control, gesture);
        if (!watchingGestureDevices)
        {
          InputSystem.onDeviceChange += OnGestureDeviceChange;
          watchingGestureDevices = true;
        }
      }
      if (gesture.Dispatched || gesture.Candidates.Count == 0) return;
      var first = gesture.Candidates[0];
      if (first.Claim.Action != context.action) return;
      gesture.Dispatched = true;
      if (conflictBoundary != null)
      {
        var conflicts = CollectConflicts(gesture.Candidates);
        if (conflicts.Count != 0) conflictBoundary.FenceActions(context.control, conflicts);
      }
      // The native control receives the input from Unity's module. The
      // contextual gesture only retains the ownership/conflict fence.
      if (first.Claim.Claim.NativeTarget != null) return;
      if (first.Claim.Claim.Activation is InputReleaseCommitActivation)
      {
        BeginReleaseActivation(gesture, first, context.time);
        return;
      }
      if (first.Claim.Claim.Activation is InputTimedHoldActivation hold)
      {
        BeginTimedHoldActivation(gesture, first, hold, context.time);
        return;
      }
      if (first.Claim.Claim.Activation is InputPressActivation)
      {
        if (!first.State.Visible || !first.State.Enabled) return;
        gesture.PressCandidate = first;
        RefreshActivationActionSubscription();
        PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Pressed, context.time, 0));
        if (!IsCurrentGesture(gesture) || gesture.Token.IsCancellationRequested || !CanInvoke(first, true) ||
            !first.State.Visible || !first.State.Enabled) return;
        PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Completed, context.time, 0, 1f));
        if (!IsCurrentGesture(gesture) || gesture.Token.IsCancellationRequested || !CanInvoke(first, true) ||
            !first.State.Visible || !first.State.Enabled) return;
      }
      gesture.Executing = true;
      ObservePhysicalInvocation(gesture).Forget();
    }

    private List<Candidate> BuildCandidates(InputControl control)
    {
      var modal = ActiveModal();
      var candidates = new List<Candidate>();
      foreach (var lease in leases)
      {
        if (!IsHierarchyActive(lease)) continue;
        foreach (var claim in lease.Claims)
        {
          if (!claim.Action.enabled || !HasCurrentControl(claim, control) || !IsNativeTargetCurrent(claim)) continue;
          // Native focus arbitrates keyboard/controller input; pointer, pen and
          // touch continue through the native EventSystem without interception.
          if (claim.Claim.NativeTarget != null && control.device is UnityEngine.InputSystem.Pointer) continue;
          if (!WithinModal(lease, modal) && !AllowsPropagation(modal, claim.Claim.Role)) continue;
          candidates.Add(new Candidate(lease, claim, modal));
        }
      }

      var ordered = new List<Candidate>(candidates.Count);
      while (candidates.Count > 0)
      {
        Candidate best = null;
        foreach (var candidate in candidates)
        {
          bool coveredByFocus = false;
          foreach (var other in candidates)
            if (other.InModal == candidate.InModal && other.Lease.Spec.Focused &&
                IsDescendant(other.Lease, candidate.Lease)) { coveredByFocus = true; break; }
          if (coveredByFocus) continue;
          if (best == null || (candidate.InModal && !best.InModal) ||
              (candidate.InModal == best.InModal &&
               (candidate.Lease.Spec.Priority > best.Lease.Spec.Priority ||
                (candidate.Lease.Spec.Priority == best.Lease.Spec.Priority && candidate.Lease.Serial > best.Lease.Serial))))
            best = candidate;
        }
        if (best == null) break;
        ordered.Add(best);
        candidates.Remove(best);
      }
      return ordered;
    }

    private static bool HasCurrentControl(ResolvedClaim claim, InputControl control)
    {
      // Resolve controls from the live action so rebinds and device changes do
      // not leave ownership tied to the registration-time control list.
      foreach (var current in claim.Action.controls)
        if (ReferenceEquals(current, control)) return true;
      return false;
    }

    private bool OwnsConflictingAction(InputAction action, InputControl control)
    {
      if (disposed || action == null || control == null) return false;
      if (sourceOwnership != null && (sourceOwnership.IsCapturing || sourceOwnership.IsControlQuarantined(control)))
        return true;
      return CollectConflicts(BuildCandidates(control)).Contains(action);
    }

    private static List<InputAction> CollectConflicts(List<Candidate> candidates)
    {
      var result = new List<InputAction>();
      foreach (var candidate in candidates)
      {
        foreach (var action in candidate.Claim.Conflicts)
          if (!result.Contains(action)) result.Add(action);
        var state = candidate.State;
        if (!state.Visible || !state.Enabled || candidate.Claim.Claim.Propagation != InputPropagation.ContinueAfterInvocation)
          break;
      }
      return result;
    }

    private void OnValuePerformed(InputAction.CallbackContext context, Candidate candidate)
    {
      if (valueActionFences.ContainsKey(context.action)) return;
      var handler = candidate.Claim.Claim.ValueHandler;
      if (handler == null || !CanInvoke(candidate, true)) return;
      var state = candidate.State;
      if (!state.Visible || !state.Enabled) return;
      var eventControl = context.control;
      object value;
      try { value = handler.Read(context); }
      catch (Exception exception) { ReportInvocationFault(candidate, InputCommandOrigin.KeyboardOrGamepad, exception); return; }
      long eventVersion = ++nextValueEventVersion;
      valueEventVersions[context.action] = eventVersion;
      long observedOwnershipVersion = ownershipVersion;
      if (handler.Repeat != null && !handler.IsActuated(value))
      {
        if (valueGestures.TryGetValue(context.action, out var neutral)) StopValueGesture(neutral, terminal: InputValuePhase.Ended);
        return;
      }

      bool canCancelObserver = pendingValueTerminals.ContainsKey(context.action) ||
        (valueGestures.TryGetValue(context.action, out var prior) &&
         (prior.Candidate.Generation != candidate.Generation || !ReferenceEquals(prior.Candidate.Lease, candidate.Lease)));
      ValueMutationWatch watch = null;
      try
      {
        if (handler.ReportTerminal && canCancelObserver) watch = new ValueMutationWatch(context.action);
      }
      catch (Exception exception) { ReportInvocationFault(candidate, InputCommandOrigin.KeyboardOrGamepad, exception); return; }
      using var cancellationWatch = watch;

      // A new physical value makes an older delayed neutral/cancel stale.
      bool refreshAfterCancellation = pendingValueTerminals.ContainsKey(context.action);
      CancelPendingValueTerminal(context.action);
      // A cancellation observer may synchronously retire or replace this owner.
      if (!IsCurrentValueEvent(context.action, eventVersion) || !IsCurrentValueWinner(candidate, eventControl, observedOwnershipVersion) ||
          !candidate.State.Visible || !candidate.State.Enabled) return;

      RetirePendingValueInterruption(context.action);
      if (valueGestures.TryGetValue(context.action, out var current) &&
          (current.Candidate.Generation != candidate.Generation || !ReferenceEquals(current.Candidate.Lease, candidate.Lease)))
      {
        StopValueGesture(current);
        refreshAfterCancellation = true;
        // Cancellation observers can synchronously install an owner and send a newer value.
        if (!IsCurrentValueEvent(context.action, eventVersion) || !IsCurrentValueWinner(candidate, eventControl, observedOwnershipVersion) ||
            !candidate.State.Visible || !candidate.State.Enabled || valueGestures.ContainsKey(context.action)) return;
        current = null;
      }
      if (watch != null && watch.HasOtherChanges(eventControl))
      {
        // Unity can suppress a nested callback and retain the old activeControl.
        // Do not infer another binding's processed value or source from raw state.
        try
        {
          if (!valueActionFences.ContainsKey(context.action))
          {
            var fence = new ValueActionFence(this, context.action);
            valueActionFences.Add(context.action, fence);
            // A reentrant change may already have released every source before
            // the monitors were installed. No later neutral event is guaranteed.
            fence.CheckInitialNeutral();
          }
        }
        catch (Exception exception) { ReportInvocationFault(candidate, InputCommandOrigin.KeyboardOrGamepad, exception); }
        return;
      }
      if (refreshAfterCancellation && handler.ReportTerminal && context.action.type == InputActionType.Value)
      {
        // A cancellation observer can synchronously change device state while Unity is
        // already dispatching this action. Unity may suppress the nested action callback;
        // read its processed value again before accepting the older event.
        if (!ReferenceEquals(context.action.activeControl, eventControl)) return;
        try { value = context.action.ReadValueAsObject(); }
        catch (Exception exception) { ReportInvocationFault(candidate, InputCommandOrigin.KeyboardOrGamepad, exception); return; }
        if (value == null || !handler.IsActuated(value)) return;
      }
      bool started = current == null;
      bool sourceChanged = handler.ReportTerminal && !started && !ReferenceEquals(current.Control, context.control);
      bool directionChanged = !started && handler.Repeat != null &&
        (sourceChanged || !handler.SameDirection(current.LastValue, value));
      if (started)
      {
        current = new ValueGesture(candidate, handler, context.control, ++nextMonitorIndex, value, context.time);
        valueGestures.Add(context.action, current);
        valueMonitors.Add(current.MonitorIndex, current);
        InputState.AddChangeMonitor(context.control, this, current.MonitorIndex);
        if (!watchingValueDevices) { InputSystem.onDeviceChange += OnValueDeviceChange; watchingValueDevices = true; }
        var registration = candidate.Token.Register(() => StopValueGesture(current));
        if (!current.Closed) current.OwnerRegistration = registration; else registration.Dispose();
        RefreshActivationActionSubscription();
      }
      else
      {
        if (sourceChanged)
        {
          // The value action can switch controls without ever passing through neutral.
          CancelValueTimer(current);
          if (current.Control.device.added) InputState.RemoveChangeMonitor(current.Control, this, current.MonitorIndex);
          current.Control = context.control;
          InputState.AddChangeMonitor(current.Control, this, current.MonitorIndex);
        }
        current.LastValue = value;
      }
      if (current.Closed) return;
      if (handler.Repeat != null && (started || directionChanged))
      {
        current.StartedAt = context.time;
        ScheduleValueTimer(current, context.time + handler.Repeat.InitialDelaySeconds);
        PublishValueState(current, InputActivationPhase.Holding);
        if (current.Closed || !CanInvoke(candidate, true)) return;
      }
      DispatchValue(current, value, started ? InputValuePhase.Started : InputValuePhase.Changed, context.time, context.control);
    }

    private bool IsCurrentValueEvent(InputAction action, long eventVersion)
      => valueEventVersions.TryGetValue(action, out var current) && current == eventVersion;

    private bool IsCurrentValueWinner(Candidate candidate, InputControl control, long observedOwnershipVersion)
    {
      if (control == null || !control.device.added || !CanInvoke(candidate, true) ||
          (sourceOwnership != null && sourceOwnership.IsControlQuarantined(control))) return false;
      // The caller already selected this winner before dispatch. Only re-arbitrate
      // if a synchronous observer changed contextual ownership in the meantime.
      if (ownershipVersion == observedOwnershipVersion) return true;
      var candidates = BuildCandidates(control);
      if (candidates.Count == 0) return false;
      var winner = candidates[0];
      return ReferenceEquals(winner.Lease, candidate.Lease) && winner.Generation == candidate.Generation &&
        ReferenceEquals(winner.Claim, candidate.Claim);
    }

    private void OnValueCanceled(InputAction.CallbackContext context)
    {
      // Cancellation is a newer value event even if a reentrant stop has already
      // removed the active gesture; an older outer perform must never revive it.
      if (disposed || context.action == null || !subscriptions.ContainsKey(context.action) ||
          !valueEventVersions.ContainsKey(context.action)) return;
      valueEventVersions[context.action] = ++nextValueEventVersion;
      if (!valueGestures.TryGetValue(context.action, out var gesture)) return;
      if (sourceOwnership != null && sourceOwnership.IsCapturing)
      {
        StopValueGesture(gesture, InputActivationCancellationReason.CaptureInterrupted, InputValuePhase.Cancelled);
        return;
      }
      if (!gesture.Control.device.added)
      {
        StopValueGesture(gesture, InputActivationCancellationReason.DeviceLost, InputValuePhase.Cancelled);
        return;
      }
      if (UnityEngine.Mathf.Approximately(gesture.Control.EvaluateMagnitude(), 0f))
      {
        StopValueGesture(gesture, terminal: InputValuePhase.Ended);
        return;
      }
      // Unity cancels the action before publishing ActionDisabled. Keep a short
      // attribution window rather than misclassifying a held control as neutral.
      pendingValueInterruptions[context.action] = gesture;
      if (!watchingValueInterruptionUpdates)
      {
        InputSystem.onAfterUpdate += ClearPendingValueInterruptions;
        watchingValueInterruptionUpdates = true;
      }
      StopValueGesture(gesture, InputActivationCancellationReason.Unknown, InputValuePhase.Cancelled);
    }

    private void RetirePendingValueInterruption(InputAction action)
    {
      if (action == null || !pendingValueInterruptions.Remove(action)) return;
      if (pendingValueInterruptions.Count == 0 && watchingValueInterruptionUpdates)
      {
        InputSystem.onAfterUpdate -= ClearPendingValueInterruptions;
        watchingValueInterruptionUpdates = false;
      }
      RefreshActivationActionSubscription();
    }

    private void ClearPendingValueInterruptions()
    {
      pendingValueInterruptions.Clear();
      if (watchingValueInterruptionUpdates) InputSystem.onAfterUpdate -= ClearPendingValueInterruptions;
      watchingValueInterruptionUpdates = false;
      RefreshActivationActionSubscription();
    }

    private void OnValueDeviceChange(InputDevice device, InputDeviceChange change)
    {
      if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected) return;
      foreach (var gesture in new List<ValueGesture>(valueGestures.Values))
        if (ReferenceEquals(gesture.Control.device, device))
          StopValueGesture(gesture, InputActivationCancellationReason.DeviceLost, InputValuePhase.Cancelled);
    }

    private void ScheduleValueTimer(ValueGesture gesture, double deadline)
    {
      CancelValueTimer(gesture);
      if (gesture.Closed) return;
      gesture.Deadline = deadline;
      if (gestureScheduler != null)
        gesture.Timer = gestureScheduler.Schedule(deadline, () => OnValueTimer(gesture));
      else
      {
        InputState.AddChangeMonitorTimeout(gesture.Control, this, deadline, gesture.MonitorIndex, 2);
        gesture.NativeTimerArmed = true;
      }
    }

    private void OnValueTimer(ValueGesture gesture)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
      {
        if (ownerDispatcher == null || !ownerDispatcher.IsAvailable || !ownerDispatcher.TryPost(() => OnValueTimer(gesture)))
          Serilog.Log.Error("The owner-thread dispatcher rejected an input repeat timeout.");
        return;
      }
      if (disposed || gesture.Closed || !gesture.Candidate.Claim.Action.enabled ||
          !CanInvoke(gesture.Candidate, true) || gesture.Cancellation.IsCancellationRequested ||
          !gesture.Handler.IsActuated(gesture.LastValue))
      { StopValueGesture(gesture); return; }
      var repeat = gesture.Handler.Repeat;
      if (repeat == null) { StopValueGesture(gesture); return; }
      double now = gestureScheduler != null ? gestureScheduler.Now : InputState.currentTime;
      ScheduleValueTimer(gesture, now + repeat.RepeatIntervalSeconds);
      PublishValueState(gesture, InputActivationPhase.Holding);
      if (gesture.Closed || !CanInvoke(gesture.Candidate, true)) return;
      DispatchValue(gesture, gesture.LastValue, InputValuePhase.Repeated, now, gesture.Control);
    }

    private void PublishValueState(ValueGesture gesture, InputActivationPhase phase, InputActivationCancellationReason? reason = null)
    {
      if (gesture.Handler.Repeat == null) return;
      var candidate = gesture.Candidate;
      if (candidate?.Claim == null || !IsHierarchyActive(candidate.Lease) ||
          candidate.Lease.Generation != candidate.Generation || !candidate.Lease.Claims.Contains(candidate.Claim)) return;
      candidate.Claim.ActivationState = new ResolvedActivationState(phase,
        phase == InputActivationPhase.Idle ? 0 : gesture.StartedAt,
        phase == InputActivationPhase.Idle ? 0 : gesture.Deadline, null, reason);
      PublishStateChange();
    }
    private void CancelValueTimer(ValueGesture gesture)
    {
      var timer = gesture.Timer;
      gesture.Timer = null;
      timer?.Dispose();
      if (!gesture.NativeTimerArmed) return;
      gesture.NativeTimerArmed = false;
      InputState.RemoveChangeMonitorTimeout(this, gesture.MonitorIndex, 2);
    }

    private void DispatchValue(ValueGesture gesture, object value, InputValuePhase phase, double time, InputControl control)
    {
      if (gesture.Closed) return;
      if (gesture.InFlight)
      {
        // Legacy handlers keep their original coalescing behaviour. An opted-in owner
        // receives the newest processed state/control after its current callback finishes.
        if (gesture.Handler.ReportTerminal)
        {
          gesture.HasQueuedValue = true; gesture.QueuedValue = value;
          gesture.QueuedPhase = phase; gesture.QueuedTime = time; gesture.QueuedControl = control;
        }
        return;
      }
      gesture.InFlight = true;
      ObserveValueInvocation(gesture, value, phase, time, control).Forget();
    }

    private async UniTask ObserveValueInvocation(ValueGesture gesture, object value, InputValuePhase phase, double time, InputControl control)
    {
      try
      {
        var origin = OriginFor(control);
        await InvokeCandidateAsync(gesture.Candidate, origin, CancellationToken.None,
          gesture.Cancellation.Token, true,
          cancellation => gesture.Handler.Invoke(gesture.Candidate.Command.Target, value, phase, time,
            origin, control, cancellation));
      }
      catch (Exception exception) { Serilog.Log.Error(exception, "Contextual value dispatch failed."); }
      finally
      {
        try
        {
          await ReturnToOwnerThread();
          gesture.InFlight = false;
          if (gesture.Closed) gesture.Cancellation.Dispose();
          if (!gesture.Closed && gesture.HasQueuedValue)
          {
            var queuedValue = gesture.QueuedValue; var queuedPhase = gesture.QueuedPhase;
            var queuedTime = gesture.QueuedTime; var queuedControl = gesture.QueuedControl;
            gesture.HasQueuedValue = false; gesture.QueuedValue = null; gesture.QueuedControl = null;
            DispatchValue(gesture, queuedValue, queuedPhase, queuedTime, queuedControl);
          }
          else TryDispatchValueTerminal(gesture);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Contextual value cleanup failed."); }
      }
    }

    private void StopValueGesture(ValueGesture gesture, InputActivationCancellationReason? reason = null, InputValuePhase? terminal = null)
    {
      if (gesture == null || gesture.Closed) return;
      gesture.Closed = true;
      gesture.HasQueuedValue = false; gesture.QueuedValue = null; gesture.QueuedControl = null;
      if (valueGestures.TryGetValue(gesture.Candidate.Claim.Action, out var current) && ReferenceEquals(current, gesture))
        valueGestures.Remove(gesture.Candidate.Claim.Action);
      valueMonitors.Remove(gesture.MonitorIndex);
      CancelValueTimer(gesture);
      if (gesture.Control.device.added) InputState.RemoveChangeMonitor(gesture.Control, this, gesture.MonitorIndex);
      var registration = gesture.OwnerRegistration;
      gesture.OwnerRegistration = default;
      registration.Dispose();
      try { gesture.Cancellation.Cancel(); }
      catch (AggregateException exception) { UnityEngine.Debug.LogException(exception); }
      if (!gesture.InFlight) gesture.Cancellation.Dispose();
      PublishValueState(gesture, reason.HasValue ? InputActivationPhase.Cancelled : InputActivationPhase.Idle, reason);
      if (valueGestures.Count == 0 && watchingValueDevices)
      { InputSystem.onDeviceChange -= OnValueDeviceChange; watchingValueDevices = false; }
      RefreshActivationActionSubscription();
      if (terminal.HasValue && gesture.Handler.ReportTerminal && !disposed &&
          !valueGestures.ContainsKey(gesture.Candidate.Claim.Action) && CanInvoke(gesture.Candidate, true))
      {
        gesture.Terminal = terminal;
        gesture.TerminalTime = InputState.currentTime;
        gesture.TerminalCancellation = new CancellationTokenSource();
        pendingValueTerminals[gesture.Candidate.Claim.Action] = gesture;
        TryDispatchValueTerminal(gesture);
      }
    }

    private void TryDispatchValueTerminal(ValueGesture gesture)
    {
      if (gesture.InFlight || gesture.TerminalStarted || !gesture.Terminal.HasValue) return;
      var action = gesture.Candidate.Claim.Action;
      if (!pendingValueTerminals.TryGetValue(action, out var current) || !ReferenceEquals(current, gesture)) return;
      if (disposed || !CanInvoke(gesture.Candidate, true)) { CancelPendingValueTerminal(action); return; }
      gesture.TerminalStarted = true;
      ObserveValueTerminal(gesture).Forget();
    }

    private void CancelPendingValueTerminal(InputAction action)
    {
      if (!pendingValueTerminals.TryGetValue(action, out var terminal)) return;
      pendingValueTerminals.Remove(action);
      try { terminal.TerminalCancellation.Cancel(); }
      catch (AggregateException exception) { UnityEngine.Debug.LogException(exception); }
      if (!terminal.TerminalStarted) terminal.TerminalCancellation.Dispose();
    }

    private async UniTask ObserveValueTerminal(ValueGesture gesture)
    {
      try
      {
        var origin = OriginFor(gesture.Control);
        await InvokeCandidateAsync(gesture.Candidate, origin,
          CancellationToken.None, gesture.TerminalCancellation.Token, true,
          cancellation => gesture.Handler.Invoke(gesture.Candidate.Command.Target, gesture.Handler.NeutralValue,
            gesture.Terminal.Value, gesture.TerminalTime, origin, gesture.Control, cancellation));
      }
      catch (Exception exception) { Serilog.Log.Error(exception, "Contextual value terminal dispatch failed."); }
      finally
      {
        try
        {
          await ReturnToOwnerThread();
          var action = gesture.Candidate.Claim.Action;
          if (pendingValueTerminals.TryGetValue(action, out var current) && ReferenceEquals(current, gesture))
            pendingValueTerminals.Remove(action);
          gesture.TerminalCancellation.Dispose();
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Contextual value terminal cleanup failed."); }
      }
    }

    private static bool AllowsPropagation(Lease modal, InputRoleId role)
    {
      if (modal?.Spec.AllowedPropagation == null) return false;
      foreach (var allowed in modal.Spec.AllowedPropagation)
        if (allowed.Equals(role)) return true;
      return false;
    }

    private Lease ActiveModal()
    {
      Lease selected = null;
      foreach (var candidate in leases)
      {
        if (!candidate.IsActive || !candidate.Spec.Modal) continue;
        bool hasModalDescendant = false;
        foreach (var other in leases)
          if (other.IsActive && other.Spec.Modal && IsDescendant(other, candidate))
          {
            hasModalDescendant = true;
            break;
          }
        if (hasModalDescendant) continue;
        if (selected == null || candidate.Spec.Priority > selected.Spec.Priority ||
            (candidate.Spec.Priority == selected.Spec.Priority && candidate.Serial > selected.Serial))
          selected = candidate;
      }
      return selected;
    }

    private static bool IsDescendant(Lease candidate, Lease ancestor)
    {
      for (var parent = candidate.Spec.Parent as Lease; parent != null; parent = parent.Spec.Parent as Lease)
        if (ReferenceEquals(parent, ancestor)) return true;
      return false;
    }

    private static bool WithinModal(Lease lease, Lease modal)
      => lease.IsActive && (modal == null || ReferenceEquals(lease, modal) || IsDescendant(lease, modal));

    private static bool IsHierarchyActive(Lease lease)
    {
      for (var current = lease; current != null; current = current.Spec.Parent as Lease)
        if (!current.IsActive) return false;
      return true;
    }

    private bool CanInvoke(Candidate candidate, bool physical)
    {
      var lease = candidate.Lease;
      if (disposed || (sourceOwnership != null && sourceOwnership.IsCapturing) ||
          !IsHierarchyActive(lease) || lease.Generation != candidate.Generation ||
          candidate.Token.IsCancellationRequested ||
          (candidate.Claim != null && !IsNativeTargetCurrent(candidate.Claim))) return false;
      var modal = ActiveModal();
      if (!ReferenceEquals(modal, candidate.Modal) ||
          (modal != null && modal.Generation != candidate.ModalGeneration)) return false;
      if (!physical && candidate.Claim != null && HasFocusedDescendantClaim(lease, candidate.Claim.Claim.Role, modal))
        return false;
      if (!physical && candidate.Claim != null && HasPreferredFocusedSibling(candidate, modal))
        return false;
      if (WithinModal(lease, modal)) return true;
      if (candidate.Claim == null || !AllowsPropagation(modal, candidate.Claim.Claim.Role)) return false;
      if (physical) return true;
      // Direct input cannot bypass an active modal's owned role, including a
      // disabled claim; physical pass-through is arbitrated by the gesture chain.
      foreach (var covered in leases)
      {
        if (!WithinModal(covered, modal) || !IsHierarchyActive(covered)) continue;
        foreach (var claim in covered.Claims)
          if (claim.Claim.Role.Equals(candidate.Claim.Claim.Role)) return false;
      }
      return true;
    }

    private bool HasFocusedDescendantClaim(Lease ancestor, InputRoleId role, Lease modal, bool ignoreNative = false)
    {
      foreach (var child in leases)
      {
        if (!child.Spec.Focused || !IsHierarchyActive(child) || !WithinModal(child, modal) ||
            !IsDescendant(child, ancestor)) continue;
        foreach (var claim in child.Claims)
          if ((!ignoreNative || claim.Claim.NativeTarget == null) && IsNativeTargetCurrent(claim) &&
              claim.Claim.Role.Equals(role)) return true;
      }
      return false;
    }

    private bool HasPreferredFocusedSibling(Candidate candidate, Lease modal, bool ignoreNative = false)
    {
      var owner = candidate.Lease;
      if (!owner.Spec.Focused) return false;
      foreach (var sibling in leases)
      {
        if (ReferenceEquals(sibling, owner) || !sibling.Spec.Focused || !IsHierarchyActive(sibling) ||
            !ReferenceEquals(sibling.Spec.Parent, owner.Spec.Parent) ||
            WithinModal(sibling, modal) != WithinModal(owner, modal)) continue;
        if (sibling.Spec.Priority < owner.Spec.Priority ||
            (sibling.Spec.Priority == owner.Spec.Priority && sibling.Serial <= owner.Serial)) continue;
        foreach (var claim in sibling.Claims)
          if ((!ignoreNative || claim.Claim.NativeTarget == null) && IsNativeTargetCurrent(claim) &&
              claim.Claim.Role.Equals(candidate.Claim.Claim.Role)) return true;
      }
      return false;
    }

    private void ReconcileOwnership()
    {
      // Snapshot before cancelling: cancellation can synchronously retire an invocation.
      List<ActiveInvocation> invocations;
      lock (activeInvocations) invocations = new List<ActiveInvocation>(activeInvocations);
      foreach (var invocation in invocations)
      {
        var candidate = invocation.Candidate;
        bool focusChanged = candidate.Claim != null &&
          (HasFocusedDescendantClaim(candidate.Lease, candidate.Claim.Claim.Role, ActiveModal()) ||
           HasPreferredFocusedSibling(candidate, ActiveModal()));
        if (!focusChanged && CanInvoke(candidate, invocation.Physical)) continue;
        try { invocation.Cancellation.Cancel(); }
        catch (ObjectDisposedException) { /* Invocation completed after the snapshot. */ }
        catch (AggregateException exception) { UnityEngine.Debug.LogException(exception); }
      }
      foreach (var gesture in new List<Gesture>(gestures.Values))
      {
        if (gesture.Transfer != null)
        {
          var target = gesture.Transfer.Release;
          if (!CanInvoke(target, false) || !target.State.Visible || !target.State.Enabled)
            FinishTransferredGesture(gesture, true);
          if (gesture.Transfer != null) continue;
        }
        if (gesture.Candidates.Count == 0) continue;
        var first = gesture.Candidates[0];
        bool focusChanged = HasFocusedDescendantClaim(first.Lease, first.Claim.Claim.Role, ActiveModal()) ||
          HasPreferredFocusedSibling(first, ActiveModal());
        if (!focusChanged && CanInvoke(first, true)) continue;
        CancelActivation(gesture);
        gesture.Cancel();
      }
      foreach (var value in new List<ValueGesture>(valueGestures.Values))
      {
        var candidate = value.Candidate;
        bool focusChanged = HasFocusedDescendantClaim(candidate.Lease, candidate.Claim.Claim.Role, ActiveModal()) ||
          HasPreferredFocusedSibling(candidate, ActiveModal());
        if (focusChanged || !CanInvoke(candidate, true)) StopValueGesture(value);
      }
    }

    private void ReconcileCommandAvailability(Lease owner, int generation)
    {
      foreach (var gesture in new List<Gesture>(gestures.Values))
      {
        if (gesture.Transfer != null && ReferenceEquals(gesture.Transfer.Release.Lease, owner) &&
            gesture.Transfer.Release.Generation == generation &&
            (!gesture.Transfer.Release.State.Visible || !gesture.Transfer.Release.State.Enabled))
          FinishTransferredGesture(gesture, true);
        var candidate = gesture.HasTimedHold ? gesture.HoldCandidate : gesture.ReleaseCandidate;
        if (!gesture.ActivationPending || candidate == null || !ReferenceEquals(candidate.Lease, owner) ||
            candidate.Generation != generation || (candidate.State.Visible && candidate.State.Enabled)) continue;
        CancelActivation(gesture);
      }
      foreach (var value in new List<ValueGesture>(valueGestures.Values))
      {
        var candidate = value.Candidate;
        if (ReferenceEquals(candidate.Lease, owner) && candidate.Generation == generation &&
            (!candidate.State.Visible || !candidate.State.Enabled)) StopValueGesture(value);
      }
    }
    private void BeginReleaseActivation(Gesture gesture, Candidate candidate, double time)
    {
      gesture.ReleaseCandidate = candidate;
      gesture.PressedAt = time;
      BeginActivationLifetime(gesture, candidate);
      if (gesture.ActivationPending)
        PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Pressed, time, 0));
    }

    private void BeginTimedHoldActivation(Gesture gesture, Candidate first, InputTimedHoldActivation policy, double time)
    {
      if (policy is InputTapHoldActivation paired)
      {
        if (!paired.TryGetRoles(out var tapRole, out var holdRole)) return;
        foreach (var candidate in gesture.Candidates)
        {
          if (!ReferenceEquals(candidate.Lease, first.Lease) ||
              !candidate.Claim.Claim.Gesture.Equals(first.Claim.Claim.Gesture) ||
              !ReferenceEquals(candidate.Claim.Action, first.Claim.Action) ||
              !ReferenceEquals(candidate.Claim.Claim.Activation, policy)) continue;
          if (candidate.Claim.Claim.Role.Equals(tapRole)) gesture.TapCandidate = candidate;
          if (candidate.Claim.Claim.Role.Equals(holdRole)) gesture.HoldCandidate = candidate;
        }
        if (gesture.TapCandidate == null || gesture.HoldCandidate == null) return;
        gesture.TapLimitSeconds = paired.TapLimitSeconds;
      }
      else gesture.HoldCandidate = first;
      gesture.HasTimedHold = true;
      gesture.HoldSeconds = policy.HoldSeconds;
      gesture.ProgressIntervalSeconds = policy.ProgressIntervalSeconds;
      gesture.PressedAt = time;
      BeginActivationLifetime(gesture, first);
      if (!gesture.ActivationPending) return;
      var deadline = time + gesture.HoldSeconds;
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Pressed, time, deadline, 0f));
      // A state observer may synchronously retire/replace the owner or cancel the gesture.
      if (!IsCurrentGesture(gesture) || !gesture.ActivationPending || gesture.Token.IsCancellationRequested || !CanInvoke(first, true)) return;
      if (!gesture.HoldCandidate.State.Visible || !gesture.HoldCandidate.State.Enabled) return;
      if (gestureScheduler != null)
        gesture.Timer = gestureScheduler.Schedule(deadline, () => OnHoldDeadline(gesture));
      else
      {
        InputState.AddChangeMonitorTimeout(gesture.Control, this, deadline, gesture.MonitorIndex, 1);
        gesture.NativeTimerArmed = true;
      }
      ScheduleHoldProgress(gesture, time + gesture.ProgressIntervalSeconds);
    }

    private void ScheduleHoldProgress(Gesture gesture, double deadline)
    {
      if (!IsCurrentGesture(gesture) || !gesture.ActivationPending || gesture.ProgressIntervalSeconds <= 0f ||
          deadline >= gesture.PressedAt + gesture.HoldSeconds) return;
      if (gestureScheduler != null)
        gesture.ProgressTimer = gestureScheduler.Schedule(deadline, () => OnHoldProgress(gesture));
      else
      {
        InputState.AddChangeMonitorTimeout(gesture.Control, this, deadline, gesture.MonitorIndex, 3);
        gesture.NativeProgressTimerArmed = true;
      }
    }

    private void OnHoldProgress(Gesture gesture)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
      {
        if (ownerDispatcher == null || !ownerDispatcher.IsAvailable || !ownerDispatcher.TryPost(() => OnHoldProgress(gesture)))
          Serilog.Log.Error("The owner-thread dispatcher rejected an input progress timeout.");
        return;
      }
      gesture.ProgressTimer = null;
      gesture.NativeProgressTimerArmed = false;
      if (!IsCurrentGesture(gesture) || !gesture.ActivationPending || gesture.HoldCompleted || gesture.DeviceLost ||
          gesture.Token.IsCancellationRequested || gesture.HoldCandidate == null || !CanInvoke(gesture.HoldCandidate, true) ||
          !gesture.HoldCandidate.State.Visible || !gesture.HoldCandidate.State.Enabled) return;
      double now = gestureScheduler != null ? gestureScheduler.Now : InputState.currentTime;
      var progress = UnityEngine.Mathf.Clamp01((float)((now - gesture.PressedAt) / gesture.HoldSeconds));
      if (progress <= 0f || progress >= 1f) return;
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Holding,
        gesture.PressedAt, gesture.PressedAt + gesture.HoldSeconds, progress));
      if (!IsCurrentGesture(gesture) || !gesture.ActivationPending || gesture.HoldCompleted ||
          gesture.Token.IsCancellationRequested || !CanInvoke(gesture.HoldCandidate, true) ||
          !gesture.HoldCandidate.State.Visible || !gesture.HoldCandidate.State.Enabled) return;
      ScheduleHoldProgress(gesture, now + gesture.ProgressIntervalSeconds);
    }
    private void BeginActivationLifetime(Gesture gesture, Candidate candidate)
    {
      gesture.ActivationPending = true;
      var registration = candidate.Token.Register(() => CancelActivation(gesture));
      if (gesture.ActivationPending) gesture.OwnerRegistration = registration;
      else registration.Dispose();
      if (gesture.ActivationPending && !CanInvoke(candidate, true)) CancelActivation(gesture);
      RefreshActivationActionSubscription();
    }

    private void CompleteActivationOnRelease(Gesture gesture, double time)
    {
      if (!gesture.ActivationPending) return;
      Candidate selected = gesture.ReleaseCandidate;
      if (gesture.HasTimedHold)
      {
        selected = null;
        if (!gesture.HoldCompleted)
        {
          var elapsed = time - gesture.PressedAt;
          if (elapsed >= gesture.HoldSeconds)
          {
            gesture.HoldCompleted = true;
            selected = gesture.HoldCandidate;
          }
          else if (elapsed >= 0 && elapsed <= gesture.TapLimitSeconds)
            selected = gesture.TapCandidate;
        }
      }
      StopActivation(gesture);
      if (gesture.HasTimedHold && gesture.HoldCompleted && ReferenceEquals(selected, gesture.HoldCandidate))
        PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Completed,
          gesture.PressedAt, gesture.PressedAt + gesture.HoldSeconds, 1f));
      else
        PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Released,
          gesture.PressedAt, gesture.HasTimedHold ? gesture.PressedAt + gesture.HoldSeconds : 0));
      if (selected == null || !IsCurrentGesture(gesture) || gesture.Token.IsCancellationRequested || !CanInvoke(selected, true)) return;
      gesture.Executing = true;
      if (gesture.HasTimedHold) ObserveActivatedInvocation(gesture, selected).Forget();
      else ObservePhysicalInvocation(gesture, gesture.Candidates.IndexOf(selected)).Forget();
    }

    private void OnHoldDeadline(Gesture gesture)
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
      {
        if (ownerDispatcher == null || !ownerDispatcher.IsAvailable ||
            !ownerDispatcher.TryPost(() => OnHoldDeadline(gesture)))
          Serilog.Log.Error("The owner-thread dispatcher rejected an input activation timeout.");
        return;
      }
      if (disposed || !gesture.ActivationPending || gesture.DeviceLost || gesture.HoldCompleted) return;
      if (gesture.HoldCandidate == null || gesture.Token.IsCancellationRequested || !CanInvoke(gesture.HoldCandidate, true) ||
          !gesture.HoldCandidate.State.Visible || !gesture.HoldCandidate.State.Enabled)
      {
        CancelActivation(gesture);
        return;
      }
      gesture.HoldCompleted = true;
      CancelActivationTimer(gesture);
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Completed,
        gesture.PressedAt, gesture.PressedAt + gesture.HoldSeconds, 1f));
      if (!IsCurrentGesture(gesture) || !gesture.ActivationPending || gesture.Token.IsCancellationRequested || !CanInvoke(gesture.HoldCandidate, true) ||
          !gesture.HoldCandidate.State.Visible || !gesture.HoldCandidate.State.Enabled) return;
      gesture.Executing = true;
      ObserveActivatedInvocation(gesture, gesture.HoldCandidate).Forget();
    }

    private async UniTask ObserveActivatedInvocation(Gesture gesture, Candidate candidate)
    {
      try
      {
        await InvokeCandidateAsync(candidate, gesture.Origin,
          CancellationToken.None, gesture.Token, true, sourceControl: gesture.Control);
      }
      catch (Exception exception)
      {
        Serilog.Log.Error(exception, "Contextual input activation could not complete on its owner thread.");
      }
      finally
      {
        try { await ReturnToOwnerThread(); gesture.EndExecution(); }
        catch (Exception exception) { Serilog.Log.Error(exception, "Contextual input activation cleanup failed."); }
      }
    }

    private void CancelActivation(Gesture gesture, InputActivationCancellationReason reason = InputActivationCancellationReason.Unknown)
    {
      if (!gesture.ActivationPending) return;
      StopActivation(gesture);
      gesture.Cancel();
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Cancelled,
        gesture.PressedAt, gesture.HasTimedHold ? gesture.PressedAt + gesture.HoldSeconds : 0, null, reason));
    }

    private void CancelPressActivation(Gesture gesture, InputActivationCancellationReason reason)
    {
      if (gesture.PressCandidate == null || gesture.PhysicalReleased || gesture.PressCancelled) return;
      gesture.PressCancelled = true;
      gesture.Cancel();
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Cancelled,
        gesture.PressedAt, 0, null, reason));
      RefreshActivationActionSubscription();
    }
    private bool IsCurrentGesture(Gesture gesture)
      => !disposed && gestures.TryGetValue(gesture.Control, out var current) && ReferenceEquals(current, gesture);
    private void PublishGestureState(Gesture gesture, ResolvedActivationState state)
    {
      bool changed = false;
      void Set(Candidate candidate)
      {
        if (candidate?.Claim == null || !IsHierarchyActive(candidate.Lease) ||
            candidate.Lease.Generation != candidate.Generation || !candidate.Lease.Claims.Contains(candidate.Claim)) return;
        if ((state.Phase == InputActivationPhase.Pressed || state.Phase == InputActivationPhase.Holding ||
             state.Phase == InputActivationPhase.Completed) && (!candidate.State.Visible || !candidate.State.Enabled)) return;
        candidate.Claim.ActivationState = state;
        changed = true;
      }
      Set(gesture.PressCandidate);
      Set(gesture.ReleaseCandidate);
      if (state.Phase == InputActivationPhase.Holding || state.Phase == InputActivationPhase.Completed)
        Set(gesture.HoldCandidate);
      else
      {
        Set(gesture.TapCandidate);
        Set(gesture.HoldCandidate);
      }
      if (changed) PublishStateChange();
    }

    private void StopActivation(Gesture gesture)
    {
      if (!gesture.ActivationPending) return;
      gesture.ActivationPending = false;
      CancelActivationTimer(gesture);
      var registration = gesture.OwnerRegistration;
      gesture.OwnerRegistration = default;
      registration.Dispose();
      RefreshActivationActionSubscription();
    }

    private void CancelActivationTimer(Gesture gesture)
    {
      var timer = gesture.Timer;
      var progress = gesture.ProgressTimer;
      gesture.Timer = null;
      gesture.ProgressTimer = null;
      timer?.Dispose();
      progress?.Dispose();
      if (gesture.NativeTimerArmed)
      {
        gesture.NativeTimerArmed = false;
        InputState.RemoveChangeMonitorTimeout(this, gesture.MonitorIndex, 1);
      }
      if (gesture.NativeProgressTimerArmed)
      {
        gesture.NativeProgressTimerArmed = false;
        InputState.RemoveChangeMonitorTimeout(this, gesture.MonitorIndex, 3);
      }
    }

    private void OnActivationActionChange(object changed, InputActionChange change)
    {
      bool rebound = change == InputActionChange.BoundControlsChanged;
      if (disposed || (!rebound && change != InputActionChange.ActionDisabled &&
          change != InputActionChange.ActionMapDisabled)) return;
      var cancelled = new List<Gesture>();
      foreach (var gesture in gestures.Values)
      {
        if (gesture.Transfer == null && !gesture.ActivationPending &&
            (gesture.PressCandidate == null || gesture.PhysicalReleased ||
             (gesture.PressCancelled && gesture.SuppressingModal == null))) continue;
        var action = gesture.ReleaseCandidate?.Claim.Action ?? gesture.TapCandidate?.Claim.Action ??
          gesture.HoldCandidate?.Claim.Action ?? gesture.PressCandidate?.Claim.Action;
        if (action == null) continue;
        bool matchesAction = ReferenceEquals(changed, action);
        bool matchesMap = ReferenceEquals(changed, action.actionMap);
        if ((change == InputActionChange.ActionDisabled && matchesAction) ||
            (change == InputActionChange.ActionMapDisabled && matchesMap) ||
            (rebound && gesture.HoldCandidate?.Claim.Claim.Activation is InputHoldActivation &&
             (matchesAction || matchesMap || ReferenceEquals(changed, action.actionMap?.asset))))
          cancelled.Add(gesture);
      }
      foreach (var gesture in cancelled)
      {
        var reason = !gesture.Control.device.added ? InputActivationCancellationReason.DeviceLost
          : rebound ? InputActivationCancellationReason.BindingChanged : InputActivationCancellationReason.ActionDisabled;
        if (gesture.PressCandidate != null)
        {
          var modal = !gesture.PressCancelled && gesture.Executing && reason == InputActivationCancellationReason.ActionDisabled &&
            change == InputActionChange.ActionDisabled
            ? sourceOwnership?.SuppressingModalOwner(gesture.PressCandidate.Claim.Action) as Lease
            : null;
          gesture.SuppressingModal = modal;
          gesture.SuppressingModalGeneration = modal?.Generation ?? 0;
        }
        CancelActivation(gesture, reason);
        CancelPressActivation(gesture, reason);
        FinishTransferredGesture(gesture, true);
      }
      if (rebound) return;
      foreach (var pending in new List<KeyValuePair<InputAction, ValueGesture>>(pendingValueInterruptions))
      {
        if ((change == InputActionChange.ActionDisabled && ReferenceEquals(changed, pending.Key)) ||
            (change == InputActionChange.ActionMapDisabled && ReferenceEquals(changed, pending.Key.actionMap)))
        {
          RetirePendingValueInterruption(pending.Key);
          if (!valueGestures.ContainsKey(pending.Key))
            PublishValueState(pending.Value, InputActivationPhase.Cancelled, InputActivationCancellationReason.ActionDisabled);
        }
      }
    }

    private void RefreshActivationActionSubscription()
    {
      if (disposed)
      {
        if (watchingActivationActions) InputSystem.onActionChange -= OnActivationActionChange;
        watchingActivationActions = false;
        return;
      }
      bool needed = valueGestures.Count != 0 || pendingValueInterruptions.Count != 0;
      foreach (var gesture in gestures.Values)
        if (gesture.Transfer != null || gesture.ActivationPending ||
            (gesture.PressCandidate != null && !gesture.PhysicalReleased &&
             (!gesture.PressCancelled || gesture.SuppressingModal != null)))
        { needed = true; break; }
      if (needed && !watchingActivationActions)
      {
        InputSystem.onActionChange += OnActivationActionChange;
        watchingActivationActions = true;
      }
      else if (!needed && watchingActivationActions)
      {
        InputSystem.onActionChange -= OnActivationActionChange;
        watchingActivationActions = false;
      }
    }

    void IInputStateChangeMonitor.NotifyControlStateChanged(InputControl control, double time,
      InputEventPtr eventPtr, long monitorIndex)
    {
      if (valueMonitors.ContainsKey(monitorIndex)) return;
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) ||
          !(control is ButtonControl button) || !gestures.TryGetValue(control, out var gesture) ||
          gesture.DeviceLost || gesture.MonitorIndex != monitorIndex ||
          button.ReadValue() > button.pressPointOrDefault * InputSystem.settings.buttonReleaseThreshold) return;
      gesture.PhysicalReleased = true;
      CompleteActivationOnRelease(gesture, time);
      InputState.RemoveChangeMonitor(control, this, monitorIndex);
      RetireGesture(control, gesture);
      FinishTransferredGesture(gesture, false);
    }

    void IInputStateChangeMonitor.NotifyTimerExpired(InputControl control, double time, long monitorIndex, int timerIndex)
    {
      if (timerIndex == 2 && valueMonitors.TryGetValue(monitorIndex, out var valueGesture) &&
          ReferenceEquals(valueGesture.Control, control))
      {
        valueGesture.NativeTimerArmed = false;
        OnValueTimer(valueGesture);
        return;
      }
      if (timerIndex == 1 && gestures.TryGetValue(control, out var gesture) && gesture.MonitorIndex == monitorIndex)
        OnHoldDeadline(gesture);
      else if (timerIndex == 3 && gestures.TryGetValue(control, out var progressing) && progressing.MonitorIndex == monitorIndex)
        OnHoldProgress(progressing);
    }

    private void OnGestureDeviceChange(InputDevice device, InputDeviceChange change)
    {
      if (disposed) return;
      if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected ||
          change == InputDeviceChange.Disabled || change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset)
      {
        var cancelled = new List<Gesture>();
        foreach (var entry in gestures)
        {
          if (!ReferenceEquals(entry.Key.device, device) || entry.Value.DeviceLost) continue;
          entry.Value.DeviceLost = true;
          entry.Value.Dispatched = true;
          cancelled.Add(entry.Value);
        }
        foreach (var gesture in cancelled)
        {
          CancelActivation(gesture, InputActivationCancellationReason.DeviceLost);
          CancelPressActivation(gesture, InputActivationCancellationReason.DeviceLost);
          gesture.Cancel();
          FinishTransferredGesture(gesture, true);
        }
      }
      RefreshGestureSubscriptions();
    }

    private void OnReconnectStateChanged(InputDevice device, InputEventPtr eventPtr)
    {
      if (disposed || !eventPtr.valid || (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())) return;
      var released = new List<InputControl>();
      foreach (var entry in gestures)
        if (entry.Value.DeviceLost && ReferenceEquals(entry.Key.device, device) &&
            entry.Key is ButtonControl button && button.ReadValueFromEvent(eventPtr, out var value) &&
            UnityEngine.Mathf.Approximately(value, 0f) && UnityEngine.Mathf.Approximately(button.ReadValue(), 0f))
          released.Add(entry.Key);
      foreach (var control in released)
        if (gestures.TryGetValue(control, out var gesture)) RetireGesture(control, gesture);
    }

    private void RetireGesture(InputControl control, Gesture gesture)
    {
      if (!gestures.TryGetValue(control, out var current) || !ReferenceEquals(current, gesture)) return;
      gestures.Remove(control);
      StopActivation(gesture);
      PublishGestureState(gesture, new ResolvedActivationState(InputActivationPhase.Idle, 0, 0));
      gesture.EndFence();
      RefreshGestureSubscriptions();
    }

    private void RefreshGestureSubscriptions()
    {
      bool needsReconnectState = false;
      foreach (var entry in gestures)
        if (entry.Value.DeviceLost && entry.Key.device.added) { needsReconnectState = true; break; }
      if (needsReconnectState && !watchingReconnectState)
      {
        InputState.onChange += OnReconnectStateChanged;
        watchingReconnectState = true;
      }
      else if (!needsReconnectState && watchingReconnectState)
      {
        InputState.onChange -= OnReconnectStateChanged;
        watchingReconnectState = false;
      }
      if (gestures.Count == 0 && watchingGestureDevices)
      {
        InputSystem.onDeviceChange -= OnGestureDeviceChange;
        watchingGestureDevices = false;
      }
      RefreshActivationActionSubscription();
    }

    private async UniTask ObservePhysicalInvocation(Gesture gesture, int startIndex = 0)
    {
      bool startedOnRelease = gesture.PhysicalReleased;
      try
      {
        for (int index = startIndex; index < gesture.Candidates.Count; index++)
        {
          var candidate = gesture.Candidates[index];
          if (candidate.Claim.Claim.NativeTarget != null) return;
          if (startedOnRelease && candidate.Claim.Claim.Activation is InputPressActivation) return;
          if (candidate.Claim.Claim.Activation is InputReleaseCommitActivation)
          {
            if (!CanInvoke(candidate, true) || !candidate.Claim.Action.enabled || gesture.Token.IsCancellationRequested) return;
            if (!gesture.PhysicalReleased)
            {
              BeginReleaseActivation(gesture, candidate, gesture.PressedAt);
              return;
            }
          }
          else if (candidate.Claim.Claim.Activation is InputTimedHoldActivation hold)
          {
            if (!gesture.PhysicalReleased) BeginTimedHoldActivation(gesture, candidate, hold, gesture.PressedAt);
            return;
          }
          var result = await InvokeCandidateAsync(candidate, gesture.Origin,
            CancellationToken.None, gesture.Token, true, sourceControl: gesture.Control);
          await ReturnToOwnerThread();
          if (result != InputInvocationResult.Invoked || !CanInvoke(candidate, true) ||
              gesture.Token.IsCancellationRequested ||
              candidate.Claim.Claim.Propagation != InputPropagation.ContinueAfterInvocation) return;
        }
      }
      catch (Exception exception)
      {
        Serilog.Log.Error(exception, "Contextual input physical dispatch could not complete on its owner thread.");
      }
      finally
      {
        try
        {
          await ReturnToOwnerThread();
          gesture.EndExecution();
        }
        catch (Exception exception)
        {
          Serilog.Log.Error(exception, "Contextual input gesture cleanup could not return to its owner thread.");
        }
      }
    }

    private async UniTask<InputInvocationResult> InvokeCandidateAsync(Candidate candidate, InputCommandOrigin origin,
      CancellationToken callerCancellation, CancellationToken gestureCancellation, bool physical,
      Func<CancellationToken, UniTask<InputInvocationResult>> invocationOverride = null, InputControl sourceControl = null)
    {
      if (!CanInvoke(candidate, physical)) return InputInvocationResult.NotOwned;
      if (callerCancellation.IsCancellationRequested || gestureCancellation.IsCancellationRequested)
        return InputInvocationResult.Cancelled;
      var command = candidate.Command;
      var state = candidate.State;
      if (!state.Visible || !state.Enabled) return InputInvocationResult.Unavailable;

      using (var linked = CancellationTokenSource.CreateLinkedTokenSource(candidate.Token, callerCancellation, gestureCancellation))
      {
        var invocation = new ActiveInvocation(candidate, linked, physical);
        lock (activeInvocations) activeInvocations.Add(invocation);
        try
        {
          InputInvocationResult result = InputInvocationResult.Cancelled;
          Exception failure = null;
          try
          {
            result = await (invocationOverride != null ? invocationOverride(linked.Token)
              : command.InvokeWithContext != null
                ? command.InvokeWithContext(command.Target, new InputCommandInvocationContext(origin, sourceControl), linked.Token)
                : command.Invoke(command.Target, origin, linked.Token));
          }
          catch (Exception exception) { failure = exception; }

          await ReturnToOwnerThread();
          if (failure != null)
          {
            if (failure is OperationCanceledException &&
                (linked.IsCancellationRequested || !CanInvoke(candidate, physical))) return InputInvocationResult.Cancelled;
            ReportInvocationFault(candidate, origin, failure);
            if (!physical) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return InputInvocationResult.Unavailable;
          }
          if (linked.IsCancellationRequested || !CanInvoke(candidate, physical)) return InputInvocationResult.Cancelled;
          return result;
        }
        finally { lock (activeInvocations) activeInvocations.Remove(invocation); }
      }
    }

    private OwnerThreadAwaiter ReturnToOwnerThread() => new OwnerThreadAwaiter(this);

    // Schedule the awaiting method itself. A task completed before its await can
    // otherwise resume that method on the worker that observed the completion.
    private sealed class OwnerThreadAwaiter : INotifyCompletion
    {
      private readonly ContextualInputCoordinator coordinator;
      private Exception failure;

      public OwnerThreadAwaiter(ContextualInputCoordinator coordinator) => this.coordinator = coordinator;
      public OwnerThreadAwaiter GetAwaiter() => this;
      public bool IsCompleted => Thread.CurrentThread.ManagedThreadId == coordinator.ownerThread;

      public void OnCompleted(Action continuation)
      {
        try
        {
          var dispatcher = coordinator.ownerDispatcher;
          if (dispatcher != null && dispatcher.IsAvailable && dispatcher.TryPost(continuation)) return;
          failure = new InvalidOperationException("The owner-thread dispatcher rejected invocation completion.");
        }
        catch (Exception exception) { failure = exception; }
        continuation();
      }

      public void GetResult()
      {
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        if (!IsCompleted) throw new InvalidOperationException("The context dispatcher ran on the wrong thread.");
      }
    }

    private void ReportInvocationFault(Candidate candidate, InputCommandOrigin origin, Exception exception)
    {
      Serilog.Log.Error(exception, "Contextual input command {CommandId} failed", candidate.Command.Id.Value);
      if (disposed) return;
      try
      {
        faults.OnNext(new InputInvocationFault(candidate.Lease.Context, candidate.Command.Id, origin, exception));
      }
      catch (Exception observerException)
      {
        Serilog.Log.Error(observerException, "Contextual input fault observer failed");
      }
    }

    private void Remove(Lease lease)
    {
      if (!leases.Remove(lease)) return;
      RetirePendingValueTerminals(lease, false);
      foreach (var claim in lease.Claims) RemoveSubscription(claim.Action);
      var children = new List<Lease>();
      foreach (var candidate in leases)
        if (ReferenceEquals(candidate.Spec.Parent, lease)) children.Add(candidate);
      foreach (var child in children) child.Dispose();
      ReconcileOwnership();
    }

    private void RetirePendingValueTerminals(Lease lease, bool obsoleteOnly)
    {
      foreach (var entry in new List<KeyValuePair<InputAction, ValueGesture>>(pendingValueTerminals))
        if (ReferenceEquals(entry.Value.Candidate.Lease, lease) &&
            (!obsoleteOnly || entry.Value.Candidate.Generation != lease.Generation) &&
            pendingValueTerminals.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry.Value))
          CancelPendingValueTerminal(entry.Key);
    }

    public void Dispose()
    {
      if (disposed) return;
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Contextual input must be disposed on its owner thread.");
      disposed = true;
      foreach (var fence in new List<ValueActionFence>(valueActionFences.Values)) fence.Dispose();
      foreach (var action in new List<InputAction>(pendingValueTerminals.Keys)) CancelPendingValueTerminal(action);
      valueEventVersions.Clear();
      if (watchingTransferFocus) UnityEngine.Application.focusChanged -= OnTransferFocusChanged;
      watchingTransferFocus = false;
      if (sourceOwnership != null) sourceOwnership.Changed -= OnSourceOwnershipChanged;
      conflictResolver?.Dispose();
      if (watchingGestureDevices)
      {
        InputSystem.onDeviceChange -= OnGestureDeviceChange;
        watchingGestureDevices = false;
      }
      if (watchingReconnectState)
      {
        InputState.onChange -= OnReconnectStateChanged;
        watchingReconnectState = false;
      }
      if (watchingActivationActions)
      {
        InputSystem.onActionChange -= OnActivationActionChange;
        watchingActivationActions = false;
      }
      while (leases.Count > 0) leases[leases.Count - 1].Dispose();
      foreach (var value in new List<ValueGesture>(valueGestures.Values)) StopValueGesture(value);
      if (watchingValueDevices) { InputSystem.onDeviceChange -= OnValueDeviceChange; watchingValueDevices = false; }
      if (watchingValueInterruptionUpdates) InputSystem.onAfterUpdate -= ClearPendingValueInterruptions;
      watchingValueInterruptionUpdates = false;
      pendingValueInterruptions.Clear();
      foreach (var entry in gestures)
      {
        entry.Value.Transfer = null;
        StopActivation(entry.Value);
        if (!entry.Value.DeviceLost && entry.Key.device.added)
          InputState.RemoveChangeMonitor(entry.Key, this, entry.Value.MonitorIndex);
        entry.Value.Cancel();
        entry.Value.EndFence();
      }
      gestures.Clear();
      try { contextChanged.OnNext(Unit.Default); }
      catch (Exception exception) { Serilog.Log.Error(exception, "Contextual input disposal observer failed"); }
      contextChanged.Dispose();
      faults.Dispose();
    }

    private sealed class UnityOwnerDispatcher : IInputOwnerDispatcher
    {
      private readonly SynchronizationContext context;
      private readonly int thread;
      public UnityOwnerDispatcher(SynchronizationContext context, int thread)
      { this.context = context; this.thread = thread; }
      public bool IsAvailable => context != null;
      public bool IsOwnerThread => Thread.CurrentThread.ManagedThreadId == thread;
      public bool TryPost(Action action)
      {
        if (action == null) throw new ArgumentNullException(nameof(action));
        context.Post(_ => action(), null);
        return true;
      }
    }

    private static InputCommandOrigin OriginFor(InputControl control)
      => control?.device is Touchscreen ? InputCommandOrigin.Touch
        : control?.device is Pointer ? InputCommandOrigin.Pointer : InputCommandOrigin.KeyboardOrGamepad;

    private sealed class Gesture
    {
      private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
      private bool fenceEnded;
      public Gesture(InputControl control, List<Candidate> candidates, long monitorIndex, double pressedAt)
      {
        Control = control;
        Origin = OriginFor(control);
        Candidates = candidates;
        MonitorIndex = monitorIndex;
        PressedAt = pressedAt;
      }
      public InputControl Control { get; }
      public InputCommandOrigin Origin { get; }
      public List<Candidate> Candidates { get; }
      public long MonitorIndex { get; }
      public bool Dispatched { get; set; }
      public bool PhysicalReleased { get; set; }
      public bool PressCancelled { get; set; }
      public Lease SuppressingModal { get; set; }
      public int SuppressingModalGeneration { get; set; }
      public bool DeviceLost { get; set; }
      public bool TransferUsed { get; set; }
      public GestureTransfer Transfer { get; set; }
      public bool Executing { get; set; }
      public bool ActivationPending { get; set; }
      public bool HasTimedHold { get; set; }
      public bool HoldCompleted { get; set; }
      public bool NativeTimerArmed { get; set; }
      public bool NativeProgressTimerArmed { get; set; }
      public double PressedAt { get; set; }
      public float TapLimitSeconds { get; set; }
      public float HoldSeconds { get; set; }
      public float ProgressIntervalSeconds { get; set; }
      public Candidate PressCandidate { get; set; }
      public Candidate ReleaseCandidate { get; set; }
      public Candidate TapCandidate { get; set; }
      public Candidate HoldCandidate { get; set; }
      public IDisposable Timer { get; set; }
      public IDisposable ProgressTimer { get; set; }
      public CancellationTokenRegistration OwnerRegistration { get; set; }
      public CancellationToken Token => cancellation.Token;
      public void Cancel()
      {
        try { cancellation.Cancel(); }
        catch (AggregateException exception) { UnityEngine.Debug.LogException(exception); }
      }
      public void EndFence()
      {
        fenceEnded = true;
        if (!Executing) cancellation.Dispose();
      }
      public void EndExecution()
      {
        Executing = false;
        if (fenceEnded) cancellation.Dispose();
      }
    }

    private sealed class GestureTransfer
    {
      public GestureTransfer(Candidate release, Candidate cancellation) { Release = release; Cancellation = cancellation; }
      public Candidate Release { get; }
      public Candidate Cancellation { get; }
    }

    private sealed class ValueGesture
    {
      public ValueGesture(Candidate candidate, IInputValueHandler handler, InputControl control, long monitorIndex, object value, double time)
      { Candidate = candidate; Handler = handler; Control = control; MonitorIndex = monitorIndex; LastValue = value; StartedAt = time; }
      public Candidate Candidate { get; }
      public IInputValueHandler Handler { get; }
      public InputControl Control { get; set; }
      public long MonitorIndex { get; }
      public CancellationTokenSource Cancellation { get; } = new CancellationTokenSource();
      public CancellationTokenRegistration OwnerRegistration { get; set; }
      public object LastValue { get; set; }
      public double StartedAt { get; set; }
      public double Deadline { get; set; }
      public IDisposable Timer { get; set; }
      public bool NativeTimerArmed { get; set; }
      public bool InFlight { get; set; }
      public bool Closed { get; set; }
      public bool HasQueuedValue { get; set; }
      public object QueuedValue { get; set; }
      public InputValuePhase QueuedPhase { get; set; }
      public double QueuedTime { get; set; }
      public InputControl QueuedControl { get; set; }
      public InputValuePhase? Terminal { get; set; }
      public double TerminalTime { get; set; }
      public CancellationTokenSource TerminalCancellation { get; set; }
      public bool TerminalStarted { get; set; }
    }

    private sealed class Candidate
    {
      public Candidate(Lease lease, ResolvedClaim claim, Lease modal)
      {
        Lease = lease;
        Claim = claim;
        Command = claim.Claim.Command;
        Modal = modal;
        ModalGeneration = modal != null ? modal.Generation : 0;
        InModal = WithinModal(lease, modal);
        Generation = lease.Generation;
        Token = lease.Token;
      }
      public Candidate(Lease lease, InputCommand command, Lease modal)
      {
        Lease = lease;
        Command = command;
        Modal = modal;
        ModalGeneration = modal != null ? modal.Generation : 0;
        InModal = WithinModal(lease, modal);
        Generation = lease.Generation;
        Token = lease.Token;
      }
      public Lease Lease { get; }
      public ResolvedClaim Claim { get; }
      public InputCommand Command { get; }
      public InputCommandState State => Lease.GetCommandState(Command);
      public Lease Modal { get; }
      public int ModalGeneration { get; }
      public bool InModal { get; }
      public int Generation { get; }
      public CancellationToken Token { get; }
    }

    private sealed class ActiveInvocation
    {
      public ActiveInvocation(Candidate candidate, CancellationTokenSource cancellation, bool physical)
      { Candidate = candidate; Cancellation = cancellation; Physical = physical; }
      public Candidate Candidate { get; }
      public CancellationTokenSource Cancellation { get; }
      public bool Physical { get; }
    }

    private sealed class ResolvedClaim
    {
      public ResolvedClaim(InputContextClaim claim, InputAction action, List<InputControl> controls, List<InputAction> conflicts)
      {
        Claim = claim;
        Action = action;
        Controls = controls;
        Conflicts = conflicts;
        if (claim.Activation is InputTimedHoldActivation || claim.Activation is InputReleaseCommitActivation ||
            claim.Activation is InputPressActivation || claim.ValueHandler?.Repeat != null)
          ActivationState = new ResolvedActivationState(InputActivationPhase.Idle, 0, 0);
      }
      public ResolvedActivationState ActivationState { get; set; }
      public InputContextClaim Claim { get; }
      public InputAction Action { get; }
      public List<InputControl> Controls { get; }
      public List<InputAction> Conflicts { get; }
    }

    private sealed class Lease : IInputContextLease, IInputContextStateUpdaterSource, IInputGatedOwnerInspection
    {
      private readonly ContextualInputCoordinator coordinator;
      private CancellationTokenSource cancellation = new CancellationTokenSource();
      private CancellationTokenRegistration ownerLifetimeRegistration;
      private IDisposable modalOwnership;
      private int retirementRequested;
      private bool active;
      private Dictionary<InputCommandId, InputCommandState> stateOverrides = new Dictionary<InputCommandId, InputCommandState>();
      public Lease(ContextualInputCoordinator coordinator, InputContextSpec spec,
        List<ResolvedClaim> claims, long serial)
      {
        this.coordinator = coordinator;
        Spec = spec;
        Claims = claims;
        Serial = serial;
        active = true;
      }
      public InputContextSpec Spec { get; private set; }
      public ContextualInputCoordinator Coordinator => coordinator;
      public List<ResolvedClaim> Claims { get; private set; }
      public long Serial { get; }
      public int Generation { get; private set; }
      public CancellationToken Token => cancellation.Token;
      public InputContextId Context => Spec.Id;
      public bool IsActive => active && Volatile.Read(ref retirementRequested) == 0;
      public void BindOwnerLifetime()
      {
        if (!Spec.Lifetime.CanBeCanceled) return;
        var registration = Spec.Lifetime.Register(RequestRetirement);
        if (!active) registration.Dispose();
        else ownerLifetimeRegistration = registration;
      }

      private void RequestRetirement()
      {
        if (Interlocked.Exchange(ref retirementRequested, 1) != 0) return;
        if (Thread.CurrentThread.ManagedThreadId == coordinator.ownerThread)
        {
          CompleteRetirement();
          return;
        }
        try
        {
          if (coordinator.ownerDispatcher != null && coordinator.ownerDispatcher.IsAvailable &&
              coordinator.ownerDispatcher.TryPost(CompleteRetirement)) return;
          UnityEngine.Debug.LogError("The owner-thread dispatcher rejected context cleanup after registration.");
        }
        catch (Exception exception) { UnityEngine.Debug.LogException(exception); }
      }
      public InputCommandState GetCommandState(InputCommand command)
        => stateOverrides.TryGetValue(command.Id, out var state) ? state : command.State;

      public bool TryCaptureOwnership(IInputActionSource expectedSource, InputAction owningAction, Guid owningBindingId,
        InputAction gatedAction, Guid gatedBindingId, out Func<bool> isCurrent)
      {
        isCurrent = null;
        if (Thread.CurrentThread.ManagedThreadId != coordinator.ownerThread ||
            !ReferenceEquals(coordinator.source, expectedSource) || coordinator.disposed || !IsHierarchyActive(this)) return false;
        if (!TryBindingPath(owningAction, owningBindingId, out var owningPath) ||
            !TryBindingPath(gatedAction, gatedBindingId, out var gatedPath) ||
            !string.Equals(owningPath, gatedPath, StringComparison.OrdinalIgnoreCase)) return false;
        int capturedGeneration = Generation;
        long capturedTopology = coordinator.ownershipVersion;
        bool Current() => Thread.CurrentThread.ManagedThreadId == coordinator.ownerThread &&
          !coordinator.disposed && IsHierarchyActive(this) && Generation == capturedGeneration &&
          coordinator.ownershipVersion == capturedTopology &&
          TryBindingPath(owningAction, owningBindingId, out var currentOwning) &&
          TryBindingPath(gatedAction, gatedBindingId, out var currentGated) &&
          string.Equals(currentOwning, owningPath, StringComparison.OrdinalIgnoreCase) &&
          string.Equals(currentGated, gatedPath, StringComparison.OrdinalIgnoreCase) &&
          HasWinningClaim(owningAction, gatedAction, owningPath);
        if (!Current()) return false;
        isCurrent = Current;
        return true;
      }

      private static bool TryBindingPath(InputAction action, Guid bindingId, out string path)
      {
        path = null;
        if (action == null || bindingId == Guid.Empty) return false;
        foreach (var binding in action.bindings)
        {
          if (binding.id != bindingId) continue;
          if (binding.isComposite || binding.isPartOfComposite || string.IsNullOrEmpty(binding.effectivePath)) return false;
          path = binding.effectivePath;
          return true;
        }
        return false;
      }

      private bool HasWinningClaim(InputAction owningAction, InputAction gatedAction, string path)
      {
        foreach (var claim in Claims)
        {
          if (!ReferenceEquals(claim.Action, owningAction) || !claim.Conflicts.Contains(gatedAction)) continue;
          bool anyControl = false;
          foreach (var gatedControl in gatedAction.controls)
          {
            bool matches;
            try { matches = InputControlPath.Matches(path, gatedControl); }
            catch (ArgumentException) { return false; }
            if (!matches) continue;
            anyControl = true;
            if (!claim.Controls.Contains(gatedControl)) return false;
            var candidates = coordinator.BuildCandidates(gatedControl);
            if (candidates.Count == 0 || !ReferenceEquals(candidates[0].Lease, this) ||
                !ReferenceEquals(candidates[0].Claim, claim)) return false;
          }
          if (anyControl) return true;
        }
        return false;
      }

      public IInputContextStateUpdater CaptureStateUpdater()
      {
        if (Thread.CurrentThread.ManagedThreadId != coordinator.ownerThread)
          throw new InvalidOperationException("Command state authority must be captured on the owner thread.");
        if (coordinator.disposed || !IsHierarchyActive(this))
          throw new InvalidOperationException("The context is no longer active.");
        return new StateUpdater(this, Generation);
      }

      private bool TryUpdateCommandStates(int expectedGeneration,
        IReadOnlyDictionary<InputCommandId, InputCommandState> updates, out string error)
      {
        if (Thread.CurrentThread.ManagedThreadId != coordinator.ownerThread)
          throw new InvalidOperationException("Command states must be updated on the owner thread.");
        error = null;
        if (coordinator.disposed || !IsHierarchyActive(this) || Generation != expectedGeneration)
        { error = "The context generation is no longer active."; return false; }
        if (updates == null)
        { error = "Command-state updates are required."; return false; }

        var known = new HashSet<InputCommandId>();
        foreach (var claim in Claims) known.Add(claim.Claim.Command.Id);
        foreach (var command in Spec.DirectCommands) known.Add(command.Id);
        var next = new Dictionary<InputCommandId, InputCommandState>(stateOverrides);
        bool changed = false;
        foreach (var update in updates)
        {
          if (!known.Contains(update.Key))
          { error = "The context does not own one of the supplied command IDs."; return false; }
          next[update.Key] = update.Value;
          changed = true;
        }
        if (!IsHierarchyActive(this) || Generation != expectedGeneration)
        { error = "The context generation is no longer active."; return false; }
        if (!changed) return true;
        stateOverrides = next;
        coordinator.ReconcileCommandAvailability(this, expectedGeneration);
        if (IsHierarchyActive(this) && Generation == expectedGeneration) coordinator.PublishStateChange();
        return true;
      }
      private sealed class StateUpdater : IInputContextStateUpdater
      {
        private readonly Lease owner;
        private readonly int generation;
        internal StateUpdater(Lease owner, int generation) { this.owner = owner; this.generation = generation; }
        public bool TryUpdateCommandStates(IReadOnlyDictionary<InputCommandId, InputCommandState> updates, out string error)
          => owner.TryUpdateCommandStates(generation, updates, out error);
      }

      public bool TryReplace(InputContextSpec replacement, out string error)
        => coordinator.Replace(this, replacement, out error);
      public void UpdateModalOwnership(bool modal)
      {
        if (modal && modalOwnership == null && coordinator.source is IInputOwnershipSource source)
          modalOwnership = source.Ownership.AcquireModal(this);
        else if (!modal && modalOwnership != null)
        {
          var previous = modalOwnership;
          modalOwnership = null;
          previous.Dispose();
        }
      }
      public CancellationTokenSource ReplaceSnapshot(InputContextSpec replacement, List<ResolvedClaim> claims)
      {
        var previous = cancellation;
        cancellation = new CancellationTokenSource();
        Spec = replacement;
        Claims = claims;
        stateOverrides = new Dictionary<InputCommandId, InputCommandState>();
        Generation++;
        return previous;
      }
      public void Dispose()
      {
        if (Thread.CurrentThread.ManagedThreadId != coordinator.ownerThread)
        {
          RequestRetirement();
          return;
        }
        Interlocked.Exchange(ref retirementRequested, 1);
        CompleteRetirement();
      }

      private void CompleteRetirement()
      {
        if (Thread.CurrentThread.ManagedThreadId != coordinator.ownerThread)
          throw new InvalidOperationException("The context dispatcher ran cleanup on the wrong thread.");
        if (!active) return;
        active = false;
        try { coordinator.Remove(this); }
        finally
        {
          try { cancellation.Cancel(); }
          finally
          {
            ownerLifetimeRegistration.Dispose();
            UpdateModalOwnership(false);
            coordinator.PublishOwnershipChange();
          }
        }
      }
    }
  }
}
