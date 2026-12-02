using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace MToolKit.ContextMenus.Input
{
  /// <summary>Routes one authored context profile through the shared input coordinator.</summary>
  public sealed class ContextualMenuInputRouter : IDisposable
  {
    private readonly IMenuInputTarget target;
    private readonly InputGestureTransferCoordinator transfer;
    private readonly InputCommandId releaseId = new InputCommandId(Guid.NewGuid());
    private readonly InputCommandId cancelId = new InputCommandId(Guid.NewGuid());
    private readonly InputAction point;
    private readonly bool samplePointerOnHoldRelease;
    private readonly List<IDisposable> actionEnablement = new List<IDisposable>();
    private IInputContextLease lease;
    private bool disposed;

    public ContextualMenuInputRouter(IMenuInputTarget target, InputContextProfile profile,
      IInputActionSource source, IContextualInputCoordinator coordinator,
      int priority = 100, bool modal = true, IInputContextLease parent = null, object contextOwner = null,
      bool samplePointerOnHoldRelease = true)
    {
      this.target = target ?? throw new ArgumentNullException(nameof(target));
      this.samplePointerOnHoldRelease = samplePointerOnHoldRelease;
      if (profile == null) throw new ArgumentNullException(nameof(profile));
      if (source == null) throw new ArgumentNullException(nameof(source));
      if (coordinator == null) throw new ArgumentNullException(nameof(coordinator));
      if (!profile.TryResolveAll(source, out var bindings))
        throw new ArgumentException("The menu profile contains invalid roles, actions, gestures or activation policies for this input source.", nameof(profile));

      transfer = new InputGestureTransferCoordinator(coordinator);
      var claims = new List<InputContextClaim>(bindings.Count);
      var available = new InputCommandState(true, true);
      foreach (var binding in bindings)
        if (binding.Role.Equals(InputStandardRoles.Point)) point = binding.Action;
      foreach (var binding in bindings)
      {
        var role = binding.Role;
        var id = new InputCommandId(Guid.NewGuid());
        if (role.Equals(InputStandardRoles.Navigate))
        {
          claims.Add(InputValueClaim.CreateWithLifecycle<ContextualMenuInputRouter, Vector2>(binding, id, this,
            available, (router, value, cancellation) =>
            {
              router.Navigate(value);
              return UniTask.FromResult(InputInvocationResult.Invoked);
            }));
          continue;
        }
        if (role.Equals(InputStandardRoles.Point))
        {
          claims.Add(InputValueClaim.CreateWithLifecycle<ContextualMenuInputRouter, Vector2>(binding, id, this,
            available, (router, value, cancellation) =>
            {
              if (value.Phase != InputValuePhase.Cancelled) router.target.Point(value.Value);
              return UniTask.FromResult(InputInvocationResult.Invoked);
            }));
          continue;
        }

        Action<InputCommandInvocationContext> operation;
        if (role.Equals(InputStandardRoles.Submit) || role.Equals(InputStandardRoles.PointerSubmit)) operation = Confirm;
        else if (role.Equals(InputStandardRoles.Back)) operation = Back;
        else if (role.Equals(InputStandardRoles.DismissAll)) operation = _ => target.Cancel();
        else if (role.Equals(InputStandardRoles.Previous)) operation = _ => target.Page(-1);
        else if (role.Equals(InputStandardRoles.Next)) operation = _ => target.Page(1);
        else if (role.Equals(InputStandardRoles.CategoryNext)) operation = _ => target.SwitchRing();
        else if (role.Equals(MenuInputRoles.PreviousWheel)) operation = _ => (target as IMenuWheelGroupInputTarget)?.CycleWheel(-1);
        else if (role.Equals(MenuInputRoles.NextWheel)) operation = _ => (target as IMenuWheelGroupInputTarget)?.CycleWheel(1);
        else if (role.Equals(InputStandardRoles.Auxiliary)) operation = _ => target.InvokeSecondary(0);
        else if (role.Equals(InputStandardRoles.Additional)) operation = _ => target.InvokeSecondary(1);
        else if (role.Equals(InputStandardRoles.FurtherAuxiliary1)) operation = _ => target.InvokeSecondary(2);
        else if (role.Equals(InputStandardRoles.FurtherAuxiliary2)) operation = _ => target.InvokeSecondary(3);
        else throw new ArgumentException($"Menu profile contains an unsupported input role '{role.Value}'.", nameof(profile));

        var command = InputCommand.CreateWithContext(id, operation, available, (invoke, context, cancellation) =>
        {
          invoke(context);
          return UniTask.FromResult(InputInvocationResult.Invoked);
        });
        claims.Add(new InputContextClaim(role, binding.Action, command, binding.Gesture, binding.Activation, binding.Conflicts));
      }

      var release = InputCommand.CreateWithContext(releaseId, this, available, (router, context, cancellation) =>
      {
        if (IsPointerOrigin(context.Origin) && router.target is IMenuPointerConfirmationTarget pointer)
        {
          if (router.samplePointerOnHoldRelease) router.UpdatePointer(context.Control);
          pointer.EndPointerHold();
        }
        else router.target.EndHold();
        return UniTask.FromResult(InputInvocationResult.Invoked);
      });
      var cancel = InputCommand.Create(cancelId, this, available, (router, origin, cancellation) =>
      {
        router.target.Cancel();
        return UniTask.FromResult(InputInvocationResult.Invoked);
      });
      lease = coordinator.Register(new InputContextSpec(contextOwner ?? target, new InputContextId(Guid.NewGuid()), priority,
        modal, true, claims, parent, directCommands: new[] { release, cancel }));
      try
      {
        // Dedicated action maps may be disabled outside the menu. Acquire enablement after
        // the context owns input so an initial state check cannot replay gameplay input.
        if (source is IInputOwnershipSource owner)
        {
          var actions = new HashSet<InputAction>();
          foreach (var binding in bindings)
            if (actions.Add(binding.Action))
              actionEnablement.Add(owner.Ownership.AcquireActionEnablement(binding.Action));
        }
      }
      catch
      {
        Dispose();
        throw;
      }
    }

    public IInputContextLease Lease => lease;

    /// <summary>Transfers an active opener gesture; it does not replay the press.</summary>
    public bool TryTransferHeldActivation(IInputContextLease openingLease, InputGestureId gesture)
    {
      if (disposed) throw new ObjectDisposedException(nameof(ContextualMenuInputRouter));
      if (!transfer.TryTransfer(openingLease, gesture, lease, releaseId, cancelId)) return false;
      target.BeginHold();
      return true;
    }

    private void Back(InputCommandInvocationContext context)
    {
      if (IsPointerOrigin(context.Origin)) BackAfterInputUpdate().Forget();
      else target.Back();
    }

    private async UniTask BackAfterInputUpdate()
    {
      // Back can retire the modal and enable a second action bound to the same mouse button.
      await UniTask.Yield(PlayerLoopTiming.Update);
      if (!disposed) target.Back();
    }

    private void Confirm(InputCommandInvocationContext context)
    {
      if (IsPointerOrigin(context.Origin) && target is IMenuPointerConfirmationTarget pointer)
      {
        UpdatePointer(context.Control);
        pointer.ConfirmPointer();
      }
      else target.Confirm();
    }

    private void UpdatePointer(InputControl source)
    {
      if (point == null) return;
      for (var current = source; current != null && !(current is InputDevice); current = current.parent)
      {
        if (current is TouchControl touch)
        {
          target.Point(touch.position.ReadValue());
          return;
        }
      }
      if (source?.device is Pointer pointer)
        target.Point(pointer.position.ReadValue());
      else target.Point(point.ReadValue<Vector2>());
    }

    private static bool IsPointerOrigin(InputCommandOrigin origin)
      => origin == InputCommandOrigin.Pointer || origin == InputCommandOrigin.Touch;

    private void Navigate(InputValueEvent<Vector2> value)
    {
      bool analog = IsAnalog(value.Control);
      if (value.Phase == InputValuePhase.Cancelled || value.Phase == InputValuePhase.Ended)
      {
        if (analog) target.Navigate(Vector2.zero, true);
      }
      else if (analog || value.Value != Vector2.zero) target.Navigate(value.Value, analog);
    }

    private static bool IsAnalog(InputControl control)
    {
      for (var current = control; current != null && !(current is InputDevice); current = current.parent)
      {
        if (current is DpadControl) return false;
        if (current is StickControl) return true;
      }
      return false;
    }

    public void Dispose()
    {
      if (disposed) return;
      disposed = true;
      var current = lease;
      lease = null;
      try { current?.Dispose(); }
      finally
      {
        for (int i = actionEnablement.Count - 1; i >= 0; i--)
          actionEnablement[i].Dispose();
        actionEnablement.Clear();
      }
    }
  }
}
