using System;
using System.Collections.Generic;
using System.Threading;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Reports a currently eligible scoped owner and a gated consumer path.</summary>
  /// <remarks>This alone does not prove coverage of every consumer or authorize a rebinding exemption.</remarks>
  public interface IInputVerifiedSharingAuthority
  {
    bool IsCurrent { get; }
  }

  /// <summary>Candidate-specific sharing decision; unknown or unverified inputs must return false.</summary>
  public interface IInputBindingSharingPolicy
  {
    bool IsSharingExempt(InputAction action, Guid bindingId, string candidatePath,
      InputAction conflictingAction, Guid conflictingBindingId);
  }

  /// <summary>Routes action callbacks through their execution source's contextual consumption boundary.</summary>
  /// <remarks>Gateway subscriptions alone do not prove that every consumer participates in the boundary.</remarks>
  public sealed class InputGatedActionGateway : IDisposable
  {
    private readonly IInputActionSource source;
    private readonly InputActionConflictBoundary boundary;
    private readonly InputService lifetimeSource;
    private readonly int ownerThread;
    private readonly List<Subscription> subscriptions = new List<Subscription>();
    private readonly Dictionary<InputAction, long> bindingVersions = new Dictionary<InputAction, long>();
    private long subscriptionVersion;
    private bool disposed;

    public InputGatedActionGateway(IInputActionSource source)
    {
      this.source = source ?? throw new ArgumentNullException(nameof(source));
      if (!(source is IInputOwnershipSource ownership) || ownership.Ownership == null || ownership.Ownership.Conflicts == null)
        throw new ArgumentException("The input source must provide a contextual conflict boundary.", nameof(source));
      boundary = ownership.Ownership.Conflicts;
      ownerThread = Thread.CurrentThread.ManagedThreadId;
      InputSystem.onActionChange += OnActionChange;
      lifetimeSource = source as InputService;
      if (lifetimeSource != null) lifetimeSource.Disposed += OnSourceDisposed;
    }

    /// <summary>Subscribes to the resolved execution action; dispose on the owner thread to retire the callback.</summary>
    public IDisposable Subscribe(InputAction action, Action<InputAction.CallbackContext> consumer)
    {
      RequireOwnerThread();
      if (disposed) throw new ObjectDisposedException(nameof(InputGatedActionGateway));
      if (action == null) throw new ArgumentNullException(nameof(action));
      if (consumer == null) throw new ArgumentNullException(nameof(consumer));
      var resolved = source.ResolveRuntimeAction(action);
      if (resolved == null) throw new ArgumentException("The action could not be resolved.", nameof(action));
      var subscription = new Subscription(this, resolved, consumer);
      subscriptions.Add(subscription);
      try { resolved.performed += subscription.OnPerformed; }
      catch { subscriptions.Remove(subscription); throw; }
      subscriptionVersion++;
      return subscription;
    }

    /// <summary>Captures a current owner/gated-consumer relation; it does not verify other consumers.</summary>
    public bool TryCaptureAuthority(IInputContextLease owner, InputAction owningAction, Guid owningBindingId,
      InputAction gatedAction, Guid gatedBindingId, out IInputVerifiedSharingAuthority authority)
    {
      RequireOwnerThread();
      authority = null;
      if (disposed || !(owner is IInputGatedOwnerInspection inspection) || owningAction == null || gatedAction == null)
        return false;
      var resolvedOwner = source.ResolveRuntimeAction(owningAction);
      var resolvedGated = source.ResolveRuntimeAction(gatedAction);
      if (!IsSourceAction(resolvedOwner) || !IsSourceAction(resolvedGated) || !HasSubscriber(resolvedGated) ||
          !inspection.TryCaptureOwnership(source, resolvedOwner, owningBindingId, resolvedGated, gatedBindingId, out var current))
        return false;
      authority = new ScopedAuthority(this, resolvedOwner, resolvedGated, subscriptionVersion,
        BindingVersion(resolvedOwner), BindingVersion(resolvedGated), current);
      return true;
    }

    private bool HasSubscriber(InputAction action)
    {
      foreach (var subscription in subscriptions)
        if (ReferenceEquals(subscription.Action, action)) return true;
      return false;
    }

    private bool IsSourceAction(InputAction action)
    {
      var asset = source.RuntimeActions;
      if (action == null || asset == null) return false;
      foreach (var map in asset.actionMaps)
        foreach (var candidate in map.actions)
          if (ReferenceEquals(candidate, action)) return true;
      return false;
    }

    private sealed class ScopedAuthority : IInputVerifiedSharingAuthority
    {
      private readonly InputGatedActionGateway gateway;
      private readonly InputAction ownerAction, gatedAction;
      private readonly long version, ownerBindingVersion, gatedBindingVersion;
      private readonly Func<bool> ownerCurrent;
      internal ScopedAuthority(InputGatedActionGateway gateway, InputAction ownerAction, InputAction gatedAction,
        long version, long ownerBindingVersion, long gatedBindingVersion, Func<bool> ownerCurrent)
      {
        this.gateway = gateway; this.ownerAction = ownerAction; this.gatedAction = gatedAction;
        this.version = version; this.ownerBindingVersion = ownerBindingVersion; this.gatedBindingVersion = gatedBindingVersion;
        this.ownerCurrent = ownerCurrent;
      }
      private bool VersionsMatch() => gateway.BindingVersion(ownerAction) == ownerBindingVersion &&
        gateway.BindingVersion(gatedAction) == gatedBindingVersion;
      public bool IsCurrent => Thread.CurrentThread.ManagedThreadId == gateway.ownerThread && !gateway.disposed &&
        gateway.subscriptionVersion == version && gateway.IsSourceAction(ownerAction) && gateway.IsSourceAction(gatedAction) &&
        gateway.HasSubscriber(gatedAction) && VersionsMatch() && ownerCurrent() && VersionsMatch();
    }

    private long BindingVersion(InputAction action)
      => bindingVersions.TryGetValue(action, out var version) ? version : 0;

    private void OnActionChange(object changed, InputActionChange change)
    {
      if (disposed || change != InputActionChange.BoundControlsAboutToChange) return;
      var asset = source.RuntimeActions;
      if (asset == null) return;
      foreach (var map in asset.actionMaps)
      {
        if (!ReferenceEquals(changed, asset) && !ReferenceEquals(changed, map) && !(changed is InputAction)) continue;
        foreach (var action in map.actions)
          if (ReferenceEquals(changed, asset) || ReferenceEquals(changed, map) || ReferenceEquals(changed, action))
            bindingVersions[action] = BindingVersion(action) + 1;
      }
    }

    private void RequireOwnerThread()
    {
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Gated input subscriptions must be managed on their owner thread.");
    }

    private void OnSourceDisposed(InputService _) => Dispose();

    public void Dispose()
    {
      RequireOwnerThread();
      if (disposed) return;
      disposed = true;
      InputSystem.onActionChange -= OnActionChange;
      if (lifetimeSource != null) lifetimeSource.Disposed -= OnSourceDisposed;
      foreach (var subscription in subscriptions.ToArray()) subscription.Dispose();
      bindingVersions.Clear();
    }

    private sealed class Subscription : IDisposable
    {
      private InputGatedActionGateway owner;
      private readonly InputAction action;
      private readonly Action<InputAction.CallbackContext> consumer;
      internal Subscription(InputGatedActionGateway owner, InputAction action, Action<InputAction.CallbackContext> consumer)
      { this.owner = owner; this.action = action; this.consumer = consumer; }

      internal InputAction Action => action;

      internal void OnPerformed(InputAction.CallbackContext context)
      {
        var current = owner;
        if (current == null || current.disposed || context.control == null ||
            !ReferenceEquals(context.action, action) || current.boundary.IsConsumed(context.action, context.control)) return;
        consumer(context);
      }

      public void Dispose()
      {
        var current = owner;
        if (current == null) return;
        current.RequireOwnerThread();
        owner = null;
        action.performed -= OnPerformed;
        current.subscriptions.Remove(this);
        current.subscriptionVersion++;
      }
    }
  }

  /// <summary>Inert per-binding adapter; authored coexistence remains separate from runtime authority.</summary>
  public sealed class InputVerifiedSharingPolicy : IInputBindingConflictPolicy, IInputBindingSharingPolicy
  {
    private readonly IInputBindingConflictPolicy coexistence;
    public InputVerifiedSharingPolicy(IInputBindingConflictPolicy coexistence, IInputVerifiedSharingAuthority authority)
      => this.coexistence = coexistence ?? throw new ArgumentNullException(nameof(coexistence));
    public bool CanCoexist(InputAction action, InputAction conflictingAction)
      => coexistence.CanCoexist(action, conflictingAction);
    public bool IsSharingExempt(InputAction action, Guid bindingId, string candidatePath,
      InputAction conflictingAction, Guid conflictingBindingId) => false;
  }
}
