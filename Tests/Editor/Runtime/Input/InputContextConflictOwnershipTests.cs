using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputContextConflictOwnershipTests
  {
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void NonmodalBackOwnsSharedControlRegardlessOfActionOrderOrImmediateClose(bool pauseMapFirst, bool closeOnBack)
    {
      using var fixture = new Fixture(pauseMapFirst);
      IInputContextLease lease = null;
      lease = fixture.Register(fixture.SourcePause, available: true, () =>
      {
        fixture.BackCalls++;
        if (closeOnBack) lease.Dispose();
      });
      fixture.Press(Key.Escape);
      TestContext.WriteLine("Observed runtime action order: " + string.Join(", ", fixture.CallbackOrder));
      Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1), "The real execution Back action performed.");
      Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1), "The real execution Pause action also received the control.");
      Assert.That(fixture.BackCalls, Is.EqualTo(1));
      Assert.That(fixture.PauseCalls, Is.Zero, "The overlapping Pause gesture belongs to Back even if its owner closes.");
      fixture.Release();
      if (!closeOnBack) lease.Dispose();
      fixture.Press(Key.Escape);
      Assert.That(fixture.PauseCalls, Is.EqualTo(1), "Neutral followed by a fresh press rearms Pause.");
    }

    [Test]
    public void OwnedUnavailableBackConsumesTheOverlappingPauseGesture()
    {
      using var fixture = new Fixture();
      fixture.Register(fixture.SourcePause, available: false, () => fixture.BackCalls++);
      fixture.Press(Key.Escape);
      Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.BackCalls, Is.Zero);
      Assert.That(fixture.PauseCalls, Is.Zero, "Unavailable ownership does not fall through to gameplay.");
    }

    [Test]
    public void NonOverlappingAlternatePauseBindingRemainsAvailable()
    {
      using var fixture = new Fixture();
      fixture.Register(fixture.SourcePause, available: true, () => fixture.BackCalls++);
      fixture.Press(Key.P);
      Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.BackCalls, Is.Zero);
      Assert.That(fixture.PauseCalls, Is.EqualTo(1), "A different Pause control must not be disabled by a Back owner.");
    }

    [Test]
    public void AuthoredConflictReferenceResolvesToTheExecutionAction()
    {
      using var fixture = new Fixture();
      using var registration = fixture.RegisterReference(fixture.SourcePause, () => fixture.BackCalls++);
      fixture.Press(Key.Escape);
      Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.BackCalls, Is.EqualTo(1));
      Assert.That(fixture.PauseCalls, Is.Zero);
    }

    [Test]
    public void ForeignActionWithMatchingGuidDoesNotClaimExecutionPause()
    {
      using var fixture = new Fixture();
      var foreign = InputActionAsset.FromJson(fixture.Authored.ToJson());
      try
      {
        var foreignPause = foreign.FindAction(fixture.SourcePause.id);
        Assert.That(foreignPause, Is.Not.Null);
        Assert.That(foreignPause.id, Is.EqualTo(fixture.SourcePause.id));
        Assert.That(fixture.Source.ResolveRuntimeAction(foreignPause), Is.SameAs(foreignPause));
        using var registration = fixture.Register(foreignPause, available: true, () => fixture.BackCalls++);
        fixture.Press(Key.Escape);
        Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1));
        Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1));
        Assert.That(fixture.BackCalls, Is.EqualTo(1));
        Assert.That(fixture.PauseCalls, Is.EqualTo(1), "A foreign same-GUID action cannot claim the execution Pause callback.");
      }
      finally { Object.DestroyImmediate(foreign); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BothPauseActionsAreGatedAcrossAnImmediateBackClose(bool closeOnBack)
    {
      using var fixture = new Fixture();
      IInputContextLease lease = null;
      lease = fixture.RegisterBoth(true, () =>
      {
        fixture.BackCalls++;
        if (closeOnBack) lease.Dispose();
      });
      fixture.Press(Key.Escape);
      Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(fixture.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.RuntimeUiPauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.ConflictGateAvailable, Is.True, "UI/Pause consumers must have the shared typed action gate.");
      Assert.That(fixture.BackCalls, Is.EqualTo(1));
      Assert.That(fixture.PauseCalls, Is.Zero, "Shared/Pause must not also invoke.");
      Assert.That(fixture.UiPauseCalls, Is.Zero, "The gated UI/Pause consumer must not also invoke.");
      fixture.Release();
      if (!closeOnBack) lease.Dispose();
      fixture.Press(Key.Escape);
      Assert.That(fixture.PauseCalls, Is.EqualTo(1));
      Assert.That(fixture.UiPauseCalls, Is.EqualTo(1));
    }

    [Test]
    public void UiPauseFallbackUsesTheSameConflictGateAndLeavesGamepadStartAvailable()
    {
      using var fixture = new Fixture(includeSharedPause: false);
      var lease = fixture.RegisterUiPause(() => fixture.BackCalls++);
      fixture.Press(Key.Escape);
      Assert.That(fixture.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(fixture.RuntimeUiPauseCallbacks, Is.EqualTo(1));
      Assert.That(fixture.ConflictGateAvailable, Is.True);
      Assert.That(fixture.PauseCalls, Is.Zero, "InputService selects UI/Pause when Shared/Pause is absent.");
      Assert.That(fixture.UiPauseCalls, Is.Zero);
      fixture.Release();
      fixture.PressStart();
      Assert.That(fixture.RuntimeUiPauseCallbacks, Is.EqualTo(2));
      Assert.That(fixture.PauseCalls, Is.EqualTo(1), "Unrelated gamepad Start remains available.");
      Assert.That(fixture.UiPauseCalls, Is.EqualTo(1));
      lease.Dispose();
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void VerifiedSharingExemptsSpecificBindingAcrossCallbackOrderAndClose(bool pauseFirst, bool closeOnBack)
    {
      using var f = new Fixture(pauseFirst);
      using var declaration = new SharingDeclaration(f);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      IInputContextLease lease = null;
      lease = f.Register(f.SourcePause, true, () => { f.BackCalls++; if (closeOnBack) lease.Dispose(); });
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      var backId = back.bindings[0].id;
      var pauseId = pause.bindings[0].id;
      bool captured = gateway.TryCaptureAuthority(lease, back, backId, pause, pauseId, out var authority);
      var policy = new InputVerifiedSharingPolicy(declaration.Policy, authority);
      using var rebinder = new InputRebinderService(f.Source, policy);
      rebinder.RegisterAction(back);
      rebinder.RegisterAction(pause);
      bool exemptionBeforePress = policy.IsSharingExempt(back, backId, "<Keyboard>/escape", pause, pauseId);
      bool conflictBeforePress = rebinder.CheckBindingConflict(back, 0, "<Keyboard>/escape");

      f.Press(Key.Escape);
      Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1), "The real Back action must perform.");
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1), "The real gated action must perform.");
      Assert.That(f.BackCalls, Is.EqualTo(1));
      Assert.That(f.PauseCalls, Is.Zero);
      Assert.That(gatedCalls, Is.Zero, "An owned gesture must not reach the gated consumer.");
      f.Release();
      f.Press(Key.P);
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(2), "The same action's unrelated control really performed.");
      Assert.That(gatedCalls, Is.EqualTo(1), "Positive control: the gated consumer receives an unowned control.");
      Assert.That(captured, Is.True, "Only a verified source-bound owner may issue sharing authority.");
      Assert.That(policy.CanCoexist(back, pause), Is.True, "The actions remain coactive.");
      Assert.That(exemptionBeforePress, Is.True, "A verified specific binding can share.");
      Assert.That(conflictBeforePress, Is.False, "The actual rebinder honors the specific verified exemption.");
      Assert.That(policy.IsSharingExempt(back, backId, "<Keyboard>/p", pause, pause.bindings[1].id), Is.False,
        "Authority for Escape cannot exempt an unrelated binding.");
      if (!closeOnBack) lease.Dispose();
      Assert.That(policy.IsSharingExempt(back, backId, "<Keyboard>/escape", pause, pauseId), Is.False,
        "Retirement revokes the exemption.");
      Assert.That(rebinder.CheckBindingConflict(back, 0, "<Keyboard>/escape"), Is.True);
    }

    [Test]
    public void VerifiedUnavailableOwnerConsumesGestureAndCannotFallThrough()
    {
      using var f = new Fixture();
      using var declaration = new SharingDeclaration(f);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      var lease = f.Register(f.SourcePause, false, () => f.BackCalls++);
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      bool captured = gateway.TryCaptureAuthority(lease, back, back.bindings[0].id, pause, pause.bindings[0].id, out var authority);
      var policy = new InputVerifiedSharingPolicy(declaration.Policy, authority);
      bool verified = policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id);
      f.Press(Key.Escape);
      Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(f.BackCalls, Is.Zero);
      Assert.That(f.PauseCalls, Is.Zero);
      Assert.That(gatedCalls, Is.Zero);
      f.Release();
      lease.Dispose();
      f.Press(Key.Escape);
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(2));
      Assert.That(gatedCalls, Is.EqualTo(1), "The gated consumer must work after the owner retires.");
      Assert.That(captured, Is.True);
      Assert.That(verified, Is.True, "Unavailable ownership must remain an enforced boundary.");
      Assert.That(policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OpeningTransitionAndReplacementKeepGestureOwnedUntilNeutral(bool pauseFirst)
    {
      using var f = new Fixture(pauseFirst);
      using var declaration = new SharingDeclaration(f);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0, firstItem = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      IInputContextLease opening = null, destination = null;
      opening = f.Register(f.SourcePause, true, () =>
      {
        f.BackCalls++;
        destination = f.Register(f.SourcePause, true, () => firstItem++);
        opening.Dispose();
      });
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      bool captured = gateway.TryCaptureAuthority(opening, back, back.bindings[0].id, pause, pause.bindings[0].id, out var authority);
      var policy = new InputVerifiedSharingPolicy(declaration.Policy, authority);
      bool exemptBefore = policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id);
      f.Press(Key.Escape);
      Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(f.BackCalls, Is.EqualTo(1));
      Assert.That(firstItem, Is.Zero, "The opening gesture cannot activate the destination's first item.");
      Assert.That(f.PauseCalls, Is.Zero);
      Assert.That(gatedCalls, Is.Zero);
      Assert.That(destination, Is.Not.Null);
      f.Release();
      destination.Dispose();
      f.Press(Key.Escape);
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(2));
      Assert.That(gatedCalls, Is.EqualTo(1), "The gated path must rearm only after neutral.");
      Assert.That(captured, Is.True);
      Assert.That(exemptBefore, Is.True);
      Assert.That(policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id), Is.False,
        "The old owner's authority cannot survive replacement or disposal.");
    }

    [Test]
    public void VerifiedAuthorityDoesNotCoverForeignSameGuidAction()
    {
      using var f = new Fixture();
      using var declaration = new SharingDeclaration(f);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      using var lease = f.Register(f.SourcePause, true, () => f.BackCalls++);
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      var foreign = InputActionAsset.FromJson(f.Authored.ToJson());
      try
      {
        var foreignPause = foreign.FindAction(f.SourcePause.id);
        Assert.That(foreignPause, Is.Not.Null);
        Assert.That(foreignPause.id, Is.EqualTo(pause.id));
        Assert.That(f.Source.ResolveRuntimeAction(foreignPause), Is.SameAs(foreignPause));
        bool captured = gateway.TryCaptureAuthority(lease, back, back.bindings[0].id, pause, pause.bindings[0].id, out var authority);
        var policy = new InputVerifiedSharingPolicy(declaration.Policy, authority);
        bool local = policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id);
        bool foreignExempt = policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", foreignPause, foreignPause.bindings[0].id);
        f.Press(Key.Escape);
        Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
        Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
        Assert.That(f.PauseCalls, Is.Zero);
        f.Release();
        lease.Dispose();
        f.Press(Key.Escape);
        Assert.That(gatedCalls, Is.EqualTo(1), "Positive control: gated execution action is live.");
        Assert.That(captured, Is.True);
        Assert.That(local, Is.True);
        Assert.That(foreignExempt, Is.False, "A foreign action cannot inherit authority by GUID.");
      }
      finally { Object.DestroyImmediate(foreign); }
    }

    [Test]
    public void ScopedAuthorityRetiresOnOwnerAndGatewaySubscriptionDisposal()
    {
      using var f = new Fixture();
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0;
      var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      var lease = f.Register(f.SourcePause, true, () => f.BackCalls++);
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      Assert.That(gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
        pause, pause.bindings[0].id, out var authority), Is.True);
      Assert.That(authority.IsCurrent, Is.True);
      f.Press(Key.Escape);
      Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
      Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
      Assert.That(f.BackCalls, Is.EqualTo(1));
      Assert.That(gatedCalls, Is.Zero);
      lease.Dispose();
      Assert.That(authority.IsCurrent, Is.False);
      f.Release();
      f.Press(Key.Escape);
      Assert.That(gatedCalls, Is.EqualTo(1), "A fresh unowned gesture must reach the consumer.");
      f.Release();
      var successor = f.Register(f.SourcePause, true, () => f.BackCalls++);
      Assert.That(gateway.TryCaptureAuthority(successor, back, back.bindings[0].id,
        pause, pause.bindings[0].id, out var successorAuthority), Is.True);
      subscription.Dispose();
      Assert.That(successorAuthority.IsCurrent, Is.False, "A removed consumer invalidates its scoped authority.");
    }

    [Test]
    public void UngatedRawSubscriberCannotTurnScopedAuthorityIntoExemption()
    {
      using var f = new Fixture();
      using var declaration = new SharingDeclaration(f);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0, unmanagedCalls = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      using var lease = f.Register(f.SourcePause, true, () => f.BackCalls++);
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      Action<InputAction.CallbackContext> unmanaged = _ => unmanagedCalls++;
      pause.performed += unmanaged;
      try
      {
        Assert.That(gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
          pause, pause.bindings[0].id, out var authority), Is.True);
        var policy = new InputVerifiedSharingPolicy(declaration.Policy, authority);
        using var rebinder = new InputRebinderService(f.Source, policy);
        rebinder.RegisterAction(back); rebinder.RegisterAction(pause);
        f.Press(Key.Escape);
        Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
        Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
        Assert.That(f.BackCalls, Is.EqualTo(1));
        Assert.That(gatedCalls, Is.Zero);
        Assert.That(unmanagedCalls, Is.EqualTo(1), "A direct raw action subscriber bypasses the cooperative gate.");
        Assert.That(policy.IsSharingExempt(back, back.bindings[0].id, "<Keyboard>/escape", pause, pause.bindings[0].id), Is.False);
        Assert.That(rebinder.CheckBindingConflict(back, 0, "<Keyboard>/escape"), Is.True,
          "Scoped authority is not complete consumer coverage.");
      }
      finally { pause.performed -= unmanaged; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReplacementDuringOpeningRevokesOldAuthorityWithoutGestureGap(bool pauseFirst)
    {
      using var f = new Fixture(pauseFirst);
      using var gateway = new InputGatedActionGateway(f.Source);
      int gatedCalls = 0, openingCalls = 0, nextCalls = 0;
      using var subscription = gateway.Subscribe(f.SourcePause, _ => gatedCalls++);
      var backAuthored = f.Authored.FindAction("UI/Cancel", true);
      var back = f.Source.ResolveRuntimeAction(backAuthored);
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      var owner = new object();
      var context = new InputContextId(Guid.NewGuid());
      var role = new InputRoleId(Guid.NewGuid());
      InputContextSpec Spec(Action invoke)
      {
        var command = InputCommand.Create(new InputCommandId(Guid.NewGuid()), owner, new InputCommandState(true, true),
          (target, origin, token) => { invoke(); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claim = new InputContextClaim(role, backAuthored, command, new[] { new InputActionConflict(f.SourcePause) });
        return new InputContextSpec(owner, context, 10, false, true, new[] { claim });
      }
      IInputContextLease lease = null;
      bool replaced = false, successorCaptured = false;
      IInputVerifiedSharingAuthority successorAuthority = null;
      lease = f.Coordinator.Register(Spec(() =>
      {
        openingCalls++;
        replaced = lease.TryReplace(Spec(() => nextCalls++), out _);
        successorCaptured = gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
          pause, pause.bindings[0].id, out successorAuthority);
      }));
      using (lease)
      {
        Assert.That(gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
          pause, pause.bindings[0].id, out var priorAuthority), Is.True);
        f.Press(Key.Escape);
        Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
        Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
        Assert.That(openingCalls, Is.EqualTo(1));
        Assert.That(replaced, Is.True);
        Assert.That(nextCalls, Is.Zero, "The opening press must not invoke its replacement.");
        Assert.That(f.PauseCalls, Is.Zero);
        Assert.That(gatedCalls, Is.Zero);
        Assert.That(priorAuthority.IsCurrent, Is.False);
        Assert.That(successorCaptured, Is.True);
        Assert.That(successorAuthority.IsCurrent, Is.True);
        f.Release();
        f.Press(Key.Escape);
        Assert.That(nextCalls, Is.EqualTo(1), "A fresh gesture reaches the replacement after neutral.");
        Assert.That(gatedCalls, Is.Zero);
      }
    }


    [Test]
    public void AuthorityRejectsForeignIdentityAndRetiresWhenBindingChanges()
    {
      using var f = new Fixture();
      using var gateway = new InputGatedActionGateway(f.Source);
      using var subscription = gateway.Subscribe(f.SourcePause, _ => { });
      using var lease = f.Register(f.SourcePause, true, () => f.BackCalls++);
      var back = f.Source.ResolveRuntimeAction(f.Authored.FindAction("UI/Cancel", true));
      var pause = f.Source.ResolveRuntimeAction(f.SourcePause);
      var foreign = InputActionAsset.FromJson(f.Authored.ToJson());
      try
      {
        var foreignPause = foreign.FindAction(f.SourcePause.id);
        Assert.That(foreignPause, Is.Not.Null);
        Assert.That(foreignPause.id, Is.EqualTo(pause.id));
        Assert.That(f.Source.ResolveRuntimeAction(foreignPause), Is.SameAs(foreignPause));
        Assert.That(gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
          pause, pause.bindings[0].id, out var authority), Is.True);
        Assert.That(authority.IsCurrent, Is.True);
        Assert.That(gateway.TryCaptureAuthority(lease, back, back.bindings[0].id,
          foreignPause, foreignPause.bindings[0].id, out _), Is.False);
        f.Press(Key.Escape);
        Assert.That(f.RuntimeBackCallbacks, Is.EqualTo(1));
        Assert.That(f.RuntimePauseCallbacks, Is.EqualTo(1));
        Assert.That(f.BackCalls, Is.EqualTo(1));
        Assert.That(f.PauseCalls, Is.Zero);
        f.Release();
        pause.ApplyBindingOverride(0, "<Keyboard>/r");
        Assert.That(authority.IsCurrent, Is.False, "A changed binding retires the prior gate authority.");
        pause.RemoveBindingOverride(0);
        Assert.That(authority.IsCurrent, Is.False, "Restoring the old binding cannot revive stale authority.");
      }
      finally { Object.DestroyImmediate(foreign); }
    }


    private sealed class SharingDeclaration : IDisposable
    {
      private readonly InputCoexistenceCatalog catalog;
      private readonly InputActionReference back, pause;
      public AuthoredInputConflictPolicy Policy { get; }
      public SharingDeclaration(Fixture f)
      {
        catalog = ScriptableObject.CreateInstance<InputCoexistenceCatalog>();
        back = InputActionReference.Create(f.Authored.FindAction("UI/Cancel", true));
        pause = InputActionReference.Create(f.SourcePause);
        var serialized = new SerializedObject(catalog);
        var contexts = serialized.FindProperty("contexts");
        contexts.arraySize = 1;
        var context = contexts.GetArrayElementAtIndex(0);
        context.FindPropertyRelative("stableContextGuid").stringValue = Guid.NewGuid().ToString("D");
        var actions = context.FindPropertyRelative("actions");
        actions.arraySize = 2;
        actions.GetArrayElementAtIndex(0).objectReferenceValue = back;
        actions.GetArrayElementAtIndex(1).objectReferenceValue = pause;
        var pairs = serialized.FindProperty("ownedSharing");
        pairs.arraySize = 1;
        pairs.GetArrayElementAtIndex(0).FindPropertyRelative("ownerAction").objectReferenceValue = back;
        pairs.GetArrayElementAtIndex(0).FindPropertyRelative("gatedAction").objectReferenceValue = pause;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Policy = new AuthoredInputConflictPolicy(f.Source, catalog);
      }
      public void Dispose() { Object.DestroyImmediate(back); Object.DestroyImmediate(pause); Object.DestroyImmediate(catalog); }
    }


    private sealed class Fixture : IDisposable
    {
      private const string FeatureName = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldUpdates;
      private readonly Keyboard oldKeyboard;
      private readonly List<IDisposable> leases = new List<IDisposable>();
      private Keyboard keyboard;
      private Gamepad gamepad, oldGamepad;
      private InputActionReference reference;
      private ContextualInputCoordinator coordinator;
      public InputActionAsset Authored { get; private set; }
      public InputAction SourcePause { get; private set; }
      public InputAction SourceUiPause { get; private set; }
      public InputService Source { get; private set; }
      public ContextualInputCoordinator Coordinator => coordinator;
      public int RuntimeBackCallbacks { get; private set; }
      public int RuntimePauseCallbacks { get; private set; }
      public int RuntimeUiPauseCallbacks { get; private set; }
      public List<string> CallbackOrder { get; } = new List<string>();
      public int BackCalls;
      public int PauseCalls;
      public int UiPauseCalls;
      public bool ConflictGateAvailable;

      public Fixture(bool pauseMapFirst = false, bool includeSharedPause = true)
      {
        oldMode = settings.updateMode;
        oldBackground = settings.backgroundBehavior;
        oldKeyboard = Keyboard.current;
        oldGamepad = Gamepad.current;
        var feature = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(feature, Is.Not.Null);
        oldUpdates = (bool)feature.Invoke(settings, new object[] { FeatureName });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(FeatureName, true);
          keyboard = InputSystem.AddDevice<Keyboard>();
          gamepad = InputSystem.AddDevice<Gamepad>();
          Authored = ScriptableObject.CreateInstance<InputActionAsset>();
          InputActionMap shared, ui;
          if (pauseMapFirst) { shared = Authored.AddActionMap("Shared"); ui = Authored.AddActionMap("UI"); }
          else { ui = Authored.AddActionMap("UI"); shared = Authored.AddActionMap("Shared"); }
          var back = ui.AddAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
          back.AddBinding("<Gamepad>/buttonEast");
          if (includeSharedPause)
          {
            SourcePause = shared.AddAction("Pause", InputActionType.Button, "<Keyboard>/escape");
            SourcePause.AddBinding("<Keyboard>/p");
            _ = SourcePause.id;
          }
          SourceUiPause = ui.AddAction("Pause", InputActionType.Button, "<Keyboard>/escape");
          SourceUiPause.AddBinding("<Gamepad>/start");
          _ = back.id; _ = SourceUiPause.id;
          Source = new InputService();
          Source.Initialize(Authored);
          Source.RuntimeActions.devices = new InputDevice[] { keyboard, gamepad };
          Source.ResolveRuntimeAction(back).performed += _ => { RuntimeBackCallbacks++; CallbackOrder.Add("Back"); };
          if (SourcePause != null)
            Source.ResolveRuntimeAction(SourcePause).performed += _ => { RuntimePauseCallbacks++; CallbackOrder.Add("Pause"); };
          Source.ResolveRuntimeAction(SourceUiPause).performed += context =>
          {
            RuntimeUiPauseCallbacks++;
            var property = typeof(InputOwnershipService).GetProperty("Conflicts");
            var boundary = property?.GetValue(Source.Ownership);
            var gate = boundary?.GetType().GetMethod("IsConsumed", new[] { typeof(InputAction), typeof(InputControl) });
            ConflictGateAvailable = gate != null;
            if (gate == null || !(bool)gate.Invoke(boundary, new object[] { context.action, context.control })) UiPauseCalls++;
          };
          Source.OnPausePressed += OnPause;
          Source.Enable();
          coordinator = new ContextualInputCoordinator(Source);
          Release();
        }
        catch { Dispose(); throw; }
      }

      public IInputContextLease Register(InputAction conflict, bool available, Action handler)
        => RegisterCore(new InputActionConflict(conflict), available, handler);
      public IInputContextLease RegisterBoth(bool available, Action handler)
        => RegisterCore(new[] { new InputActionConflict(SourcePause), new InputActionConflict(SourceUiPause) }, available, handler);
      public IInputContextLease RegisterUiPause(Action handler)
        => RegisterCore(new[] { new InputActionConflict(SourceUiPause) }, true, handler);
      public IInputContextLease RegisterReference(InputAction authoredConflict, Action handler)
      {
        reference = InputActionReference.Create(authoredConflict);
        return RegisterCore(new InputActionConflict(reference), true, handler);
      }
      private IInputContextLease RegisterCore(InputActionConflict conflict, bool available, Action handler)
        => RegisterCore(new[] { conflict }, available, handler);
      private IInputContextLease RegisterCore(IReadOnlyList<InputActionConflict> conflicts, bool available, Action handler)
      {
        var back = Authored.FindAction("UI/Cancel", true);
        var command = InputCommand.Create<object>(new InputCommandId(Guid.NewGuid()), this,
          new InputCommandState(true, available), (target, origin, token) =>
          { handler(); return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), back, command, conflicts);
        var lease = coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        leases.Add(lease);
        return lease;
      }
      private void OnPause() => PauseCalls++;
      public void Press(Key key) { InputSystem.QueueStateEvent(keyboard, new KeyboardState(key)); InputSystem.Update(); }
      public void PressStart() { InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.Start)); InputSystem.Update(); }
      public void Release() { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update(); }
      public void Dispose()
      {
        foreach (var lease in leases) lease?.Dispose();
        coordinator?.Dispose();
        if (Source != null) { Source.OnPausePressed -= OnPause; Source.Dispose(); }
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (gamepad != null && gamepad.added) InputSystem.RemoveDevice(gamepad);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        if (oldGamepad != null && oldGamepad.added) oldGamepad.MakeCurrent();
        settings.SetInternalFeatureFlag(FeatureName, oldUpdates);
        settings.backgroundBehavior = oldBackground;
        settings.updateMode = oldMode;
        if (reference != null) Object.DestroyImmediate(reference);
        if (Authored != null) Object.DestroyImmediate(Authored);
      }
    }
  }
}
