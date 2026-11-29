using System;
using System.Reflection;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Bootstrapper = MToolKit.Runtime.Bootstrapper.Bootstrapper;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class BootstrapperInputOwnershipTests
  {
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void CanonicalReferenceUsesExecutionActionAndPreservesAuthoredAsset()
    {
      var authored = CreateAuthored();
      using var source = new InputService();
      GameObject host = null;
      try
      {
        source.Initialize(authored);
        var original = authored.FindAction("UI/AnyKey", true);
        var runtime = source.RuntimeActions.FindAction("UI/AnyKey", true);
        Assert.That(runtime, Is.Not.SameAs(original));
        host = new GameObject("inactive bootstrap execution source"); host.SetActive(false);
        var component = host.AddComponent<Bootstrapper>();
        SetAsset(component, authored);
        Initialize(component, source);
        Assert.That(CurrentAction(component), Is.SameAs(runtime));
        Assert.That(runtime.enabled, Is.True);
        Assert.That(original.enabled, Is.False, "The canonical authored action stays untouched.");
        Shutdown(component);
        Assert.That(runtime.enabled, Is.False);
        Assert.That(original.enabled, Is.False);
      }
      finally { if (host != null) Object.DestroyImmediate(host); source.Dispose(); Object.DestroyImmediate(authored); }
    }

    [Test]
    public void ForeignSameGuidRemainsForeignWhenAnExecutionSourceExists()
    {
      var authored = CreateAuthored();
      var foreign = InputActionAsset.FromJson(authored.ToJson());
      using var source = new InputService();
      GameObject host = null;
      try
      {
        source.Initialize(authored);
        var runtime = source.RuntimeActions.FindAction("UI/AnyKey", true);
        var foreignAction = foreign.FindAction("UI/AnyKey", true);
        Assert.That(foreignAction.id, Is.EqualTo(runtime.id));
        Assert.That(foreignAction, Is.Not.SameAs(runtime));
        host = new GameObject("inactive bootstrap foreign source"); host.SetActive(false);
        var component = host.AddComponent<Bootstrapper>();
        SetAsset(component, foreign);
        Initialize(component, source);
        Assert.That(CurrentAction(component), Is.SameAs(foreignAction));
        Assert.That(foreignAction.enabled, Is.True);
        Assert.That(runtime.enabled, Is.False, "The matching execution GUID is not adopted.");
        Shutdown(component);
        Assert.That(foreignAction.enabled, Is.False);
        Assert.That(runtime.enabled, Is.False);
      }
      finally { if (host != null) Object.DestroyImmediate(host); source.Dispose(); Object.DestroyImmediate(foreign); Object.DestroyImmediate(authored); }
    }

    [Test]
    public void DestroyingLiveComponentRetiresOnlyItsLeaseAndKeepsNewDesiredState()
    {
      var authored = CreateAuthored();
      using var source = new InputService();
      GameObject host = null;
      try
      {
        source.Initialize(authored);
        var runtime = source.RuntimeActions.FindAction("UI/AnyKey", true);
        host = new GameObject("active bootstrap teardown");
        var component = host.AddComponent<Bootstrapper>();
        SetAsset(component, authored);
        Initialize(component, source);
        Assert.That(runtime.enabled, Is.True, "The component lease enables its execution action.");
        source.Ownership.SetDesiredAction(runtime, true);
        Object.DestroyImmediate(host); host = null;
        Assert.That(runtime.enabled, Is.True, "A newer independent desired state survives real component destruction.");
        source.Ownership.SetDesiredAction(runtime, false);
        Assert.That(runtime.enabled, Is.False,
          "Real destruction must have retired the component lease, allowing the independent state to change.");
      }
      finally { if (host != null) Object.DestroyImmediate(host); source.Dispose(); Object.DestroyImmediate(authored); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StandaloneOwnersReleaseIndependentlyWithoutChangingTheirBaseline(bool initiallyEnabled)
    {
      var asset = CreateAuthored();
      GameObject firstHost = null, secondHost = null;
      try
      {
        var action = asset.FindAction("UI/AnyKey", true);
        if (initiallyEnabled) action.Enable();
        firstHost = new GameObject("first inactive standalone bootstrap"); firstHost.SetActive(false);
        secondHost = new GameObject("second inactive standalone bootstrap"); secondHost.SetActive(false);
        var first = firstHost.AddComponent<Bootstrapper>();
        var second = secondHost.AddComponent<Bootstrapper>();
        SetAsset(first, asset); SetAsset(second, asset);
        Initialize(first, null); Initialize(second, null);
        Assert.That(CurrentAction(first), Is.SameAs(action));
        Assert.That(CurrentAction(second), Is.SameAs(action));
        Assert.That(action.enabled, Is.True);
        Shutdown(first);
        Assert.That(action.enabled, Is.True, "The second owner remains active after the first retires.");
        Shutdown(second);
        Assert.That(action.enabled, Is.EqualTo(initiallyEnabled));
      }
      finally
      {
        if (firstHost != null) Object.DestroyImmediate(firstHost);
        if (secondHost != null) Object.DestroyImmediate(secondHost);
        asset.Disable(); Object.DestroyImmediate(asset);
      }
    }

    private static InputActionAsset CreateAuthored()
    {
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      var action = asset.AddActionMap("UI").AddAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
      _ = action.id;
      return asset;
    }

    private static void SetAsset(Bootstrapper component, InputActionAsset asset)
    {
      var field = typeof(Bootstrapper).GetField("inputActionAsset", Private);
      Assert.That(field, Is.Not.Null); field.SetValue(component, asset);
    }
    private static InputAction CurrentAction(Bootstrapper component)
      => (InputAction)typeof(Bootstrapper).GetField("anyKeyAction", Private).GetValue(component);
    private static void Initialize(Bootstrapper component, InputService source)
    {
      var method = typeof(Bootstrapper).GetMethod("InitializeInputWithSource", Private);
      Assert.That(method, Is.Not.Null); method.Invoke(component, new object[] { source });
    }
    private static void Shutdown(Bootstrapper component)
      => typeof(Bootstrapper).GetMethod("OnDestroy", Private).Invoke(component, null);
  }
}
