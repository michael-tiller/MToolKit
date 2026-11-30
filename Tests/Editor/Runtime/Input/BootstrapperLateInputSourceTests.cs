using System;
using System.Reflection;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Installer;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Bootstrapper = MToolKit.Runtime.Bootstrapper.Bootstrapper;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  // Isolated component/virtual-device checks. They do not prove production scene startup ordering.
  public sealed class BootstrapperLateInputSourceTests
  {
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void PublishedInitializedSourceReachesScopedObserver()
    {
      using var fixture = new Fixture();
      IInputActionSource observed = null;
      using var subscription = InputActionSourceAvailability.Observe(value => observed = value);
      InputActionSourceAvailability.Publish(fixture.Source);
      Assert.That(observed, Is.SameAs(fixture.Source), "The source-ready signal must deliver the actual initialized execution source.");
      InputActionSourceAvailability.Retire(fixture.Source);
    }

    [Test]
    public void LateObserverGetsCurrentSourceAndDisposalStopsNotifications()
    {
      using var fixture = new Fixture();
      InputActionSourceAvailability.Publish(fixture.Source);
      IInputActionSource observed = null;
      int deliveries = 0;
      try
      {
        var subscription = InputActionSourceAvailability.Observe(value => { observed = value; deliveries++; });
        Assert.That(observed, Is.SameAs(fixture.Source), "Subscription must atomically receive the already published source.");
        Assert.That(deliveries, Is.EqualTo(1));
        subscription.Dispose(); subscription.Dispose();
        InputActionSourceAvailability.Retire(fixture.Source);
        Assert.That(deliveries, Is.EqualTo(1), "A retired observer must never receive a later source transition.");
      }
      finally { InputActionSourceAvailability.Retire(fixture.Source); }
    }

    [Test]
    public void LateMatchingSourceMovesActualComponentToExecutionAction()
    {
      using var fixture = new Fixture();
      var old = fixture.Authored.FindAction("UI/AnyKey", true);
      Assert.That(fixture.CurrentAction, Is.SameAs(old));
      Assert.That(old.enabled, Is.True, "Precondition: startup really bound the standalone authored action.");
      Notify(fixture.Component, fixture.Source);
      Assert.That(fixture.CurrentAction, Is.SameAs(fixture.Runtime),
        "A delivered late matching source must transfer the real Bootstrapper subscription.");
      Assert.That(old.enabled, Is.False, "Transfer retires the old standalone lease.");
      Assert.That(fixture.Runtime.enabled, Is.True);
    }

    [Test]
    public void ActualPublicationTransfersComponentAndSourceRetirementRestoresStandalone()
    {
      using var fixture = new Fixture();
      var old = fixture.Authored.FindAction("UI/AnyKey", true);
      Assert.That(fixture.CurrentAction, Is.SameAs(old));
      InputActionSourceAvailability.Publish(fixture.Source);
      Assert.That(fixture.CurrentAction, Is.SameAs(fixture.Runtime), "The component's scoped subscription must receive real publication.");
      fixture.Source.Dispose();
      Assert.That(fixture.CurrentAction, Is.SameAs(old), "Source disposal retires the execution action before destruction.");
      Assert.That(old.enabled, Is.True);
    }

    [Test]
    public void ExplicitlyRetiredComponentIgnoresLaterRealPublication()
    {
      using var fixture = new Fixture();
      var old = fixture.Authored.FindAction("UI/AnyKey", true);
      Assert.That(old.enabled, Is.True);
      fixture.RetireAndDestroyComponent();
      Assert.That(old.enabled, Is.False, "Explicit OnDestroy retires the standalone owner.");
      InputActionSourceAvailability.Publish(fixture.Source);
      try { Assert.That(fixture.Runtime.enabled, Is.False, "A destroyed component cannot acquire a late execution lease."); }
      finally { InputActionSourceAvailability.Retire(fixture.Source); }
    }

    [Test]
    public void DeliveredForeignSameGuidDoesNotChangeStandaloneAction()
    {
      using var fixture = new Fixture(foreign: true);
      var old = fixture.InputAsset.FindAction("UI/AnyKey", true);
      Assert.That(old.id, Is.EqualTo(fixture.Runtime.id));
      Assert.That(fixture.Source.ResolveRuntimeAction(old), Is.SameAs(old), "Precondition: the asset is foreign despite the matching GUID.");
      Assert.That(fixture.CurrentAction, Is.SameAs(old));
      Notify(fixture.Component, fixture.Source);
      Assert.That(fixture.CurrentAction, Is.SameAs(old), "An unrelated input asset must not be adopted.");
      Assert.That(old.enabled, Is.True);
      Assert.That(fixture.Runtime.enabled, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HeldInputCannotReplayAcrossLateSourceTransfer(bool runtimeInitiallyEnabled)
    {
      using var fixture = new Fixture();
      var old = fixture.Authored.FindAction("UI/AnyKey", true);
      int oldPresses = 0;
      old.performed += _ => oldPresses++;
      if (runtimeInitiallyEnabled) fixture.Runtime.Enable();
      fixture.Ready = true; // Suppress real scene-start work while proving the old action's physical callback.
      fixture.Press();
      Assert.That(oldPresses, Is.EqualTo(1), "A real old-action callback establishes an active held gesture.");
      Assert.That(old.IsPressed(), Is.True);
      fixture.Ready = false;
      Notify(fixture.Component, fixture.Source);
      Assert.That(fixture.CurrentAction, Is.SameAs(fixture.Runtime), "Precondition for transition behavior: migration actually occurred.");
      InputSystem.Update();
      Assert.That(fixture.Ready, Is.False, "The held opening gesture must not replay on the new source.");
      fixture.Release();
      Assert.That(fixture.Ready, Is.False, "Neutral itself must not submit.");
      fixture.Press();
      Assert.That(fixture.Ready, Is.True, "A real neutral edge and fresh key press rearm the component.");
    }

    private static void Notify(Bootstrapper component, InputService source)
    {
      var method = typeof(Bootstrapper).GetMethod("OnInputSourceAvailable", Private);
      Assert.That(method, Is.Not.Null);
      method.Invoke(component, new object[] { source });
    }

    private sealed class Fixture : IDisposable
    {
      private const string Feature = "RUN_PLAYER_UPDATES_IN_EDIT_MODE";
      private readonly InputSettings settings;
      private readonly InputSettings.UpdateMode oldMode;
      private readonly InputSettings.BackgroundBehavior oldBackground;
      private readonly bool oldFeature;
      private readonly Keyboard oldKeyboard;
      private GameObject host;
      public readonly Keyboard Keyboard;
      public readonly InputActionAsset Authored, InputAsset;
      public readonly InputService Source;
      public readonly Bootstrapper Component;
      public readonly InputAction Runtime;

      public Fixture(bool foreign = false)
      {
        Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null, "Use an isolated Editor fixture.");
        Assert.That(GlobalInstaller.Instance, Is.Null, "The late-source fixture must start without an already published root.");
        settings = InputSystem.settings;
        oldMode = settings.updateMode; oldBackground = settings.backgroundBehavior; oldKeyboard = UnityEngine.InputSystem.Keyboard.current;
        var getFeature = typeof(InputSettings).GetMethod("IsFeatureEnabled", Private);
        Assert.That(getFeature, Is.Not.Null);
        oldFeature = (bool)getFeature.Invoke(settings, new object[] { Feature });
        try
        {
          settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
          settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
          settings.SetInternalFeatureFlag(Feature, true);
          Keyboard = InputSystem.AddDevice<Keyboard>();
          Authored = ScriptableObject.CreateInstance<InputActionAsset>();
          var action = Authored.AddActionMap("UI").AddAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
          _ = action.id;
          InputAsset = foreign ? InputActionAsset.FromJson(Authored.ToJson()) : Authored;
          Authored.devices = new InputDevice[] { Keyboard }; InputAsset.devices = new InputDevice[] { Keyboard };
          Source = new InputService(); Source.Initialize(Authored);
          Source.RuntimeActions.devices = new InputDevice[] { Keyboard };
          Runtime = Source.RuntimeActions.FindAction("UI/AnyKey", true);
          host = new GameObject("inactive late source bootstrap"); host.SetActive(false);
          Component = host.AddComponent<Bootstrapper>();
          typeof(Bootstrapper).GetField("inputActionAsset", Private).SetValue(Component, InputAsset);
          var text = new GameObject("text", typeof(RectTransform), typeof(TextMeshProUGUI)); text.transform.SetParent(host.transform);
          typeof(Bootstrapper).GetField("progressText", Private).SetValue(Component, text.GetComponent<TextMeshProUGUI>());
          var initialize = typeof(Bootstrapper).GetMethod("InitializeInputSystem", Private);
          Assert.That(initialize, Is.Not.Null);
          initialize.Invoke(Component, null);
        }
        catch { Dispose(); throw; }
      }
      public InputAction CurrentAction => (InputAction)typeof(Bootstrapper).GetField("anyKeyAction", Private).GetValue(Component);
      public bool Ready { get => (bool)typeof(Bootstrapper).GetField("userReadyToProceed", Private).GetValue(Component); set => typeof(Bootstrapper).GetField("userReadyToProceed", Private).SetValue(Component, value); }
      public void RetireAndDestroyComponent()
      {
        typeof(Bootstrapper).GetMethod("OnDestroy", Private).Invoke(Component, null);
        Object.DestroyImmediate(Component);
      }
      public void Press() { InputSystem.QueueStateEvent(Keyboard, new KeyboardState(Key.Space)); InputSystem.Update(); }
      public void Release() { InputSystem.QueueStateEvent(Keyboard, new KeyboardState()); InputSystem.Update(); }
      public void Dispose()
      {
        if (Component != null) typeof(Bootstrapper).GetMethod("OnDestroy", Private).Invoke(Component, null);
        if (host != null) Object.DestroyImmediate(host);
        Source?.Dispose();
        if (InputAsset != null && !ReferenceEquals(InputAsset, Authored)) Object.DestroyImmediate(InputAsset);
        if (Authored != null) Object.DestroyImmediate(Authored);
        if (Keyboard != null && Keyboard.added) InputSystem.RemoveDevice(Keyboard);
        if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
        if (settings != null) { settings.SetInternalFeatureFlag(Feature, oldFeature); settings.backgroundBehavior = oldBackground; settings.updateMode = oldMode; }
      }
    }
  }
}
