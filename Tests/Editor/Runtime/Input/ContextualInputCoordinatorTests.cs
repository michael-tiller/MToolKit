using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [Test]
    public async Task DirectCommandContextHasNoPhysicalControl()
    {
      using var fixture = new Fixture();
      var owner = new object(); var id = NewCommand();
      InputCommandInvocationContext received = default;
      var command = InputCommand.CreateWithContext(id, owner, new InputCommandState(true, true),
        (_, context, __) => { received = context; return UniTask.FromResult(InputInvocationResult.Invoked); });
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
        new InputContextClaim(fixture.Role, fixture.HighAction, command)));
      var result = await fixture.Router.TryInvokeAsync(lease, id, InputCommandOrigin.Pointer).AsTask();
      Assert.That(result, Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(received.Origin, Is.EqualTo(InputCommandOrigin.Pointer));
      Assert.That(received.Control, Is.Null, "A direct invocation must not invent a physical source.");
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PhysicalOverlapUsesPriorityRegardlessOfActionAndRegistrationOrder(
      bool highActionFirst, bool highRegistrationFirst)
    {
      using var fixture = new Fixture(highActionFirst);
      int low = 0, high = 0;
      var lowSpec = fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => low++));
      var highSpec = fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => high++));
      if (highRegistrationFirst)
      {
        fixture.Register(highSpec);
        fixture.Register(lowSpec);
      }
      else
      {
        fixture.Register(lowSpec);
        fixture.Register(highSpec);
      }

      fixture.Press();

      TestContext.WriteLine("Observed action callback order: " + string.Join(", ", fixture.CallbackOrder));
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1), "Both real actions received the physical event.");
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(high, Is.EqualTo(1), "The higher-priority owner receives exactly one invocation.");
      Assert.That(low, Is.Zero, "Callback or registration order must not give the lower owner the gesture.");
    }

    [Test]
    public void ModalBoundaryOutranksFocusedChildInCoveredView()
    {
      using var fixture = new Fixture();
      int covered = 0, modal = 0;
      var coveredRoot = fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false));
      fixture.Register(fixture.Spec(new object(), NewContext(), 1000, false, true,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => covered++), parent: coveredRoot));
      fixture.Register(fixture.Spec(new object(), NewContext(), 1, true, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => modal++)));

      fixture.Press();

      Assert.That(modal, Is.EqualTo(1));
      Assert.That(covered, Is.Zero, "A covered view's stale focus cannot outrank a modal boundary.");
    }

    [Test]
    public void FocusedChildWithinTopModalOutranksItsEnclosingView()
    {
      using var fixture = new Fixture();
      int modal = 0, focused = 0;
      var modalRoot = fixture.Register(fixture.Spec(new object(), NewContext(), 100, true, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => modal++)));
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, true,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => focused++), parent: modalRoot));

      fixture.Press();

      Assert.That(focused, Is.EqualTo(1));
      Assert.That(modal, Is.Zero, "Focus ranks within the active modal before its enclosing view.");
    }

    [TestCase(true, false, TestName = "DisabledOwnedClaimConsumes")]
    [TestCase(false, true, TestName = "HiddenOwnedClaimConsumes")]
    public void UnavailableOwnedClaimConsumesWithoutInvokingLowerOwner(bool visible, bool enabled)
    {
      using var fixture = new Fixture();
      int low = 0, high = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => low++)));
      fixture.Register(fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => high++,
          new InputCommandState(visible, enabled), InputPropagation.ContinueAfterInvocation)));

      fixture.Press();

      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1));
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(high, Is.Zero, "Unavailable commands cannot invoke their target.");
      Assert.That(low, Is.Zero, "An owned unavailable action must not fall through, even when propagation is configured.");
    }

    [Test]
    public void EnabledOwnerPropagatesOnlyWhenExplicitlyRequested()
    {
      using var fixture = new Fixture();
      var order = new List<string>();
      var topOwner = new object();
      var topId = NewContext();
      var topCommand = NewCommand();
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => order.Add("lower"))));
      var top = fixture.Register(fixture.Spec(topOwner, topId, 10, false, false,
        fixture.Claim(fixture.HighAction, topCommand, topOwner, () => order.Add("top"))));

      fixture.Press();
      CollectionAssert.AreEqual(new[] { "top" }, order);
      fixture.Release();
      order.Clear();
      var propagating = fixture.Spec(topOwner, topId, 10, false, false,
        fixture.Claim(fixture.HighAction, topCommand, topOwner, () => order.Add("top"),
          new InputCommandState(true, true), InputPropagation.ContinueAfterInvocation));
      Assert.That(top.TryReplace(propagating, out var error), Is.True, error);

      fixture.Press();

      CollectionAssert.AreEqual(new[] { "top", "lower" }, order);
    }

    [Test]
    public void ModalUnclaimedRolePropagatesOnlyWhenExplicitlyAllowed()
    {
      using var fixture = new Fixture();
      int lower = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => lower++)));
      var modalOwner = new object();
      var modalId = NewContext();
      var modal = fixture.Register(fixture.Spec(modalOwner, modalId, 10, true, false));

      fixture.Press();
      Assert.That(lower, Is.Zero, "An unclaimed role remains behind the modal boundary.");
      fixture.Release();
      var allowing = fixture.Spec(modalOwner, modalId, 10, true, false,
        allowedPropagation: new[] { fixture.Role });
      Assert.That(modal.TryReplace(allowing, out var error), Is.True, error);

      fixture.Press();

      Assert.That(lower, Is.EqualTo(1));
    }

    [Test]
    public void NeutralReplacementKeepsLeaseAndDispatchesOnlyNewCommand()
    {
      using var fixture = new Fixture();
      int original = 0, replacement = 0;
      var owner = new object();
      var contextId = NewContext();
      var originalClaim = fixture.Claim(fixture.HighAction, NewCommand(), owner, () => original++);
      var lease = fixture.Register(fixture.Spec(owner, contextId, 10, false, false, originalClaim));

      fixture.Press();
      Assert.That(original, Is.EqualTo(1));
      Assert.That(replacement, Is.Zero);
      fixture.Release();

      var replacementClaim = fixture.Claim(fixture.LowAction, NewCommand(), owner, () => replacement++);
      var accepted = lease.TryReplace(fixture.Spec(owner, contextId, 10, false, false, replacementClaim),
        out var error);
      Assert.That(accepted, Is.True, error);
      Assert.That(lease.IsActive, Is.True);
      Assert.That(lease.Context, Is.EqualTo(contextId));
      fixture.Press();
      Assert.That(original, Is.EqualTo(1), "Retired command cannot receive a later press.");
      Assert.That(replacement, Is.EqualTo(1), "The same live lease routes the new command.");
      fixture.Release();

      lease.Dispose();
      lease.Dispose();
      Assert.That(lease.IsActive, Is.False);
      fixture.Press();
      Assert.That(original, Is.EqualTo(1));
      Assert.That(replacement, Is.EqualTo(1), "Disposal retires the new action subscription.");
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ExplicitPropagationRunsTopThenLowerRegardlessOfActionAndRegistrationOrder(
      bool highActionFirst, bool highRegistrationFirst)
    {
      using var fixture = new Fixture(highActionFirst);
      var order = new List<string>();
      var lowSpec = fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => order.Add("lower")));
      var highSpec = fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => order.Add("top"),
          new InputCommandState(true, true), InputPropagation.ContinueAfterInvocation));
      if (highRegistrationFirst)
      {
        fixture.Register(highSpec);
        fixture.Register(lowSpec);
      }
      else
      {
        fixture.Register(lowSpec);
        fixture.Register(highSpec);
      }

      fixture.Press();

      TestContext.WriteLine("Observed action callback order: " + string.Join(", ", fixture.CallbackOrder));
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1), "Both real actions received the physical event.");
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      CollectionAssert.AreEqual(new[] { "top", "lower" }, order,
        "Explicit propagation invokes top then lower once each, independent of callback order.");
    }

    [Test]
    public void SuccessfulReplacementDuringGestureCannotReplayOrExposeLowerOwner()
    {
      using var fixture = new Fixture();
      var faults = new List<InputInvocationFault>();
      using var observed = fixture.Router.InvocationFaults.Subscribe(faults.Add);
      int lower = 0, old = 0, replacement = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => lower++)));
      var owner = new object();
      var contextId = NewContext();
      IInputContextLease lease = null;
      bool replacementAttempted = false, replacementAccepted = false;
      string replacementError = null;
      var replacementSpec = fixture.Spec(owner, contextId, 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => replacement++));
      lease = fixture.Register(fixture.Spec(owner, contextId, 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () =>
        {
          old++;
          replacementAttempted = true;
          replacementAccepted = lease.TryReplace(replacementSpec, out replacementError);
        })));

      fixture.Press();
      Assert.That(faults, Is.Empty, "The physical handler did not throw.");
      Assert.That(replacementAttempted, Is.True, "The old command attempted replacement.");
      Assert.That(replacementAccepted, Is.True, replacementError);
      Assert.That(old, Is.EqualTo(1));
      Assert.That(replacement, Is.Zero, "The opening gesture cannot invoke the replacement.");
      Assert.That(lower, Is.Zero, "Replacement cannot create a lower-owner gap.");
      fixture.Press();
      Assert.That(replacement, Is.Zero, "A held input remains quarantined.");
      fixture.Release();
      Assert.That(replacement, Is.Zero, "Release following replacement is not a new command.");
      fixture.Press();
      Assert.That(replacement, Is.EqualTo(1), "A fresh press after neutral can reach the replacement.");
      Assert.That(lower, Is.Zero);
      Assert.That(faults, Is.Empty);
      lease.Dispose();
      lease.Dispose();
      Assert.That(lease.IsActive, Is.False);
    }

    [Test]
    public void FailedReplacementPreservesOldOwnerAndDisposalIsIdempotent()
    {
      using var fixture = new Fixture();
      int original = 0, invalid = 0;
      var owner = new object();
      var contextId = NewContext();
      var lease = fixture.Register(fixture.Spec(owner, contextId, 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => original++)));
      var first = fixture.Claim(fixture.HighAction, NewCommand(), owner, () => invalid++);
      var duplicate = fixture.Claim(fixture.LowAction, NewCommand(), owner, () => invalid++);
      var bad = fixture.Spec(owner, contextId, 10, false, false, new[] { first, duplicate });

      Assert.That(lease.TryReplace(bad, out var error), Is.False, "Duplicate role claims must fail before state changes.");
      Assert.That(error, Is.Not.Null.And.Not.Empty);
      Assert.That(lease.IsActive, Is.True);
      fixture.Press();
      Assert.That(original, Is.EqualTo(1));
      Assert.That(invalid, Is.Zero);
      fixture.Release();
      lease.Dispose();
      lease.Dispose();
      Assert.That(lease.IsActive, Is.False);
      fixture.Press();
      Assert.That(original, Is.EqualTo(1), "A disposed registration cannot retain an input subscription.");
      Assert.That(lease.TryReplace(bad, out _), Is.False);
    }

    [Test]
    public async Task PointerTouchAndPhysicalInputUseTheSameValidatedTarget()
    {
      using var fixture = new Fixture();
      var owner = new object();
      var target = new ExampleTarget();
      var context = NewContext();
      var command = NewCommand();
      var origins = new List<InputCommandOrigin>();
      var validations = new List<InputCommandOrigin>();
      var targets = new List<object>();
      InputInvocationResult Validate(ExampleTarget actualTarget, InputCommandOrigin origin)
      {
        targets.Add(actualTarget);
        validations.Add(origin);
        if (!actualTarget.Allowed) return InputInvocationResult.Unavailable;
        origins.Add(origin);
        return InputInvocationResult.Invoked;
      }
      var disabled = fixture.TypedClaim(fixture.HighAction, command, target,
        Validate, new InputCommandState(true, false));
      var lease = fixture.Register(fixture.Spec(owner, context, 10, false, false, disabled));

      var disabledResult = await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Pointer).AsTask();
      Assert.That(disabledResult, Is.EqualTo(InputInvocationResult.Unavailable));
      fixture.Press();
      Assert.That(origins, Is.Empty);
      Assert.That(validations, Is.Empty, "Unavailable UI state must short-circuit the domain handler for all origins.");
      fixture.Release();

      var enabled = fixture.TypedClaim(fixture.HighAction, command, target,
        Validate, new InputCommandState(true, true));
      Assert.That(lease.TryReplace(fixture.Spec(owner, context, 10, false, false, enabled), out var error), Is.True, error);
      fixture.Press();
      fixture.Release();
      Assert.That(await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Pointer).AsTask(),
        Is.EqualTo(InputInvocationResult.Unavailable));
      Assert.That(await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Unavailable));
      Assert.That(origins, Is.Empty, "The same authoritative domain rejection applies to every origin.");
      target.Allowed = true;
      fixture.Press();
      fixture.Release();
      var pointer = await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Pointer).AsTask();
      var touch = await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Touch).AsTask();

      Assert.That(pointer, Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(touch, Is.EqualTo(InputInvocationResult.Invoked));
      CollectionAssert.AreEqual(new[] { InputCommandOrigin.KeyboardOrGamepad, InputCommandOrigin.Pointer,
        InputCommandOrigin.Touch }, origins, "All origins use the same command handler and target state.");
      CollectionAssert.AreEqual(new[] { InputCommandOrigin.KeyboardOrGamepad, InputCommandOrigin.Pointer,
        InputCommandOrigin.Touch, InputCommandOrigin.KeyboardOrGamepad, InputCommandOrigin.Pointer,
        InputCommandOrigin.Touch }, validations);
      Assert.That(targets, Has.Count.EqualTo(6));
      foreach (var actual in targets) Assert.That(actual, Is.SameAs(target));
    }

    [Test]
    public async Task FocusedChildOwningRolePreventsDirectInvocationOfEnclosingViewClaim()
    {
      using var fixture = new Fixture();
      int viewCalls = 0, childCalls = 0;
      var viewCommand = NewCommand();
      var childCommand = NewCommand();
      var viewOwner = new object();
      var view = fixture.Register(fixture.Spec(viewOwner, NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, viewCommand, viewOwner, () => viewCalls++)));
      var childOwner = new object();
      var child = fixture.Register(fixture.Spec(childOwner, NewContext(), 0, false, true,
        fixture.Claim(fixture.LowAction, childCommand, childOwner, () => childCalls++), parent: view));

      Assert.That(await fixture.Router.TryInvokeAsync(view, viewCommand, InputCommandOrigin.Pointer).AsTask(),
        Is.EqualTo(InputInvocationResult.NotOwned), "The focused child owns this role ahead of its enclosing view.");
      Assert.That(viewCalls, Is.Zero);
      Assert.That(await fixture.Router.TryInvokeAsync(child, childCommand, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked), "The focused owner is eligible through the same direct path.");
      Assert.That(childCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task FocusedChildTransitionCancelsInFlightViewInvocation()
    {
      using var fixture = new Fixture();
      var viewOwner = new object();
      var viewCommand = NewCommand();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken invocationLifetime = default;
      int starts = 0;
      var command = new InputCommand(viewCommand, viewOwner, new InputCommandState(true, true),
        (target, origin, cancellation) =>
        {
          starts++;
          invocationLifetime = cancellation;
          return pending.Task;
        });
      var view = fixture.Register(fixture.Spec(viewOwner, NewContext(), 10, false, false,
        new InputContextClaim(fixture.Role, fixture.HighAction, command)));
      var invocation = fixture.Router.TryInvokeAsync(view, viewCommand, InputCommandOrigin.Pointer).AsTask();
      Assert.That(starts, Is.EqualTo(1));
      Assert.That(invocation.IsCompleted, Is.False);
      Assert.That(invocationLifetime.CanBeCanceled, Is.True);

      var childOwner = new object();
      int childCalls = 0;
      var childCommand = NewCommand();
      var child = fixture.Register(fixture.Spec(childOwner, NewContext(), 0, false, true,
        fixture.Claim(fixture.LowAction, childCommand, childOwner, () => childCalls++), parent: view));
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(await invocation, Is.EqualTo(InputInvocationResult.Cancelled),
        "A focus transition fences an in-flight result from the previously eligible view.");
      Assert.That(invocationLifetime.IsCancellationRequested, Is.True,
        "The retired invocation's handler must also receive cancellation.");
      Assert.That(await fixture.Router.TryInvokeAsync(child, childCommand, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(childCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task FocusedSiblingsSharingRoleUseSamePriorityForDirectAndPhysicalInput()
    {
      using var fixture = new Fixture();
      int lowerCalls = 0, upperCalls = 0;
      var view = fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false));
      var lowerId = NewCommand();
      var lower = fixture.Register(fixture.Spec(new object(), NewContext(), 1, false, true,
        fixture.Claim(fixture.LowAction, lowerId, new object(), () => lowerCalls++), parent: view));
      var upperId = NewCommand();
      var upper = fixture.Register(fixture.Spec(new object(), NewContext(), 10, false, true,
        fixture.Claim(fixture.HighAction, upperId, new object(), () => upperCalls++), parent: view));
      fixture.Press();
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1));
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(lowerCalls, Is.Zero);
      Assert.That(upperCalls, Is.EqualTo(1), "Physical arbitration must select the higher-priority sibling.");
      fixture.Release();
      Assert.That(await fixture.Router.TryInvokeAsync(lower, lowerId, InputCommandOrigin.Pointer).AsTask(),
        Is.EqualTo(InputInvocationResult.NotOwned), "Direct invocation must use the same sibling winner.");
      Assert.That(await fixture.Router.TryInvokeAsync(upper, upperId, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(lowerCalls, Is.Zero);
      Assert.That(upperCalls, Is.EqualTo(2));
    }

    [Test]
    public void CoordinatorDisposalFromWorkerFailsFastBeforeTouchingUnityResources()
    {
      var dispatcher = new ManualOwnerDispatcher(available: true);
      using var fixture = new Fixture(dispatcher: dispatcher);
      var error = Task.Run(() =>
      {
        try { fixture.Router.Dispose(); return (Exception)null; }
        catch (Exception exception) { return exception; }
      }).GetAwaiter().GetResult();
      Assert.That(error, Is.TypeOf<InvalidOperationException>(),
        "Coordinator teardown must remain on its owner thread even when no lease is registered.");
    }

    [Test]
    public async Task ReplacementCancelsOutstandingInvocationAndSuppressesItsStaleCompletion()
    {
      using var fixture = new Fixture();
      var owner = new object();
      var context = NewContext();
      var oldCommand = NewCommand();
      var nextCommand = NewCommand();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken invocationLifetime = default;
      int oldStarts = 0, nextCalls = 0;
      object observedOldTarget = null;
      var oldBinding = new InputCommand(oldCommand, owner, new InputCommandState(true, true),
        (target, origin, cancellation) =>
        {
          observedOldTarget = target;
          oldStarts++;
          invocationLifetime = cancellation;
          return pending.Task;
        });
      var oldClaim = new InputContextClaim(fixture.Role, fixture.HighAction, oldBinding);
      var lease = fixture.Register(fixture.Spec(owner, context, 10, false, false, oldClaim));

      var oldInvocation = fixture.Router.TryInvokeAsync(lease, oldCommand, InputCommandOrigin.Pointer).AsTask();
      Assert.That(oldStarts, Is.EqualTo(1));
      Assert.That(observedOldTarget, Is.SameAs(owner), "The registered target reaches the handler.");
      Assert.That(oldInvocation.IsCompleted, Is.False);
      Assert.That(invocationLifetime.CanBeCanceled, Is.True);
      var next = fixture.Claim(fixture.HighAction, nextCommand, owner, () => nextCalls++);
      Assert.That(lease.TryReplace(fixture.Spec(owner, context, 10, false, false, next), out var error), Is.True, error);
      Assert.That(invocationLifetime.IsCancellationRequested, Is.True, "Replacement retires the old invocation owner.");

      // The handler deliberately returns Invoked after cancellation to test the
      // coordinator's result/publication fence, not to claim it can undo arbitrary
      // side effects inside an uncooperative domain handler.
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(await oldInvocation, Is.EqualTo(InputInvocationResult.Cancelled));
      Assert.That(await fixture.Router.TryInvokeAsync(lease, nextCommand, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(nextCalls, Is.EqualTo(1));
    }

    [TestCase(false, TestName = "OwnerTokenCancellationRetiresOutstandingInvocation")]
    [TestCase(true, TestName = "LeaseDisposalRetiresOutstandingInvocation")]
    public async Task OwnerRetirementCancelsOutstandingInvocation(bool disposeLease)
    {
      using var fixture = new Fixture();
      using var lifetime = new CancellationTokenSource();
      var owner = new object();
      var context = NewContext();
      var command = NewCommand();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken invocationLifetime = default;
      var binding = new InputCommand(command, owner, new InputCommandState(true, true),
        (target, origin, cancellation) => { invocationLifetime = cancellation; return pending.Task; });
      var claim = new InputContextClaim(fixture.Role, fixture.HighAction, binding);
      var lease = fixture.Register(fixture.Spec(owner, context, 10, false, false, claim, lifetime: lifetime.Token));
      var invocation = fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Touch).AsTask();
      Assert.That(invocation.IsCompleted, Is.False);
      Assert.That(invocationLifetime.CanBeCanceled, Is.True);

      if (disposeLease) lease.Dispose();
      else lifetime.Cancel();

      Assert.That(invocationLifetime.IsCancellationRequested, Is.True);
      Assert.That(lease.IsActive, Is.False);
      pending.TrySetResult(InputInvocationResult.Invoked);
      Assert.That(await invocation, Is.EqualTo(InputInvocationResult.Cancelled));
      Assert.That(await fixture.Router.TryInvokeAsync(lease, command, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.NotOwned));
    }

    [Test]
    public async Task PhysicalAsyncFailureIsObservedOnceWithItsOwnerAndCommand()
    {
      using var fixture = new Fixture();
      var owner = new object();
      var context = NewContext();
      var command = NewCommand();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      var faults = new List<InputInvocationFault>();
      int starts = 0;
      using var observed = fixture.Router.InvocationFaults.Subscribe(faults.Add);
      var binding = new InputCommand(command, owner, new InputCommandState(true, true),
        (target, origin, cancellation) => { starts++; return pending.Task; });
      fixture.Register(fixture.Spec(owner, context, 10, false, false,
        new InputContextClaim(fixture.Role, fixture.HighAction, binding)));

      fixture.Press();
      Assert.That(starts, Is.EqualTo(1), "A real physical callback owns the asynchronous invocation.");
      var expected = new InvalidOperationException("deliberate domain failure");
      pending.TrySetException(expected);
      await Task.Yield();

      Assert.That(faults, Has.Count.EqualTo(1), "The callback-owned task must be observed exactly once.");
      Assert.That(faults[0].Context, Is.EqualTo(context));
      Assert.That(faults[0].Command, Is.EqualTo(command));
      Assert.That(faults[0].Origin, Is.EqualTo(InputCommandOrigin.KeyboardOrGamepad));
      Assert.That(faults[0].Exception, Is.SameAs(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisablingWinnerDuringPressRetainsFenceUntilPhysicalNeutral(bool highActionFirst)
    {
      using var fixture = new Fixture(highActionFirst);
      int high = 0, low = 0, cancelled = 0;
      fixture.HighRuntime.canceled += _ => cancelled++;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => low++)));
      fixture.Register(fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () =>
        {
          high++;
          fixture.HighRuntime.Disable();
        })));

      fixture.Press();
      TestContext.WriteLine("Observed action callback order: " + string.Join(", ", fixture.CallbackOrder));
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The real winning runtime action must perform.");
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1), "The competing runtime action must also perform.");
      Assert.That(high, Is.EqualTo(1));
      Assert.That(cancelled, Is.EqualTo(1), "Disabling the pressed action must produce an action cancellation.");
      Assert.That(low, Is.Zero, "A disable cancellation must not expose a lower owner during the same press.");
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.EqualTo(1), "The held control remains monitored.");
      fixture.Press();
      Assert.That(low, Is.Zero, "Requeued held state is not a fresh press.");
      fixture.Release();
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero, "Physical neutral retires the monitor.");
      fixture.Press();
      Assert.That(low, Is.EqualTo(1), "A fresh press may reach the remaining enabled owner.");
      Assert.That(high, Is.EqualTo(1));
    }

    [TestCase(false, TestName = "DisablingHostWhileHeldRetiresOwner")]
    [TestCase(true, TestName = "DestroyingHostWhileHeldRetiresOwner")]
    public void RetiringUnityHostWhileHeldCancelsItsOwner(bool destroyHost)
    {
      using var fixture = new Fixture();
      GameObject host = new GameObject("Context owner lifetime");
      try
      {
        var lifetime = host.AddComponent<ContextOwnerLifetimeProbe>();
        var lifetimeToken = lifetime.Token;
        int high = 0, low = 0;
        fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
          fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => low++)));
        var lease = fixture.Register(fixture.Spec(host, NewContext(), 10, false, false,
          fixture.Claim(fixture.HighAction, NewCommand(), host, () => high++), lifetime: lifetimeToken));
        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
        Assert.That(fixture.LowActionPerformed, Is.EqualTo(1));
        Assert.That(high, Is.EqualTo(1));
        Assert.That(low, Is.Zero);
        if (destroyHost) Object.DestroyImmediate(host);
        else host.SetActive(false);

        Assert.That(lifetimeToken.IsCancellationRequested, Is.True, "The Unity host must actually end its lifetime.");
        Assert.That(lease.IsActive, Is.False, "The actual Unity host ended its registered lifetime.");
        fixture.Press();
        Assert.That(low, Is.Zero, "A held gesture cannot fall through after owner retirement.");
        fixture.Release();
        Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);
        fixture.Press();
        Assert.That(low, Is.EqualTo(1), "The uncovered owner receives a fresh gesture after neutral.");
        Assert.That(high, Is.EqualTo(1));
      }
      finally { if (host != null) Object.DestroyImmediate(host); }
    }

    [Test]
    public void RemovingHeldDeviceCancelsGestureAndReconnectRearmsAfterNeutral()
    {
      using var fixture = new Fixture();
      int high = 0, low = 0, cancelled = 0;
      fixture.HighRuntime.canceled += _ => cancelled++;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => low++)));
      fixture.Register(fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => high++)));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1));
      Assert.That(high, Is.EqualTo(1));
      Assert.That(low, Is.Zero);
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.EqualTo(1));

      InputSystem.RemoveDevice(fixture.TestKeyboard);
      Assert.That(cancelled, Is.GreaterThan(0), "Device removal cancels the held runtime action.");
      Assert.That(high, Is.EqualTo(1));
      Assert.That(low, Is.Zero, "Device loss cannot invoke another owner.");
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero,
        "The Input System has removed this device's state monitors.");

      InputSystem.AddDevice(fixture.TestKeyboard);
      // Input System removes disconnected devices from an asset's explicit list.
      fixture.RestoreTestDeviceRestriction();
      fixture.Release();
      int beforePerformed = fixture.HighActionPerformed;
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(beforePerformed + 1),
        "The real runtime action must receive the reconnected device's fresh press.");
      Assert.That(high, Is.EqualTo(2), "Neutral followed by a fresh press must rearm the owner.");
      Assert.That(low, Is.Zero);
      fixture.Release();
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);
    }

    [Test]
    public void DisposingCoordinatorRemovesHeldControlStateMonitor()
    {
      using var fixture = new Fixture();
      int calls = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => calls++)));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(calls, Is.EqualTo(1));
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.EqualTo(1));
      fixture.Router.Dispose();
      fixture.Router.Dispose();
      Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero,
        "Disposal must remove the actual Unity state monitor, not merely stop invoking commands.");
      fixture.Release();
      fixture.Press();
      Assert.That(calls, Is.EqualTo(1));
    }

    // The Input System exposes monitor registration but no public enumeration; inspect
    // its installed 1.18 registry to verify actual resource removal, not a mirrored counter.
    private static int CountOwnedStateMonitors(ContextualInputCoordinator coordinator)
    {
      const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
      var managerField = typeof(InputSystem).GetField("s_Manager", flags);
      Assert.That(managerField, Is.Not.Null, "Update the registry probe for this Input System version.");
      var manager = managerField.GetValue(null);
      var monitorsField = manager.GetType().GetField("m_StateChangeMonitors", flags);
      Assert.That(monitorsField, Is.Not.Null, "Update the registry probe for this Input System version.");
      var devices = (Array)monitorsField.GetValue(manager);
      if (devices == null) return 0;
      int count = 0;
      foreach (var device in devices)
      {
        var listenerField = device.GetType().GetField("listeners", flags);
        Assert.That(listenerField, Is.Not.Null);
        var listeners = (Array)listenerField.GetValue(device);
        if (listeners == null) continue;
        foreach (var listener in listeners)
        {
          var monitorField = listener.GetType().GetField("monitor", flags);
          Assert.That(monitorField, Is.Not.Null);
          if (ReferenceEquals(monitorField.GetValue(listener), coordinator)) count++;
        }
      }
      return count;
    }

    [Test]
    public void OffThreadOwnerCancellationWithoutSyncContextRetiresOnVerifiedOwnerDispatcher()
    {
      var previousContext = SynchronizationContext.Current;
      SynchronizationContext.SetSynchronizationContext(null);
      try
      {
        var dispatcher = new ManualOwnerDispatcher(available: true);
        using var fixture = new Fixture(dispatcher: dispatcher);
        using var lifetime = new CancellationTokenSource();
        var faults = new List<InputInvocationFault>();
        using var faultObserver = fixture.Router.InvocationFaults.Subscribe(faults.Add);
        var pending = new UniTaskCompletionSource<InputInvocationResult>();
        CancellationTokenRegistration tokenObserver = default;
        int starts = 0, cancellations = 0;
        var owner = new object();
        var command = new InputCommand(NewCommand(), owner, new InputCommandState(true, true),
          (actual, origin, token) =>
          {
            starts++;
            tokenObserver = token.Register(() => Interlocked.Increment(ref cancellations));
            return pending.Task;
          });
        var claim = new InputContextClaim(fixture.Role, fixture.HighAction, command);
        var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
          claim, lifetime: lifetime.Token));
        Assert.That(CountOwnedPerformedCallbacks(fixture.HighRuntime, fixture.Router), Is.EqualTo(1));

        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The execution action really performed.");
        Assert.That(starts, Is.EqualTo(1));
        fixture.Release();
        Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);

        // Join observes worker exceptions; TryPost is nonblocking and never invokes
        // Unity code on the worker. No waiting for a frame or polling a condition.
        Task.Run(() => lifetime.Cancel()).GetAwaiter().GetResult();
        Assert.That(lease.IsActive, Is.False, "The cancellation request immediately revokes eligibility.");
        Assert.That(dispatcher.PostCount, Is.EqualTo(1));
        Assert.That(dispatcher.PendingCount, Is.EqualTo(1));
        Assert.That(cancellations, Is.Zero, "Native cleanup is deferred to its owning thread.");

        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(2));
        Assert.That(starts, Is.EqualTo(1), "An ineligible owner cannot start another command before cleanup.");
        fixture.Release();
        dispatcher.Drain();
        Assert.That(dispatcher.ExecutedCount, Is.EqualTo(1));
        Assert.That(cancellations, Is.EqualTo(1), "The in-flight handler's lifetime is cancelled once.");
        Assert.That(CountOwnedPerformedCallbacks(fixture.HighRuntime, fixture.Router), Is.Zero);
        Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);

        // A late domain fault must still be observed even though this generation was
        // retired; it cannot silently become an unmanaged task exception.
        var lateFailure = new InvalidOperationException("deliberate late handler failure");
        Assert.That(pending.TrySetException(lateFailure), Is.True);
        Assert.That(faults, Has.Count.EqualTo(1));
        Assert.That(faults[0].Exception, Is.SameAs(lateFailure));
        lease.Dispose();
        dispatcher.Drain();
        Assert.That(dispatcher.ExecutedCount, Is.EqualTo(1));
        Assert.That(cancellations, Is.EqualTo(1));
        tokenObserver.Dispose();
      }
      finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    [Test]
    public void UnverifiedDispatcherRejectsCancellableLifetimeBeforeSubscribing()
    {
      var previousContext = SynchronizationContext.Current;
      SynchronizationContext.SetSynchronizationContext(null);
      try
      {
        var dispatcher = new ManualOwnerDispatcher(available: false);
        using var fixture = new Fixture(dispatcher: dispatcher);
        using var lifetime = new CancellationTokenSource();
        int calls = 0;
        var spec = fixture.Spec(new object(), NewContext(), 10, false, false,
          fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => calls++),
          lifetime: lifetime.Token);

        var error = Assert.Throws<InvalidOperationException>(() => fixture.Register(spec));
        Assert.That(error.Message, Does.Contain("dispatcher").IgnoreCase);
        Assert.That(CountOwnedPerformedCallbacks(fixture.HighRuntime, fixture.Router), Is.Zero,
          "A rejected owner must not leave a native action subscription.");
        Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);
        fixture.Press();
        Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The native action still receives the press.");
        Assert.That(calls, Is.Zero);
        Assert.That(dispatcher.PostCount, Is.Zero);
      }
      finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    [TestCase(false, TestName = "DisposeBeforeWorkerCancellationIsIdempotent")]
    [TestCase(true, TestName = "WorkerCancellationBeforeDisposeIsIdempotent")]
    public void WorkerCancellationAndOwnerDisposeInBothOrdersRetireExactlyOnce(bool cancelFirst)
    {
      var previousContext = SynchronizationContext.Current;
      SynchronizationContext.SetSynchronizationContext(null);
      try
      {
        var dispatcher = new ManualOwnerDispatcher(available: true);
        using var fixture = new Fixture(dispatcher: dispatcher);
        using var lifetime = new CancellationTokenSource();
        var pending = new UniTaskCompletionSource<InputInvocationResult>();
        CancellationTokenRegistration tokenObserver = default;
        int calls = 0, cancellationNotifications = 0;
        var owner = new object();
        var binding = new InputCommand(NewCommand(), owner, new InputCommandState(true, true),
          (target, origin, token) =>
          {
            calls++;
            tokenObserver = token.Register(() => Interlocked.Increment(ref cancellationNotifications));
            return pending.Task;
          });
        var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
          new InputContextClaim(fixture.Role, fixture.HighAction, binding), lifetime: lifetime.Token));
        fixture.Press();
        fixture.Release();
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(CountOwnedPerformedCallbacks(fixture.HighRuntime, fixture.Router), Is.EqualTo(1));

        if (cancelFirst)
        {
          Task.Run(() => lifetime.Cancel()).GetAwaiter().GetResult();
          Assert.That(lease.IsActive, Is.False);
          Assert.That(dispatcher.PostCount, Is.EqualTo(1));
          lease.Dispose();
        }
        else
        {
          lease.Dispose();
          Task.Run(() => lifetime.Cancel()).GetAwaiter().GetResult();
          Assert.That(dispatcher.PostCount, Is.Zero, "Disposed lifetime registration cannot enqueue cleanup.");
        }

        dispatcher.Drain();
        lease.Dispose();
        Assert.That(lease.IsActive, Is.False);
        Assert.That(cancellationNotifications, Is.EqualTo(1));
        Assert.That(CountOwnedPerformedCallbacks(fixture.HighRuntime, fixture.Router), Is.Zero);
        Assert.That(CountOwnedStateMonitors(fixture.Router), Is.Zero);
        pending.TrySetResult(InputInvocationResult.Invoked);
        fixture.Press();
        Assert.That(calls, Is.EqualTo(1), "No command is revived by late completion or repeated disposal.");
        tokenObserver.Dispose();
      }
      finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private sealed class ManualOwnerDispatcher : IInputOwnerDispatcher
    {
      private readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;
      private readonly System.Collections.Concurrent.ConcurrentQueue<Action> pending = new();
      private int posts;
      public ManualOwnerDispatcher(bool available) => IsAvailable = available;
      public bool IsAvailable { get; }
      public bool IsOwnerThread => Thread.CurrentThread.ManagedThreadId == ownerThread;
      public int PostCount => Volatile.Read(ref posts);
      public int PendingCount => pending.Count;
      public int ExecutedCount { get; private set; }
      public bool TryPost(Action action)
      {
        if (!IsAvailable) return false;
        pending.Enqueue(action ?? throw new ArgumentNullException(nameof(action)));
        Interlocked.Increment(ref posts);
        return true;
      }
      public void Drain()
      {
        Assert.That(IsOwnerThread, Is.True, "Never mutate Unity Input System state from the worker.");
        while (pending.TryDequeue(out var action))
        {
          action(); // Propagate callback exceptions into the test; do not swallow them.
          ExecutedCount++;
        }
      }
    }

    // Input System 1.18 exposes no public action callback enumerator. The following
    // native registry probe observes the actual subscription rather than a mirrored
    // coordinator counter, and fails explicitly if the installed shape changes.
    private static int CountOwnedPerformedCallbacks(InputAction action, ContextualInputCoordinator coordinator)
    {
      const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
      var callbacksField = typeof(InputAction).GetField("m_OnPerformed", flags);
      Assert.That(callbacksField, Is.Not.Null, "Update callback probe for the installed Input System.");
      var callbacks = callbacksField.GetValue(action);
      var lengthProperty = callbacks.GetType().GetProperty("length", flags);
      var indexProperty = callbacks.GetType().GetProperty("Item", flags);
      Assert.That(lengthProperty, Is.Not.Null);
      Assert.That(indexProperty, Is.Not.Null);
      int count = 0;
      for (int i = 0; i < (int)lengthProperty.GetValue(callbacks); i++)
      {
        var callback = (Delegate)indexProperty.GetValue(callbacks, new object[] { i });
        if (ReferenceEquals(callback?.Target, coordinator)) count++;
      }
      return count;
    }

    [Test]
    public void DefaultPressInvokesOnceAndOnlyFreshPhysicalPressRearms()
    {
      using var fixture = new Fixture();
      int calls = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), new object(), () => calls++)));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The real execution action performed.");
      Assert.That(calls, Is.EqualTo(1));
      fixture.Press();
      Assert.That(calls, Is.EqualTo(1), "Held state is not a second press.");
      fixture.Release();
      Assert.That(calls, Is.EqualTo(1), "The default press policy does not commit on release.");
      fixture.Press();
      Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public void ReleaseCommitInvokesOnlyOnRealPhysicalRelease()
    {
      using var fixture = new Fixture();
      using var assets = new ActivationAssets();
      var release = assets.ReleaseCommit();
      var gesture = new InputGestureId(Guid.NewGuid());
      var role = new InputRoleId(Guid.NewGuid());
      var target = new object();
      int commits = 0, nativeCancels = 0;
      fixture.HighRuntime.canceled += _ => nativeCancels++;
      var command = GestureCommand(target, () => commits++);
      var claim = new InputContextClaim(role, fixture.HighAction, command, gesture, release);
      fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claim));

      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The execution action really performed.");
      Assert.That(commits, Is.Zero, "A release-commit command cannot run on press.");
      fixture.Release();
      Assert.That(nativeCancels, Is.EqualTo(1), "The native action saw a physical release.");
      Assert.That(commits, Is.EqualTo(1));
      fixture.Release();
      Assert.That(commits, Is.EqualTo(1));
    }

    [Test]
    public void TransientModalDuringHeldReleaseCancelsOldGestureAndFreshPressRearms()
    {
      using var fixture = new Fixture();
      using var assets = new ActivationAssets();
      var owner = new object();
      int commits = 0;
      var claim = new InputContextClaim(fixture.Role, fixture.HighAction,
        GestureCommand(owner, () => commits++), new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit());
      fixture.Register(fixture.Spec(owner, NewContext(), 0, false, false, claim));

      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action observed the held press.");
      Assert.That(commits, Is.Zero);
      var modal = fixture.Register(fixture.Spec(new object(), NewContext(), 10, true, false));
      modal.Dispose();
      fixture.Release();
      Assert.That(commits, Is.Zero, "A modal ownership transition retires the pre-existing held gesture.");

      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(2), "A new physical press reaches the runtime action.");
      fixture.Release();
      Assert.That(commits, Is.EqualTo(1), "A fresh gesture is eligible after neutral.");
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PropagatedPressDoesNotInvokeLowerReleaseCommandUntilPhysicalRelease(
      bool highActionFirst, bool highRegistrationFirst)
    {
      using var fixture = new Fixture(highActionFirst);
      using var assets = new ActivationAssets();
      var calls = new List<string>();
      var lowerOwner = new object();
      var lowerClaim = new InputContextClaim(fixture.Role, fixture.LowAction,
            GestureCommand(lowerOwner, () => calls.Add("lower release")),
        new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit());
      var lower = fixture.Spec(lowerOwner, NewContext(), 0, false, false, lowerClaim);
      var upperOwner = new object();
      var upper = fixture.Spec(upperOwner, NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), upperOwner, () => calls.Add("upper press"),
          new InputCommandState(true, true), InputPropagation.ContinueAfterInvocation));
      if (highRegistrationFirst) { fixture.Register(upper); fixture.Register(lower); }
      else { fixture.Register(lower); fixture.Register(upper); }

      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1), "Both real actions observed the same press.");
      CollectionAssert.AreEqual(new[] { "upper press" }, calls,
        "Propagation preserves the lower command's release activation policy.");
      fixture.Release();
      CollectionAssert.AreEqual(new[] { "upper press", "lower release" }, calls);
    }

    [TestCase(0, TestName = "ReleaseCommitDoesNotCommitOnActionDisable")]
    [TestCase(1, TestName = "ReleaseCommitDoesNotCommitOnOwnerDisposal")]
    [TestCase(2, TestName = "ReleaseCommitDoesNotCommitOnDeviceLoss")]
    public void ReleaseCommitCancellationCannotBeMistakenForRelease(int cause)
    {
      using var fixture = new Fixture();
      using var assets = new ActivationAssets();
      var target = new object();
      int commits = 0, nativeCancels = 0;
      fixture.HighRuntime.canceled += _ => nativeCancels++;
      var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), fixture.HighAction,
        GestureCommand(target, () => commits++), new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit());
      var lease = fixture.Register(fixture.Spec(target, NewContext(), 10, false, false, claim));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(commits, Is.Zero);

      if (cause == 0) fixture.HighRuntime.Disable();
      else if (cause == 1) lease.Dispose();
      else InputSystem.RemoveDevice(fixture.TestKeyboard);

      if (cause != 1) Assert.That(nativeCancels, Is.GreaterThan(0), "The real action cancellation must be observed.");
      Assert.That(commits, Is.Zero, "Cancellation is never a successful release.");
      if (fixture.TestKeyboard.added) fixture.Release();
      Assert.That(commits, Is.Zero, "A stale release after cancellation cannot commit.");
    }

    [Test]
    public void SharedTapHoldRunsTapOnlyForShortPhysicalRelease()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      var tapGuid = Guid.NewGuid();
      var holdGuid = Guid.NewGuid();
      var policy = assets.TapHold(tapGuid, holdGuid, 0.2f, 0.5f);
      var calls = new List<string>();
      var target = new object();
      fixture.Register(TapHoldSpec(fixture, policy, tapGuid, holdGuid, target, calls));
      double pressTime = double.NaN, releaseTime = double.NaN;
      fixture.HighRuntime.performed += context => pressTime = context.time;
      fixture.HighRuntime.canceled += context => releaseTime = context.time;

      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(pressTime, Is.EqualTo(scheduler.Now).Within(0.0001), "The native input event and fake timer share a timeline.");
      Assert.That(calls, Is.Empty, "A tap is determined by release, not the initial press.");
      scheduler.AdvanceBy(0.1);
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(releaseTime, Is.EqualTo(scheduler.Now).Within(0.0001));
      CollectionAssert.AreEqual(new[] { "tap" }, calls);
      scheduler.AdvanceBy(1.0);
      CollectionAssert.AreEqual(new[] { "tap" }, calls, "The retired hold timer cannot fire later.");
      Assert.That(scheduler.PendingCount, Is.Zero);
    }

    [Test]
    public void CompletedHoldSuppressesCompetingTapOnPhysicalRelease()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      var tapGuid = Guid.NewGuid();
      var holdGuid = Guid.NewGuid();
      var policy = assets.TapHold(tapGuid, holdGuid, 0.2f, 0.5f);
      var calls = new List<string>();
      var target = new object();
      fixture.Register(TapHoldSpec(fixture, policy, tapGuid, holdGuid, target, calls));

      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(calls, Is.Empty);
      scheduler.AdvanceBy(0.51);
      CollectionAssert.AreEqual(new[] { "hold" }, calls, "The authored hold deadline invokes once.");
      fixture.ReleaseAt(scheduler.Now);
      CollectionAssert.AreEqual(new[] { "hold" }, calls, "A completed hold suppresses its tap.");
      scheduler.AdvanceBy(1.0);
      CollectionAssert.AreEqual(new[] { "hold" }, calls);
      Assert.That(scheduler.PendingCount, Is.Zero);
    }

    [TestCase(0, TestName = "TapHoldCancelsOnActionDisable")]
    [TestCase(1, TestName = "TapHoldCancelsOnOwnerDisposal")]
    [TestCase(2, TestName = "TapHoldCancelsOnDeviceLoss")]
    public void SharedTapHoldCancellationRetiresTimerWithoutInvocation(int cause)
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      var tapGuid = Guid.NewGuid();
      var holdGuid = Guid.NewGuid();
      var policy = assets.TapHold(tapGuid, holdGuid, 0.2f, 0.5f);
      var calls = new List<string>();
      var target = new object();
      int nativeCancels = 0;
      fixture.HighRuntime.canceled += _ => nativeCancels++;
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tapGuid, holdGuid, target, calls));
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(calls, Is.Empty);
      Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The hold owns an event-driven timeout.");

      if (cause == 0) fixture.HighRuntime.Disable();
      else if (cause == 1) lease.Dispose();
      else InputSystem.RemoveDevice(fixture.TestKeyboard);

      if (cause != 1) Assert.That(nativeCancels, Is.GreaterThan(0));
      Assert.That(scheduler.PendingCount, Is.Zero, "The cancelled owner cannot retain a scheduled timeout.");
      scheduler.AdvanceBy(1.0);
      if (fixture.TestKeyboard.added) fixture.ReleaseAt(scheduler.Now);
      Assert.That(calls, Is.Empty, "Neither hold completion nor stale release may invoke.");
    }

    [Test]
    public void DisablingHeldDeviceCancelsHoldTimerInsteadOfCompletingHold()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The real action must observe the press.");
      Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The authored hold must have a pending timer.");
      InputSystem.DisableDevice(fixture.TestKeyboard);
      Assert.That(fixture.TestKeyboard.enabled, Is.False);
      scheduler.AdvanceBy(1);
      Assert.That(calls, Is.Empty, "Device loss/disable is cancellation, never a successful hold.");
      Assert.That(scheduler.PendingCount, Is.Zero, "The scoped timer must be retired.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReleaseCommitPropagationRunsBothOwnersOnlyOnPhysicalRelease(bool highActionFirst)
    {
      using var fixture = new Fixture(highActionFirst);
      using var assets = new ActivationAssets();
      var calls = new List<string>();
      var lowerOwner = new object();
      var lower = new InputContextClaim(fixture.Role, fixture.LowAction,
        GestureCommand(lowerOwner, () => calls.Add("lower")), new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit());
      fixture.Register(fixture.Spec(lowerOwner, NewContext(), 0, false, false, lower));
      var upperOwner = new object();
      var upper = new InputContextClaim(fixture.Role, fixture.HighAction,
        GestureCommand(upperOwner, () => calls.Add("upper")), new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit(),
        InputPropagation.ContinueAfterInvocation);
      fixture.Register(fixture.Spec(upperOwner, NewContext(), 10, false, false, upper));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(fixture.LowActionPerformed, Is.EqualTo(1));
      Assert.That(calls, Is.Empty);
      fixture.Release();
      CollectionAssert.AreEqual(new[] { "upper", "lower" }, calls,
        "Explicit propagation must honor both activation phases and owner order.");
    }

    [Test]
    public void ReleaseCommitPropagationDoesNotInvokeAPressClaimAfterRelease()
    {
      using var fixture = new Fixture();
      using var assets = new ActivationAssets();
      var calls = new List<string>();
      var lowerOwner = new object();
      var lower = new InputContextClaim(fixture.Role, fixture.LowAction,
        GestureCommand(lowerOwner, () => calls.Add("lower")), new InputGestureId(Guid.NewGuid()), assets.Press());
      fixture.Register(fixture.Spec(lowerOwner, NewContext(), 0, false, false, lower));
      var upperOwner = new object();
      var upper = new InputContextClaim(fixture.Role, fixture.HighAction,
        GestureCommand(upperOwner, () => calls.Add("upper")), new InputGestureId(Guid.NewGuid()), assets.ReleaseCommit(),
        InputPropagation.ContinueAfterInvocation);
      fixture.Register(fixture.Spec(upperOwner, NewContext(), 10, false, false, upper));

      fixture.Press();
      Assert.That(calls, Is.Empty, "The upper release claim reserves the gesture at press time.");
      fixture.Release();
      CollectionAssert.AreEqual(new[] { "upper" }, calls,
        "A physical release cannot supply the press phase to a lower claim.");
    }


    [Test]
    public void HoldStateInitiallyIdleThenPublishesPressedDeadline()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var role = new InputRoleId(hold);
      ResolvedInputCommand Snapshot() => set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(role));
      var before = Snapshot().ActivationState;
      var changed = new List<InputActivationPhase>();
      using var observed = set.Changed.Subscribe(commands =>
      {
        foreach (var command in commands)
          if (command.Role.HasValue && command.Role.Value.Equals(role)) changed.Add(command.ActivationState.Phase);
      });

      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The runtime action must observe the gesture.");
      Assert.That(scheduler.PendingCount, Is.GreaterThan(0), "The hold must have a pending deadline.");
      var pressed = Snapshot().ActivationState;
      Assert.That(before.Phase, Is.EqualTo(InputActivationPhase.Idle));
      Assert.That(pressed.Phase, Is.EqualTo(InputActivationPhase.Pressed));
      Assert.That(pressed.StartedAt, Is.EqualTo(scheduler.Now).Within(0.0001));
      Assert.That(pressed.Deadline - pressed.StartedAt, Is.EqualTo(0.5).Within(0.0001));
      Assert.That(pressed.Progress, Is.EqualTo(0f));
      Assert.That(changed, Does.Contain(InputActivationPhase.Pressed));
    }

    [Test]
    public void HoldStateObserverCanRetireOwnerBeforeDeadlineIsArmed()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      bool retired = false;
      using var subscription = set.Changed.Subscribe(commands =>
      {
        if (retired || !commands.Any(command => command.Role.HasValue &&
            command.Role.Value.Equals(new InputRoleId(hold)) && command.ActivationState.Phase == InputActivationPhase.Pressed)) return;
        retired = true;
        lease.Dispose();
      });
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(retired, Is.True, "An actual pressed-state observer retired the owning context.");
      Assert.That(scheduler.PendingCount, Is.Zero, "No hold timer may be armed after reentrant retirement.");
      scheduler.AdvanceBy(1);
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(calls, Is.Empty);
    }
    [Test]
    public void ReplacingPressedContextDoesNotTransferActivationStateOrTimeout()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var target = new object();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, target, calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(new InputRoleId(hold))).ActivationState.Phase,
        Is.EqualTo(InputActivationPhase.Pressed));
      var gesture = new InputGestureId(Guid.NewGuid());
      var replacement = fixture.Spec(target, lease.Context, 10, false, false, new[]
      {
        new InputContextClaim(new InputRoleId(tap), fixture.HighAction, GestureCommand(target, () => calls.Add("new-tap")), gesture, policy),
        new InputContextClaim(new InputRoleId(hold), fixture.HighAction, GestureCommand(target, () => calls.Add("new-hold")), gesture, policy)
      });
      Assert.That(lease.TryReplace(replacement, out var error), Is.True, error);
      Assert.That(set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(new InputRoleId(hold))).ActivationState.Phase,
        Is.EqualTo(InputActivationPhase.Idle), "A replacement generation starts with fresh activation state.");
      Assert.That(scheduler.PendingCount, Is.Zero);
      scheduler.AdvanceBy(1);
      fixture.ReleaseAt(scheduler.Now);
      Assert.That(calls, Is.Empty, "The retired held gesture cannot invoke the replacement.");
    }
    [Test]
    public void CompletedHoldPublishesProgressAndSuppressesTapOnRelease()
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var role = new InputRoleId(hold);
      var changed = new List<InputActivationPhase>();
      using var observed = set.Changed.Subscribe(commands =>
      {
        foreach (var command in commands)
          if (command.Role.HasValue && command.Role.Value.Equals(role)) changed.Add(command.ActivationState.Phase);
      });
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      scheduler.AdvanceBy(0.51);
      CollectionAssert.AreEqual(new[] { "hold" }, calls, "The authored hold must actually complete.");
      var completed = set.Current.Single(value => value.Role.HasValue && value.Role.Value.Equals(role)).ActivationState;
      fixture.ReleaseAt(scheduler.Now);
      CollectionAssert.AreEqual(new[] { "hold" }, calls, "A completed hold suppresses its tap.");
      Assert.That(completed.Phase, Is.EqualTo(InputActivationPhase.Completed));
      Assert.That(completed.Progress, Is.EqualTo(1f));
      Assert.That(completed.Cancellation, Is.Null);
      Assert.That(changed, Does.Contain(InputActivationPhase.Completed));
    }

    [TestCase(false, InputActivationCancellationReason.ActionDisabled)]
    [TestCase(true, InputActivationCancellationReason.DeviceLost)]
    public void CancelledHoldPublishesReasonAndCannotCommit(bool removeDevice,
      InputActivationCancellationReason expectedReason)
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      scheduler.SynchronizeAfterSetup();
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var tap = Guid.NewGuid();
      var hold = Guid.NewGuid();
      var calls = new List<string>();
      var policy = assets.TapHold(tap, hold, 0.2f, 0.5f);
      var lease = fixture.Register(TapHoldSpec(fixture, policy, tap, hold, new object(), calls));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var role = new InputRoleId(hold);
      var changed = new List<ResolvedActivationState>();
      using var observed = set.Changed.Subscribe(commands =>
      {
        foreach (var command in commands)
          if (command.Role.HasValue && command.Role.Value.Equals(role)) changed.Add(command.ActivationState);
      });
      fixture.PressAt(scheduler.Now);
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      Assert.That(scheduler.PendingCount, Is.GreaterThan(0));
      int removed = 0, nativeCancelled = 0;
      Action<InputDevice, InputDeviceChange> deviceChanged = (device, change) =>
      {
        if (ReferenceEquals(device, fixture.TestKeyboard) &&
            (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)) removed++;
      };
      void OnCancelled(InputAction.CallbackContext _) => nativeCancelled++;
      InputSystem.onDeviceChange += deviceChanged;
      fixture.HighRuntime.canceled += OnCancelled;
      try
      {
        if (removeDevice) InputSystem.RemoveDevice(fixture.TestKeyboard);
        else fixture.HighRuntime.Disable();
        if (removeDevice)
        {
          Assert.That(fixture.TestKeyboard.added, Is.False, "The target keyboard was actually removed.");
          Assert.That(removed, Is.EqualTo(1), "The real Input System reported this device removal.");
        }
        else Assert.That(fixture.HighRuntime.enabled, Is.False, "The target runtime action was actually disabled.");
        Assert.That(nativeCancelled, Is.GreaterThan(0), "The real action cancellation must be observed.");
        scheduler.AdvanceBy(1);
        Assert.That(calls, Is.Empty, "Cancellation is neither a hold nor a release commit.");
        Assert.That(scheduler.PendingCount, Is.Zero);
        Assert.That(changed.Any(value => value.Phase == InputActivationPhase.Cancelled &&
          value.Cancellation == expectedReason), Is.True, "Publish the actual terminal cancellation reason.");
      }
      finally
      {
        InputSystem.onDeviceChange -= deviceChanged;
        fixture.HighRuntime.canceled -= OnCancelled;
      }
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task StateUpdateKeepsAssignmentsAndConsumesUnavailableInput(bool hidden)
    {
      using var fixture = new Fixture();
      fixture.ExecutionSource.ResolveRuntimeAction(fixture.LowAction).ApplyBindingOverride(0, "<Keyboard>/r");
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var owner = new object();
      var firstTarget = new ExampleTarget();
      var secondTarget = new ExampleTarget();
      var firstId = NewCommand();
      var secondId = NewCommand();
      var firstRole = fixture.Role;
      var secondRole = new InputRoleId(Guid.NewGuid());
      int firstCalls = 0, secondCalls = 0, lowerCalls = 0;
      var lowerOwner = new object();
      fixture.Register(fixture.Spec(lowerOwner, NewContext(), 0, false, false,
        new InputContextClaim(firstRole, fixture.HighAction,
          GestureCommand(lowerOwner, () => lowerCalls++))));
      var first = new InputContextClaim(firstRole, fixture.HighAction,
        InputCommand.Create(firstId, firstTarget, new InputCommandState(true, true, "First"),
          (target, origin, token) => { if (ReferenceEquals(target, firstTarget)) firstCalls++; return UniTask.FromResult(InputInvocationResult.Invoked); }));
      var second = new InputContextClaim(secondRole, fixture.LowAction,
        InputCommand.Create(secondId, secondTarget, new InputCommandState(true, true, "Second"),
          (target, origin, token) => { if (ReferenceEquals(target, secondTarget)) secondCalls++; return UniTask.FromResult(InputInvocationResult.Invoked); }));
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false, new[] { first, second }));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var originalFirst = set.Current.Single(value => value.Command.Equals(firstId));
      var originalSecond = set.Current.Single(value => value.Command.Equals(secondId));
      int changes = 0;
      using var observed = set.Changed.Subscribe(_ => changes++);
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The real action must observe the press.");
      Assert.That(firstCalls, Is.EqualTo(1));
      Assert.That(lowerCalls, Is.Zero);
      fixture.Release();

      var updaterSource = lease as IInputContextStateUpdaterSource;
      Assert.That(updaterSource, Is.Not.Null);
      var updater = updaterSource.CaptureStateUpdater();
      int beforeChanges = changes;
      var states = new Dictionary<InputCommandId, InputCommandState>
      {
        [firstId] = new InputCommandState(!hidden, false, "Unavailable", "Not permitted"),
        [secondId] = new InputCommandState(true, true, "Still available")
      };
      Assert.That(updater.TryUpdateCommandStates(states, out var error), Is.True, error);
      Assert.That(changes - beforeChanges, Is.EqualTo(1), "The complete update publishes one coherent snapshot.");
      var updatedFirst = set.Current.Single(value => value.Command.Equals(firstId));
      var updatedSecond = set.Current.Single(value => value.Command.Equals(secondId));
      Assert.That(updatedFirst.Role, Is.EqualTo(firstRole));
      Assert.That(updatedSecond.Role, Is.EqualTo(secondRole));
      Assert.That(updatedFirst.Binding.RuntimeAction, Is.SameAs(originalFirst.Binding.RuntimeAction));
      Assert.That(updatedSecond.Binding.RuntimeAction, Is.SameAs(originalSecond.Binding.RuntimeAction));
      Assert.That(updatedFirst.Target, Is.SameAs(firstTarget));
      Assert.That(updatedSecond.Target, Is.SameAs(secondTarget));
      Assert.That(updatedFirst.Visible, Is.EqualTo(!hidden));
      Assert.That(updatedFirst.Enabled, Is.False);
      Assert.That(updatedFirst.DisabledExplanation, Is.EqualTo("Not permitted"));
      Assert.That(updatedFirst.LocalizedLabel, Is.EqualTo("Unavailable"));
      Assert.That(updatedSecond.Enabled, Is.True);
      Assert.That(updatedSecond.LocalizedLabel, Is.EqualTo("Still available"));
      Assert.That(await set.TryInvokeAsync(originalFirst.Handle, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.Unavailable));
      Assert.That(await set.TryInvokeAsync(originalFirst.Handle, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Unavailable));
      Assert.That(await set.TryInvokeAsync(originalSecond.Handle, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Invoked));
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(2));
      Assert.That(firstCalls, Is.EqualTo(1));
      Assert.That(secondCalls, Is.EqualTo(1));
      Assert.That(lowerCalls, Is.Zero, "Owned but unavailable input must not fall through.");
      fixture.Release();
      Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
        { [firstId] = new InputCommandState(true, true, "Restored") }, out error), Is.True, error);
      fixture.Press();
      Assert.That(firstCalls, Is.EqualTo(2), "The same assigned role becomes invokable again.");
    }

    [Test]
    public async Task StateUpdateDoesNotCancelAnAlreadyRunningCommand()
    {
      using var fixture = new Fixture();
      var owner = new object();
      var id = NewCommand();
      var pending = new UniTaskCompletionSource<InputInvocationResult>();
      CancellationToken invocationToken = default;
      int calls = 0;
      var command = InputCommand.Create(id, owner, new InputCommandState(true, true),
        (target, origin, token) => { calls++; invocationToken = token; return pending.Task; });
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
        new InputContextClaim(fixture.Role, fixture.HighAction, command)));
      var invocation = fixture.Router.TryInvokeAsync(lease, id, InputCommandOrigin.Pointer).AsTask();
      Assert.That(calls, Is.EqualTo(1));
      Assert.That(invocation.IsCompleted, Is.False);
      Assert.That(invocationToken.CanBeCanceled, Is.True);
      try
      {
        var updaterSource = lease as IInputContextStateUpdaterSource;
        Assert.That(updaterSource, Is.Not.Null);
        var updater = updaterSource.CaptureStateUpdater();
        Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
          { [id] = new InputCommandState(true, false, "Busy", "Wait") }, out var error), Is.True, error);
        Assert.That(invocationToken.IsCancellationRequested, Is.False,
          "A presentation/availability update is not a context replacement.");
        Assert.That(invocation.IsCompleted, Is.False);
        Assert.That(await fixture.Router.TryInvokeAsync(lease, id, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Unavailable));
        pending.TrySetResult(InputInvocationResult.Invoked);
        Assert.That(await invocation, Is.EqualTo(InputInvocationResult.Invoked));
        Assert.That(calls, Is.EqualTo(1));
      }
      finally { pending.TrySetResult(InputInvocationResult.Invoked); }
    }

    [Test]
    public void UnknownCommandMakesStateUpdateAtomic()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var owner = new object();
      var id = NewCommand();
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, id, owner, () => { })));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      int changes = 0;
      using var observed = set.Changed.Subscribe(_ => changes++);
      var updaterSource = lease as IInputContextStateUpdaterSource;
      Assert.That(updaterSource, Is.Not.Null);
      var updater = updaterSource.CaptureStateUpdater();
      Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
      {
        [id] = new InputCommandState(true, false, "Must not apply"),
        [NewCommand()] = new InputCommandState(true, false)
      }, out var error), Is.False);
      Assert.That(error, Is.Not.Null.And.Not.Empty);
      Assert.That(changes, Is.Zero);
      Assert.That(set.Current.Single(value => value.Command.Equals(id)).Enabled, Is.True);
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "Rejected updates leave the original registration active.");
    }


    [Test]
    public async Task StaleStateProducerCannotMutateSameCommandIdAfterReplacement()
    {
      using var fixture = new Fixture();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var owner = new object();
      var context = NewContext();
      var id = NewCommand();
      var oldTarget = new ExampleTarget();
      var newTarget = new ExampleTarget();
      int oldCalls = 0, newCalls = 0, producerAttempts = 0;
      var original = fixture.Claim(fixture.HighAction, id, oldTarget, () => oldCalls++);
      var lease = fixture.Register(fixture.Spec(owner, context, 10, false, false, original));
      using var set = new ResolvedInputActionSet(fixture.Router, lease, prompts);
      var oldHandle = set.Current.Single(value => value.Command.Equals(id)).Handle;
      var updaterSource = lease as IInputContextStateUpdaterSource;
      Assert.That(updaterSource, Is.Not.Null);
      var staleUpdater = updaterSource.CaptureStateUpdater();
      var gate = new UniTaskCompletionSource();
      async Task<bool> DelayedOldProducer()
      {
        await gate.Task;
        producerAttempts++;
        return staleUpdater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
          { [id] = new InputCommandState(true, false, "Stale", "Old producer") }, out _);
      }
      var producer = DelayedOldProducer();
      Assert.That(producer.IsCompleted, Is.False);
      var replacement = fixture.Claim(fixture.HighAction, id, newTarget, () => newCalls++);
      Assert.That(lease.TryReplace(fixture.Spec(owner, context, 10, false, false, replacement), out var error), Is.True, error);
      var current = set.Current.Single(value => value.Command.Equals(id));
      Assert.That(current.Target, Is.SameAs(newTarget));
      Assert.That(current.Enabled, Is.True);
      var freshUpdater = updaterSource.CaptureStateUpdater();
      Assert.That(freshUpdater, Is.Not.SameAs(staleUpdater));
      Assert.That(await set.TryInvokeAsync(oldHandle, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.NotOwned),
        "The actual prior command handle must be retired by the replacement.");
      gate.TrySetResult();
      bool accepted = await producer;
      Assert.That(producerAttempts, Is.EqualTo(1), "The stale producer must really attempt an update.");
      Assert.That(accepted, Is.False, "A retired generation must not update a new command that reuses the same ID.");
      current = set.Current.Single(value => value.Command.Equals(id));
      Assert.That(current.Target, Is.SameAs(newTarget));
      Assert.That(current.Enabled, Is.True);
      Assert.That(current.DisabledExplanation, Is.Not.EqualTo("Old producer"));
      Assert.That(await set.TryInvokeAsync(current.Handle, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(oldCalls, Is.Zero);
      Assert.That(newCalls, Is.EqualTo(1));
      Assert.That(freshUpdater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
        { [id] = new InputCommandState(true, false, "Fresh", "New producer") }, out error), Is.True, error);
      current = set.Current.Single(value => value.Command.Equals(id));
      Assert.That(current.Enabled, Is.False, "The replacement generation can acquire its own updater.");
      Assert.That(current.DisabledExplanation, Is.EqualTo("New producer"));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    public void NativeActionWatchIncludesUnavailableOwners(bool visible, bool enabled)
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      var observed = new List<bool>();
      using var watch = source.ObserveOwnedAction(fixture.HighAction, observed.Add);
      int lower = 0;
      fixture.Register(fixture.Spec(new object(), NewContext(), 0, false, false,
        fixture.Claim(fixture.LowAction, NewCommand(), new object(), () => lower++)));
      var owner = new object();
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { }, new InputCommandState(visible, enabled))));
      CollectionAssert.AreEqual(new[] { false, true }, observed);
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1), "The native execution action must perform.");
      Assert.That(lower, Is.Zero, "Unavailable ownership consumes instead of falling through.");
      lease.Dispose();
      CollectionAssert.AreEqual(new[] { false, true, false }, observed);
    }

    [Test]
    public void NativeActionWatchTracksPropagationAndAvailabilityChanges()
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      var observed = new List<bool>();
      using var watch = source.ObserveOwnedAction(fixture.HighAction, observed.Add);
      var owner = new object();
      var id = NewCommand();
      var claim = fixture.Claim(fixture.HighAction, id, owner, () => { },
        new InputCommandState(true, true), InputPropagation.ContinueAfterInvocation);
      var lease = fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false, claim));
      CollectionAssert.AreEqual(new[] { false }, observed, "Explicit pass-through must not suppress the native action.");
      var updaterSource = lease as IInputContextStateUpdaterSource;
      Assert.That(updaterSource, Is.Not.Null);
      var updater = updaterSource.CaptureStateUpdater();
      Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
        { [id] = new InputCommandState(true, false) }, out var error), Is.True, error);
      CollectionAssert.AreEqual(new[] { false, true }, observed, "Unavailable ownership consumes even when propagation is authored.");
      fixture.Press();
      Assert.That(fixture.HighActionPerformed, Is.EqualTo(1));
      fixture.Release();
      Assert.That(updater.TryUpdateCommandStates(new Dictionary<InputCommandId, InputCommandState>
        { [id] = new InputCommandState(true, true) }, out error), Is.True, error);
      CollectionAssert.AreEqual(new[] { false, true, false }, observed);
    }

    [Test]
    public void NativeActionWatchPreservesForeignSameGuidIdentity()
    {
      using var fixture = new Fixture();
      var foreign = InputActionAsset.FromJson(fixture.ExecutionSource.RuntimeActions.ToJson());
      try
      {
        var foreignAction = foreign.FindAction(fixture.HighAction.id);
        Assert.That(foreignAction, Is.Not.Null);
        Assert.That(foreignAction.id, Is.EqualTo(fixture.HighAction.id));
        Assert.That(fixture.ExecutionSource.ResolveRuntimeAction(foreignAction), Is.SameAs(foreignAction));
        var source = fixture.Router as IContextualActionOwnershipWatch;
        Assert.That(source, Is.Not.Null);
        var owned = new List<bool>(); var other = new List<bool>();
        using var ownedWatch = source.ObserveOwnedAction(fixture.HighAction, owned.Add);
        using var foreignWatch = source.ObserveOwnedAction(foreignAction, other.Add);
        var owner = new object();
        fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
          fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { })));
        CollectionAssert.AreEqual(new[] { false, true }, owned);
        CollectionAssert.AreEqual(new[] { false }, other);
      }
      finally { Object.DestroyImmediate(foreign); }
    }

    [Test]
    public void NativeActionWatchHasNoGapAcrossReplacementAndEndsOnDisposal()
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      var observed = new List<bool>();
      using var watch = source.ObserveOwnedAction(fixture.HighAction, observed.Add);
      var owner = new object(); var context = NewContext();
      var lease = fixture.Register(fixture.Spec(owner, context, 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { })));
      Assert.That(lease.TryReplace(fixture.Spec(owner, context, 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { })), out var error), Is.True, error);
      CollectionAssert.AreEqual(new[] { false, true }, observed, "Replacement cannot open a native ownership gap.");
      fixture.Router.Dispose();
      CollectionAssert.AreEqual(new[] { false, true, false }, observed, "Disposal publishes final retirement.");
      watch.Dispose(); watch.Dispose();
    }

    [Test]
    public void NativeActionWatchTracksModalBoundaryAndPermittedPropagation()
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      var observed = new List<bool>();
      using var watch = source.ObserveOwnedAction(fixture.HighAction, observed.Add);
      var lowerOwner = new object();
      fixture.Register(fixture.Spec(lowerOwner, NewContext(), 0, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), lowerOwner, () => { })));
      var modalOwner = new object(); var modalId = NewContext();
      var modal = fixture.Register(fixture.Spec(modalOwner, modalId, 10, true, false));
      Assert.That(modal.TryReplace(fixture.Spec(modalOwner, modalId, 10, true, false,
        allowedPropagation: new[] { fixture.Role }), out var error), Is.True, error);
      CollectionAssert.AreEqual(new[] { false, true, false, true }, observed);
    }

    [Test]
    public void NativeActionWatchInitialCallbackCannotMissReentrantRegistration()
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      var observed = new List<bool>(); bool registered = false;
      using var watch = source.ObserveOwnedAction(fixture.HighAction, owned =>
      {
        observed.Add(owned);
        if (owned || registered) return;
        registered = true;
        var owner = new object();
        fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
          fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { })));
      });
      CollectionAssert.AreEqual(new[] { false, true }, observed);
    }


    [Test]
    public void NativeActionWatchInitialFailureLeavesNoStaleObserver()
    {
      using var fixture = new Fixture();
      var source = fixture.Router as IContextualActionOwnershipWatch;
      Assert.That(source, Is.Not.Null);
      int calls = 0;
      Assert.Throws<InvalidOperationException>(() => source.ObserveOwnedAction(fixture.HighAction, _ =>
      { calls++; throw new InvalidOperationException("deliberate initial observer failure"); }));
      var owner = new object();
      fixture.Register(fixture.Spec(owner, NewContext(), 10, false, false,
        fixture.Claim(fixture.HighAction, NewCommand(), owner, () => { })));
      Assert.That(calls, Is.EqualTo(1), "A failed initial callback cannot leave an observer registered.");
    }


    private static InputCommand GestureCommand(object target, Action invoke)
      => new InputCommand(NewCommand(), target, new InputCommandState(true, true),
        (actualTarget, origin, token) =>
        {
          invoke();
          return UniTask.FromResult(InputInvocationResult.Invoked);
        });

    private static InputContextSpec TapHoldSpec(Fixture fixture, InputTapHoldActivation policy,
      Guid tapGuid, Guid holdGuid, object target, List<string> calls)
    {
      var gesture = new InputGestureId(Guid.NewGuid());
      var tap = new InputContextClaim(new InputRoleId(tapGuid), fixture.HighAction,
        GestureCommand(target, () => calls.Add("tap")), gesture, policy);
      var hold = new InputContextClaim(new InputRoleId(holdGuid), fixture.HighAction,
        GestureCommand(target, () => calls.Add("hold")), gesture, policy);
      return fixture.Spec(target, NewContext(), 10, false, false, new[] { tap, hold });
    }

    // Deterministic, explicit test clock. AdvanceBy is called by the test, not by
    // a runtime Update loop. Schedule is event-driven and cancellable.
    private sealed class ManualGestureScheduler : IInputGestureScheduler
    {
      private readonly List<Timer> timers = new();
      public double Now { get; private set; } = InputState.currentTime + 1.0;
      public int PendingCount => timers.Count;
      public void SynchronizeAfterSetup() => Now = InputState.currentTime + 1.0;
      public IDisposable Schedule(double deadline, Action callback)
      {
        var timer = new Timer(this, deadline, callback);
        timers.Add(timer);
        return timer;
      }
      public void AdvanceBy(double seconds)
      {
        if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        var target = Now + seconds;
        while (true)
        {
          Timer next = null;
          foreach (var timer in timers)
            if (timer.Deadline <= target && (next == null || timer.Deadline < next.Deadline)) next = timer;
          if (next == null) break;
          Now = next.Deadline;
          timers.Remove(next);
          next.Fire(); // An exception fails the test; it is not swallowed.
        }
        Now = target;
      }
      private sealed class Timer : IDisposable
      {
        private readonly ManualGestureScheduler owner;
        private Action callback;
        public Timer(ManualGestureScheduler owner, double deadline, Action callback)
        { this.owner = owner; Deadline = deadline; this.callback = callback ?? throw new ArgumentNullException(nameof(callback)); }
        public double Deadline { get; }
        public void Fire() { var current = callback; callback = null; current?.Invoke(); }
        public void Dispose() { callback = null; owner.timers.Remove(this); }
      }
    }

    // Tests author the real role and activation ScriptableObjects through Unity's
    // serialized fields. Runtime code never depends on these test helper strings.
    private sealed class ActivationAssets : IDisposable
    {
      private readonly List<Object> owned = new();
      public InputReleaseCommitActivation ReleaseCommit() => Own(ScriptableObject.CreateInstance<InputReleaseCommitActivation>());
      public InputPressActivation Press() => Own(ScriptableObject.CreateInstance<InputPressActivation>());
      public InputTapHoldActivation TapHold(Guid tap, Guid hold, float tapSeconds, float holdSeconds)
      {
        var tapRole = Role(tap);
        var holdRole = Role(hold);
        var policy = Own(ScriptableObject.CreateInstance<InputTapHoldActivation>());
        var serialized = new SerializedObject(policy);
        serialized.FindProperty("tapRole").objectReferenceValue = tapRole;
        serialized.FindProperty("holdRole").objectReferenceValue = holdRole;
        serialized.FindProperty("tapLimitSeconds").floatValue = tapSeconds;
        serialized.FindProperty("holdSeconds").floatValue = holdSeconds;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(policy.TryGetRoles(out var actualTap, out var actualHold), Is.True);
        Assert.That(actualTap, Is.EqualTo(new InputRoleId(tap)));
        Assert.That(actualHold, Is.EqualTo(new InputRoleId(hold)));
        return policy;
      }
      private InputRoleDefinition Role(Guid value)
      {
        var role = Own(ScriptableObject.CreateInstance<InputRoleDefinition>());
        var serialized = new SerializedObject(role);
        serialized.FindProperty("stableGuid").stringValue = value.ToString("D");
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return role;
      }
      private T Own<T>(T obj) where T : Object { owned.Add(obj); return obj; }
      public void Dispose()
      {
        for (int i = owned.Count - 1; i >= 0; i--)
          if (owned[i] != null) Object.DestroyImmediate(owned[i]);
      }
    }

    private sealed class ExampleTarget { public bool Allowed; }

    private static InputContextId NewContext() => new InputContextId(Guid.NewGuid());
    private static InputCommandId NewCommand() => new InputCommandId(Guid.NewGuid());

    private sealed class Fixture : IDisposable
    {
      private const string PlayerUpdates = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode previousMode;
      private readonly InputSettings.BackgroundBehavior previousBackground;
      private readonly bool previousPlayerUpdates;
      private readonly Keyboard previousKeyboard;
      private readonly List<IInputContextLease> leases = new();
      private InputActionAsset authored;
      private InputService input;
      private Keyboard keyboard;
      private bool disposed;

      public readonly InputRoleId Role = new InputRoleId(new Guid("925985f5-dc3e-47aa-bf43-cbdcf619e3c5"));
      public InputAction LowAction { get; private set; }
      public InputAction HighAction { get; private set; }
      public InputAction HighRuntime => input.ResolveRuntimeAction(HighAction);
      public InputService ExecutionSource => input;
      public Keyboard TestKeyboard => keyboard;
      public ContextualInputCoordinator Router { get; private set; }
      public int LowActionPerformed { get; private set; }
      public int HighActionPerformed { get; private set; }
      public List<string> CallbackOrder { get; } = new();

      public Fixture(bool highActionFirst = false, IInputOwnerDispatcher dispatcher = null, IInputGestureScheduler scheduler = null)
      {
        previousMode = settings.updateMode;
        previousBackground = settings.backgroundBehavior;
        previousKeyboard = Keyboard.current;
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null,
          "InputService rewires active PlayerInput; use an isolated test scene.");
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        previousPlayerUpdates = (bool)feature.Invoke(settings, new object[] { PlayerUpdates });
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(PlayerUpdates, true);
          keyboard = InputSystem.AddDevice<Keyboard>();
          authored = ScriptableObject.CreateInstance<InputActionAsset>();
          var map = authored.AddActionMap("Player");
          if (highActionFirst)
          {
            HighAction = map.AddAction("High", InputActionType.Button, "<Keyboard>/e");
            LowAction = map.AddAction("Low", InputActionType.Button, "<Keyboard>/e");
          }
          else
          {
            LowAction = map.AddAction("Low", InputActionType.Button, "<Keyboard>/e");
            HighAction = map.AddAction("High", InputActionType.Button, "<Keyboard>/e");
          }
          input = new InputService();
          input.Initialize(authored);
          input.RuntimeActions.devices = new InputDevice[] { keyboard };
          input.ResolveRuntimeAction(LowAction).performed += OnLowPerformed;
          input.ResolveRuntimeAction(HighAction).performed += OnHighPerformed;
          input.Enable();
          Router = scheduler != null
            ? new ContextualInputCoordinator(input, dispatcher ?? new ManualOwnerDispatcher(available: true), scheduler)
            : dispatcher == null ? new ContextualInputCoordinator(input) : new ContextualInputCoordinator(input, dispatcher);
          Release();
        }
        catch
        {
          Dispose();
          throw;
        }
      }

      public InputContextClaim Claim(InputAction action, InputCommandId command, object target, Action handler,
        InputCommandState? state = null, InputPropagation propagation = InputPropagation.Stop)
        => Claim(action, command, target, _ => handler(), state, propagation);

      public InputContextClaim Claim(InputAction action, InputCommandId command, object target,
        Action<InputCommandOrigin> handler, InputCommandState? state = null,
        InputPropagation propagation = InputPropagation.Stop)
        => Claim(action, command, target, (_, origin) => handler(origin), state, propagation);

      public InputContextClaim Claim(InputAction action, InputCommandId command, object target,
        Action<object, InputCommandOrigin> handler, InputCommandState? state = null,
        InputPropagation propagation = InputPropagation.Stop)
      {
        var binding = new InputCommand(command, target, state ?? new InputCommandState(true, true),
          (actualTarget, origin, cancellation) =>
          {
            if (cancellation.IsCancellationRequested)
              return UniTask.FromResult(InputInvocationResult.Cancelled);
            handler(actualTarget, origin);
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });
        return new InputContextClaim(Role, action, binding, propagation);
      }

      public InputContextClaim TypedClaim<TTarget>(InputAction action, InputCommandId command, TTarget target,
        Func<TTarget, InputCommandOrigin, InputInvocationResult> handler, InputCommandState state,
        InputPropagation propagation = InputPropagation.Stop) where TTarget : class
      {
        var binding = InputCommand.Create<TTarget>(command, target, state,
          (actualTarget, origin, cancellation) =>
          {
            if (cancellation.IsCancellationRequested)
              return UniTask.FromResult(InputInvocationResult.Cancelled);
            return UniTask.FromResult(handler(actualTarget, origin));
          });
        return new InputContextClaim(Role, action, binding, propagation);
      }

      public InputContextSpec Spec(object owner, InputContextId id, int priority, bool modal, bool focused,
        InputContextClaim claim = null, IInputContextLease parent = null,
        IReadOnlyCollection<InputRoleId> allowedPropagation = null, CancellationToken lifetime = default)
        => Spec(owner, id, priority, modal, focused,
          claim == null ? Array.Empty<InputContextClaim>() : new[] { claim }, parent, allowedPropagation, lifetime);

      public InputContextSpec Spec(object owner, InputContextId id, int priority, bool modal, bool focused,
        IReadOnlyList<InputContextClaim> claims, IInputContextLease parent = null,
        IReadOnlyCollection<InputRoleId> allowedPropagation = null, CancellationToken lifetime = default)
        => new InputContextSpec(owner, id, priority, modal, focused, claims, parent, allowedPropagation, lifetime);

      public IInputContextLease Register(InputContextSpec spec)
      {
        var lease = Router.Register(spec);
        leases.Add(lease);
        return lease;
      }

      public void Press()
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
        InputSystem.Update();
      }

      public void PressAt(double time)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E), time);
        InputSystem.Update();
      }

      public void ReleaseAt(double time)
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(), time);
        InputSystem.Update();
      }

      public void RestoreTestDeviceRestriction()
        => input.RuntimeActions.devices = new InputDevice[] { keyboard };

      public void Release()
      {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        InputSystem.Update();
      }

      private void OnLowPerformed(InputAction.CallbackContext _) { LowActionPerformed++; CallbackOrder.Add("low"); }
      private void OnHighPerformed(InputAction.CallbackContext _) { HighActionPerformed++; CallbackOrder.Add("high"); }

      public void Dispose()
      {
        if (disposed) return;
        disposed = true;
        try
        {
          for (int i = leases.Count - 1; i >= 0; i--) leases[i]?.Dispose();
          Router?.Dispose();
          if (input != null && LowAction != null) input.ResolveRuntimeAction(LowAction).performed -= OnLowPerformed;
          if (input != null && HighAction != null) input.ResolveRuntimeAction(HighAction).performed -= OnHighPerformed;
          input?.Dispose();
          if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
          if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
          if (authored != null) Object.DestroyImmediate(authored);
        }
        finally
        {
          settings.SetInternalFeatureFlag(PlayerUpdates, previousPlayerUpdates);
          settings.backgroundBehavior = previousBackground;
          settings.updateMode = previousMode;
        }
      }
    }
  }

  [ExecuteAlways]
  public sealed class ContextOwnerLifetimeProbe : MonoBehaviour
  {
    private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
    public CancellationToken Token => lifetime.Token;
    private void OnDisable() => lifetime.Cancel();
    private void OnDestroy() => lifetime.Cancel();
  }
}
