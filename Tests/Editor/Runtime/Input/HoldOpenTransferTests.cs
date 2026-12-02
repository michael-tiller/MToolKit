using System;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class HoldOpenTransferTests
  {
    [TestCase(false, false, InputCommandOrigin.Pointer)]
    [TestCase(false, true, InputCommandOrigin.Pointer)]
    [TestCase(true, false, InputCommandOrigin.Touch)]
    [TestCase(true, true, InputCommandOrigin.Touch)]
    public void PointerAndTouchTransferPreserveOrigin(bool touch, bool cancel, InputCommandOrigin expected)
    {
      using var f = new PointerTransferFixture(touch);
      f.Press();
      Assert.That(f.Accepted, Is.True, "A real pointer gesture must transfer to the destination.");
      Assert.That(f.OpenOrigin, Is.EqualTo(expected));
      if (cancel) InputSystem.DisableDevice(f.Device);
      else f.Release();
      Assert.That(f.Completed, Is.EqualTo(1));
      Assert.That(f.WasCancelled, Is.EqualTo(cancel));
      Assert.That(f.CompletionOrigin, Is.EqualTo(expected));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PointerAndTouchTransferExposeTheExactOpeningControl(bool touch, bool cancel)
    {
      using var f = new PointerTransferFixture(touch);
      f.Press();
      Assert.That(f.Accepted, Is.True);
      Assert.That(f.OpenControl, Is.Not.Null, "A physical opener must expose its triggering control.");
      Assert.That(f.OpenControl.device, Is.SameAs(f.Device));
      if (cancel) InputSystem.DisableDevice(f.Device); else f.Release();
      Assert.That(f.Completed, Is.EqualTo(1));
      Assert.That(f.CompletionControl, Is.SameAs(f.OpenControl), "A transferred gesture must retain the same physical source.");
    }

    private sealed class PointerTransferFixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldUpdates, touch;
      private readonly Mouse oldMouse;
      private readonly Touchscreen oldTouch;
      private InputActionAsset asset;
      private InputService source;
      private ContextualInputCoordinator coordinator;
      private IInputContextLease opener, destination;
      private InputPressActivation press;
      public InputDevice Device { get; private set; }
      public bool Accepted, WasCancelled;
      public int Completed;
      public InputCommandOrigin OpenOrigin, CompletionOrigin;
      public InputControl OpenControl, CompletionControl;

      public PointerTransferFixture(bool touch)
      {
        this.touch = touch;
        oldMode = settings.updateMode; oldBackground = settings.backgroundBehavior;
        oldMouse = Mouse.current; oldTouch = Touchscreen.current;
        var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(query, Is.Not.Null);
        oldUpdates = (bool)query.Invoke(settings, new object[] { Feature });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(Feature, true);
          Device = touch ? (InputDevice)InputSystem.AddDevice<Touchscreen>() : InputSystem.AddDevice<Mouse>();
          asset = ScriptableObject.CreateInstance<InputActionAsset>();
          var map = asset.AddActionMap("PointerTransfer");
          var action = map.AddAction("Open", InputActionType.Button,
            touch ? "<Touchscreen>/primaryTouch/press" : "<Mouse>/leftButton");
          source = new InputService(); source.Initialize(asset);
          source.RuntimeActions.devices = new[] { Device }; source.Enable();
          coordinator = new ContextualInputCoordinator(source);
          var transfer = new InputGestureTransferCoordinator(coordinator);
          var owner = new object(); var nextOwner = new object();
          var gesture = new InputGestureId(Guid.NewGuid());
          var release = new InputCommandId(Guid.NewGuid()); var cancel = new InputCommandId(Guid.NewGuid());
          InputCommand Completion(InputCommandId id, bool cancelled) => InputCommand.CreateWithContext(id, nextOwner,
            new InputCommandState(true, true), (_, context, __) =>
            { Completed++; WasCancelled = cancelled; CompletionOrigin = context.Origin; CompletionControl = context.Control; return UniTask.FromResult(InputInvocationResult.Invoked); });
          var openCommand = InputCommand.CreateWithContext(new InputCommandId(Guid.NewGuid()), owner,
            new InputCommandState(true, true), (_, context, __) =>
            {
              OpenOrigin = context.Origin; OpenControl = context.Control;
              destination = coordinator.Register(new InputContextSpec(nextOwner, new InputContextId(Guid.NewGuid()),
                100, true, true, Array.Empty<InputContextClaim>(), directCommands: new[] { Completion(release, false), Completion(cancel, true) }));
              Accepted = transfer.TryTransfer(opener, gesture, destination, release, cancel);
              if (Accepted) opener.Dispose();
              return UniTask.FromResult(InputInvocationResult.Invoked);
            });
          press = ScriptableObject.CreateInstance<InputPressActivation>();
          var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, openCommand, gesture, press);
          opener = coordinator.Register(new InputContextSpec(owner, new InputContextId(Guid.NewGuid()),
            10, false, false, new[] { claim }));
        }
        catch { Dispose(); throw; }
      }

      public void Press()
      {
        if (touch) InputSystem.QueueStateEvent(Device, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = new Vector2(100, 100) });
        else InputSystem.QueueStateEvent(Device, new MouseState().WithButton(MouseButton.Left));
        InputSystem.Update();
      }
      public void Release()
      {
        if (touch) InputSystem.QueueStateEvent(Device, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = new Vector2(100, 100) });
        else InputSystem.QueueStateEvent(Device, new MouseState());
        InputSystem.Update();
      }
      public void Dispose()
      {
        destination?.Dispose(); opener?.Dispose(); coordinator?.Dispose(); source?.Dispose();
        if (Device != null && Device.added) InputSystem.RemoveDevice(Device);
        if (oldMouse != null && oldMouse.added) oldMouse.MakeCurrent();
        if (oldTouch != null && oldTouch.added) oldTouch.MakeCurrent();
        settings.SetInternalFeatureFlag(Feature, oldUpdates); settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
        if (press != null) Object.DestroyImmediate(press);
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OpeningGestureTransfersReleaseWithoutReplayingToNewOwner(bool openerFirst)
    {
      using var f = new Fixture(openerFirst);
      f.Press();
      Assert.That(f.OpenCallbacks, Is.EqualTo(1), "The runtime opening action must perform.");
      Assert.That(f.GameplayCallbacks, Is.EqualTo(1), "The competing physical action must also perform.");
      Assert.That(f.OpenCalls, Is.EqualTo(1));
      Assert.That(f.FirstItemCalls, Is.Zero, "The opening press cannot activate the newly opened view.");
      Assert.That(f.GameplayCalls, Is.Zero, "The covered lower context cannot receive the opening press.");
      Assert.That(f.TransferAccepted, Is.True, "The active authored gesture must transfer to its destination.");
      Assert.That(f.SecondTransferAccepted, Is.False, "One physical gesture cannot be transferred twice.");
      Assert.That(f.ReleaseCalls, Is.Zero);
      f.Release();
      Assert.That(f.ReleaseCalls, Is.EqualTo(1), "Only a physical release commits the transferred gesture.");
      Assert.That(f.CancelCalls, Is.Zero);
      f.Press();
      Assert.That(f.FirstItemCalls, Is.EqualTo(1), "A fresh press after neutral reaches the new owner.");
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void DisabledDeviceCancelsTransferredHoldWithoutReleaseCommit()
    {
      using var f = new Fixture(false);
      f.Press();
      Assert.That(f.OpenCallbacks, Is.EqualTo(1));
      Assert.That(f.GameplayCallbacks, Is.EqualTo(1));
      Assert.That(f.OpenCalls, Is.EqualTo(1));
      Assert.That(f.TransferAccepted, Is.True, "The opening gesture must transfer before testing cancellation.");
      InputSystem.DisableDevice(f.Keyboard);
      Assert.That(f.Keyboard.enabled, Is.False);
      Assert.That(f.ReleaseCalls, Is.Zero, "Device disable is cancellation, not a physical release.");
      Assert.That(f.CancelCalls, Is.EqualTo(1));
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void DisabledOpeningActionCancelsTransferredHoldWithoutReleaseCommit()
    {
      using var f = new Fixture(false);
      f.Press();
      Assert.That(f.OpenCallbacks, Is.EqualTo(1), "SETUP: the execution action must receive the opening press.");
      Assert.That(f.TransferAccepted, Is.True, "SETUP: the held opening gesture must transfer.");
      Assert.That(f.Keyboard.eKey.isPressed, Is.True, "SETUP: the real virtual control must remain held.");
      Assert.That(f.DisableOpeningAction(), Is.True, "SETUP: the actual opening execution action must become disabled.");
      Assert.That(f.Keyboard.eKey.isPressed, Is.True, "SETUP: disabling the action must not be a physical release.");
      f.Release();
      Assert.That(f.Keyboard.eKey.isPressed, Is.False, "SETUP: a real neutral state must reach the virtual device.");
      Assert.That(f.ReleaseCalls, Is.Zero, "A later neutral state cannot commit an interrupted transfer.");
      Assert.That(f.CancelCalls, Is.EqualTo(1), "The destination receives one cancellation for the disabled opening action.");
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void OpeningActionDisabledBeforeHandoffCannotTransferOrCommit()
    {
      using var f = new Fixture(false, disableBeforeHandoff: true);
      f.Press();
      Assert.That(f.OpenCallbacks, Is.EqualTo(1), "SETUP: the runtime opening action must perform.");
      Assert.That(f.OpenCalls, Is.EqualTo(1), "SETUP: the opening command must run.");
      Assert.That(f.ActionEnabledBeforeHandoffDisable, Is.True, "SETUP: the actual opening action was enabled before interruption.");
      Assert.That(f.HeldBeforeHandoffDisable, Is.True, "SETUP: the real opening control was held before interruption.");
      Assert.That(f.ActionDisabledBeforeHandoff, Is.True, "SETUP: the actual opening action was disabled before handoff.");
      Assert.That(f.HeldAfterHandoffDisable, Is.True, "SETUP: action disable did not release the real control.");
      bool accepted = f.TransferAccepted;
      bool acceptedAgain = f.SecondTransferAccepted;
      f.Release();
      Assert.That(f.Keyboard.eKey.isPressed, Is.False, "SETUP: a real neutral event reached the virtual keyboard.");
      Assert.That(accepted, Is.False, "A gesture independently cancelled before the handoff cannot transfer.");
      Assert.That(acceptedAgain, Is.False, "Retrying cannot revive the cancelled opening gesture.");
      Assert.That(f.ReleaseCalls, Is.Zero, "The later physical neutral event cannot commit the cancelled opening gesture.");
      Assert.That(f.CancelCalls, Is.Zero);
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void ReplacingDestinationWhileHeldDoesNotCommitToNewGeneration()
    {
      using var f = new Fixture(false);
      f.Press();
      Assert.That(f.TransferAccepted, Is.True, "SETUP: the opening hold must transfer before replacement.");
      Assert.That(f.ReplaceDestination(out var error), Is.True, "SETUP: replace the destination while the opening control is held: " + error);
      f.Release();
      Assert.That(f.ReleaseCalls, Is.Zero, "The old hold cannot commit into a replacement generation.");
      Assert.That(f.CancelCalls, Is.Zero, "An invalidated generation cannot invoke a new cancellation command.");
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
      f.Press();
      Assert.That(f.FirstItemCalls, Is.EqualTo(1), "A fresh press after neutral reaches the replacement owner.");
    }

    [Test]
    public void DestinationModalMaySuppressOpeningGameplayActionAndStillTransfer()
    {
      using var f = new Fixture(false, trackOpener: true);
      f.Press();
      Assert.That(f.OpenCalls, Is.EqualTo(1));
      Assert.That(f.ActionDisabledByDestinationModal, Is.True,
        "The destination modal must actually suppress the held runtime action.");
      Assert.That(f.TransferAccepted, Is.True);
      f.Release();
      Assert.That(f.ReleaseCalls, Is.EqualTo(1));
      Assert.That(f.CancelCalls, Is.Zero);
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void ModalSuppressionCannotPermitHandoffAfterGameplayModeChanges()
    {
      using var f = new Fixture(false, trackOpener: true, retireModeBeforeHandoff: true);
      f.Press();
      Assert.That(f.OpenCalls, Is.EqualTo(1));
      Assert.That(f.ActionDisabledByDestinationModal, Is.True);
      Assert.That(f.TransferAccepted, Is.False);
      f.Release();
      Assert.That(f.ReleaseCalls, Is.Zero);
      Assert.That(f.CancelCalls, Is.Zero);
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    [Test]
    public void OpeningActionCannotTransferInsideItsCancellationCallback()
    {
      using var f = new Fixture(false, handoffDuringCancellation: true);
      f.Press();
      Assert.That(f.OpenCalls, Is.EqualTo(1));
      Assert.That(f.HandoffAttemptedWhileCancelling, Is.True,
        "The action must deliver its real cancellation before the held control is released.");
      Assert.That(f.TransferAccepted, Is.False, "The cancellation callback cannot hand off a held gesture.");
      f.Release();
      Assert.That(f.ReleaseCalls, Is.Zero);
      Assert.That(f.CancelCalls, Is.Zero);
      Assert.That(f.FirstItemCalls, Is.Zero);
      Assert.That(f.GameplayCalls, Is.Zero);
    }

    private sealed class Fixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldUpdates;
      private readonly Keyboard oldKeyboard;
      private InputActionAsset asset;
      private InputService source;
      private ContextualInputCoordinator coordinator;
      private InputGestureTransferCoordinator transfer;
      private IInputContextLease lower, opener, destination;
      private readonly object destinationOwner = new object();
      private InputPressActivation press;
      private InputAction open;
      private InputGestureId gesture;
      private InputCommandId release, cancel;
      public Keyboard Keyboard { get; private set; }
      public bool TransferAccepted;
      public bool SecondTransferAccepted;
      public bool ActionEnabledBeforeHandoffDisable, HeldBeforeHandoffDisable;
      public bool ActionDisabledBeforeHandoff, HeldAfterHandoffDisable;
      public bool ActionDisabledByDestinationModal;
      public bool HandoffAttemptedWhileCancelling;
      public int OpenCallbacks, GameplayCallbacks, OpenCalls, FirstItemCalls, GameplayCalls, ReleaseCalls, CancelCalls;

      public Fixture(bool openerFirst, bool disableBeforeHandoff = false,
        bool trackOpener = false, bool retireModeBeforeHandoff = false, bool handoffDuringCancellation = false)
      {
        oldMode = settings.updateMode; oldBackground = settings.backgroundBehavior; oldKeyboard = Keyboard.current;
        var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(query, Is.Not.Null);
        oldUpdates = (bool)query.Invoke(settings, new object[] { Feature });
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(Feature, true);
          Keyboard = InputSystem.AddDevice<Keyboard>();
          asset = ScriptableObject.CreateInstance<InputActionAsset>();
          var map = asset.AddActionMap("Player");
          InputAction gameplay;
          if (openerFirst)
          { open = map.AddAction("Open", InputActionType.Button, "<Keyboard>/e"); gameplay = map.AddAction("Gameplay", InputActionType.Button, "<Keyboard>/e"); }
          else
          { gameplay = map.AddAction("Gameplay", InputActionType.Button, "<Keyboard>/e"); open = map.AddAction("Open", InputActionType.Button, "<Keyboard>/e"); }
          source = new InputService(); source.Initialize(asset);
          source.RuntimeActions.devices = new InputDevice[] { Keyboard };
          source.ResolveRuntimeAction(open).performed += _ => OpenCallbacks++;
          source.ResolveRuntimeAction(gameplay).performed += _ => GameplayCallbacks++;
          source.Enable();
          if (trackOpener) source.Ownership.TrackGameplayMap(source.ResolveRuntimeAction(open).actionMap);
          coordinator = new ContextualInputCoordinator(source);
          transfer = new InputGestureTransferCoordinator(coordinator);
          gesture = new InputGestureId(Guid.NewGuid());
          release = new InputCommandId(Guid.NewGuid());
          cancel = new InputCommandId(Guid.NewGuid());
          var owner = new object();
          var lowerClaim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), gameplay,
            Command(new InputCommandId(Guid.NewGuid()), () => GameplayCalls++));
          lower = coordinator.Register(new InputContextSpec(new object(), new InputContextId(Guid.NewGuid()), 0, false, false, new[] { lowerClaim }));
          press = ScriptableObject.CreateInstance<InputPressActivation>();
          var openCommand = Command(new InputCommandId(Guid.NewGuid()), () =>
          {
            OpenCalls++;
            var runtimeOpeningAction = source.ResolveRuntimeAction(open);
            if (handoffDuringCancellation)
            {
              void OnCancelled(InputAction.CallbackContext context)
              {
                if (!context.canceled || !Keyboard.eKey.isPressed) return;
                HandoffAttemptedWhileCancelling = true;
                RegisterDestination(runtimeOpeningAction);
              }
              runtimeOpeningAction.canceled += OnCancelled;
              try { runtimeOpeningAction.Disable(); }
              finally { runtimeOpeningAction.canceled -= OnCancelled; }
              return;
            }
            if (disableBeforeHandoff)
            {
              var runtimeOpen = source.ResolveRuntimeAction(open);
              ActionEnabledBeforeHandoffDisable = runtimeOpen.enabled;
              HeldBeforeHandoffDisable = Keyboard.eKey.isPressed;
              runtimeOpen.Disable();
              ActionDisabledBeforeHandoff = !runtimeOpen.enabled;
              HeldAfterHandoffDisable = Keyboard.eKey.isPressed;
            }
            RegisterDestination(runtimeOpeningAction);
          });
          void RegisterDestination(InputAction runtimeOpeningAction)
          {
            var first = new InputContextClaim(new InputRoleId(Guid.NewGuid()), open,
              Command(new InputCommandId(Guid.NewGuid()), () => FirstItemCalls++));
            destination = coordinator.Register(new InputContextSpec(destinationOwner, new InputContextId(Guid.NewGuid()), 100, true, true,
              new[] { first }, directCommands: new[] { Command(release, () => ReleaseCalls++), Command(cancel, () => CancelCalls++) }));
            ActionDisabledByDestinationModal = !runtimeOpeningAction.enabled && Keyboard.eKey.isPressed;
            if (retireModeBeforeHandoff) source.Ownership.SetDesiredMap(runtimeOpeningAction.actionMap, false);
            TransferAccepted = transfer.TryTransfer(opener, gesture, destination, release, cancel);
            SecondTransferAccepted = transfer.TryTransfer(opener, gesture, destination, release, cancel);
            if (TransferAccepted) opener.Dispose();
          }
          var openClaim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), open, openCommand, gesture, press);
          opener = coordinator.Register(new InputContextSpec(owner, new InputContextId(Guid.NewGuid()), 10, false, false, new[] { openClaim }));
          Release();
        }
        catch { Dispose(); throw; }
      }

      private static InputCommand Command(InputCommandId id, Action invoke)
        => InputCommand.Create(id, invoke, new InputCommandState(true, true),
          (target, origin, token) => { target(); return UniTask.FromResult(InputInvocationResult.Invoked); });
      public void Press() { InputSystem.QueueStateEvent(Keyboard, new KeyboardState(Key.E)); InputSystem.Update(); }
      public void Release() { InputSystem.QueueStateEvent(Keyboard, new KeyboardState()); InputSystem.Update(); }
      public bool DisableOpeningAction()
      {
        var runtime = source.ResolveRuntimeAction(open);
        if (!runtime.enabled) return false;
        runtime.Disable();
        return !runtime.enabled;
      }
      public bool ReplaceDestination(out string error)
      {
        var first = new InputContextClaim(new InputRoleId(Guid.NewGuid()), open,
          Command(new InputCommandId(Guid.NewGuid()), () => FirstItemCalls++));
        var replacement = new InputContextSpec(destinationOwner, destination.Context, 100, true, true,
          new[] { first }, directCommands: new[] { Command(release, () => ReleaseCalls++), Command(cancel, () => CancelCalls++) });
        return destination.TryReplace(replacement, out error);
      }
      public void Dispose()
      {
        destination?.Dispose(); opener?.Dispose(); lower?.Dispose(); coordinator?.Dispose(); source?.Dispose();
        if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        settings.SetInternalFeatureFlag(Feature, oldUpdates); settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
        if (press != null) Object.DestroyImmediate(press);
        if (asset != null) Object.DestroyImmediate(asset);
      }
    }
  }
}
