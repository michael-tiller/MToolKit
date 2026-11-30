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
  public sealed class ContextualCaptureOwnershipTests
  {
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureBlocksBackAndQuarantinesTheGestureUntilNeutral(bool completeInsideActionCallback)
    {
      using var fixture = new Fixture();
      fixture.RegisterPress();
      var capture = fixture.Source.Ownership.AcquireCapture(fixture.CaptureAction);
      try
      {
        Assert.That(fixture.Source.Ownership.IsCapturing, Is.True);
        if (completeInsideActionCallback) fixture.BeforeCoordinatorCallback = () => { capture.Dispose(); capture = null; };
        fixture.Press();
        Assert.That(fixture.RawCallbacks, Is.EqualTo(1), "The real execution action must receive the physical gesture.");
        Assert.That(fixture.Calls, Is.Zero, "Capture or its same-update completion must own the gesture.");
        capture?.Dispose(); capture = null;
        Assert.That(fixture.Source.Ownership.IsCapturing, Is.False);
        fixture.Press();
        Assert.That(fixture.Calls, Is.Zero, "A still-held capture gesture cannot replay into the exposed owner.");
        fixture.Release(); fixture.Press();
        Assert.That(fixture.Calls, Is.EqualTo(1), "A fresh gesture after neutral reaches the active owner.");
      }
      finally { capture?.Dispose(); }
    }

    [Test]
    public void CaptureCancelsAnActiveReleaseGestureWithoutCommitting()
    {
      using var fixture = new Fixture();
      fixture.RegisterRelease();
      fixture.Press();
      Assert.That(fixture.RawCallbacks, Is.EqualTo(1));
      Assert.That(fixture.Calls, Is.Zero);
      using (fixture.Source.Ownership.AcquireCapture(fixture.CaptureAction)) fixture.Release();
      Assert.That(fixture.Calls, Is.Zero, "Capture interruption must not be interpreted as a release commit.");
      fixture.Press(); fixture.Release();
      Assert.That(fixture.Calls, Is.EqualTo(1), "A fresh release gesture remains available after capture.");
    }

    [Test]
    public void CaptureRejectsDirectCommandInvocationWithoutRetiringItsOwner()
    {
      using var fixture = new Fixture();
      fixture.RegisterPress();
      using (fixture.Source.Ownership.AcquireCapture(fixture.CaptureAction))
      {
        var result = fixture.Coordinator.TryInvokeAsync(fixture.Lease, fixture.Command, InputCommandOrigin.Pointer)
          .GetAwaiter().GetResult();
        Assert.That(result, Is.EqualTo(InputInvocationResult.NotOwned));
        Assert.That(fixture.Calls, Is.Zero);
        Assert.That(fixture.Lease.IsActive, Is.True);
      }
      Assert.That(fixture.Coordinator.TryInvokeAsync(fixture.Lease, fixture.Command, InputCommandOrigin.Pointer)
        .GetAwaiter().GetResult(), Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(fixture.Calls, Is.EqualTo(1));
    }

    private sealed class Fixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings = InputSystem.settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldUpdates;
      private readonly Keyboard oldKeyboard;
      private InputActionAsset authored;
      private Keyboard keyboard;
      private InputAction action;
      private InputReleaseCommitActivation release;
      public InputService Source { get; private set; }
      public ContextualInputCoordinator Coordinator { get; private set; }
      public IInputContextLease Lease { get; private set; }
      public InputAction CaptureAction { get; private set; }
      public InputCommandId Command { get; } = new InputCommandId(Guid.NewGuid());
      public int RawCallbacks { get; private set; }
      public int Calls { get; private set; }
      public Action BeforeCoordinatorCallback { get; set; }

      public Fixture()
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Do not modify a live PlayerInput.");
        var query = typeof(InputSettings).GetMethod("IsFeatureEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(query, Is.Not.Null);
        oldMode = settings.updateMode; oldBackground = settings.backgroundBehavior;
        oldUpdates = (bool)query.Invoke(settings, new object[] { Feature }); oldKeyboard = Keyboard.current;
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(Feature, true);
          keyboard = InputSystem.AddDevice<Keyboard>();
          authored = ScriptableObject.CreateInstance<InputActionAsset>();
          var ui = authored.AddActionMap("UI");
          var back = ui.AddAction("Cancel", InputActionType.Button, "<Keyboard>/q");
          var gameplay = authored.AddActionMap("Colony");
          var rebind = gameplay.AddAction("Select", InputActionType.Button, "<Keyboard>/z");
          Source = new InputService(); Source.Initialize(authored);
          Source.RuntimeActions.devices = new InputDevice[] { keyboard };
          action = Source.ResolveRuntimeAction(back); CaptureAction = Source.ResolveRuntimeAction(rebind);
          action.performed += ObserveRaw; action.Enable();
          Coordinator = new ContextualInputCoordinator(Source);
          InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
        }
        catch { Dispose(); throw; }
      }

      private void ObserveRaw(InputAction.CallbackContext context)
      { RawCallbacks++; var callback = BeforeCoordinatorCallback; BeforeCoordinatorCallback = null; callback?.Invoke(); }
      private InputCommand CreateCommand() => InputCommand.Create<object>(Command, this, new InputCommandState(true, true),
        (_, __, ___) => { Calls++; return UniTask.FromResult(InputInvocationResult.Invoked); });
      public void RegisterPress()
      {
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, CreateCommand());
        Lease = Coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()), 1, false, true, new[] { claim }));
      }
      public void RegisterRelease()
      {
        release = ScriptableObject.CreateInstance<InputReleaseCommitActivation>();
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, CreateCommand(), new InputGestureId(Guid.NewGuid()), release);
        Lease = Coordinator.Register(new InputContextSpec(this, new InputContextId(Guid.NewGuid()), 1, false, true, new[] { claim }));
      }
      public void Press() { InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q)); InputSystem.Update(); }
      public void Release() { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update(); }
      public void Dispose()
      {
        Lease?.Dispose(); Coordinator?.Dispose();
        if (action != null) action.performed -= ObserveRaw;
        Source?.Dispose();
        if (release != null) Object.DestroyImmediate(release);
        if (authored != null) Object.DestroyImmediate(authored);
        if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        settings.SetInternalFeatureFlag(Feature, oldUpdates); settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode;
      }
    }
  }
}
