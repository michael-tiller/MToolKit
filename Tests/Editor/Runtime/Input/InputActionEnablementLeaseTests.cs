using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputActionEnablementLeaseTests
  {
    [TestCase(false)]
    [TestCase(true)]
    public void OwnersReleaseIndependentlyAndPreserveCurrentDesiredState(bool initiallyEnabled)
    {
      using var action = new InputAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
      using var ownership = new InputOwnershipService();
      if (initiallyEnabled) action.Enable();
      var first = ownership.AcquireActionEnablement(action);
      Assert.That(action.enabled, Is.True, "The first real action owner must enable the action.");
      var second = ownership.AcquireActionEnablement(action);
      first.Dispose(); first.Dispose();
      Assert.That(action.enabled, Is.True, "A surviving lease owns the action.");
      ownership.SetDesiredAction(action, !initiallyEnabled);
      Assert.That(action.enabled, Is.True, "A live lease still needs the action.");
      second.Dispose();
      Assert.That(action.enabled, Is.EqualTo(!initiallyEnabled),
        "The last owner releases to the current desired state, not an initial snapshot.");
    }

    [Test]
    public void LiveLeaseRespectsModalSuppressionAndRestoresItsCurrentIntent()
    {
      using var action = new InputAction("Gameplay", InputActionType.Button, "<Keyboard>/q");
      using var ownership = new InputOwnershipService();
      ownership.TrackGameplayAction(action);
      using var enabled = ownership.AcquireActionEnablement(action);
      Assert.That(action.enabled, Is.True, "Precondition: the active lease enabled the action.");
      using (ownership.AcquireModal())
      {
        Assert.That(action.enabled, Is.False);
        ownership.SetDesiredAction(action, false);
      }
      Assert.That(action.enabled, Is.True, "The surviving enablement lease is restored after modal release.");
      enabled.Dispose();
      Assert.That(action.enabled, Is.False, "Retiring the last lease applies the current desired state.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisposingOwnerServiceRetiresOutstandingLeaseAndKeepsCurrentDesiredState(bool desiredAtDisposal)
    {
      using var action = new InputAction("AnyKey", InputActionType.Button, "<Keyboard>/space");
      var ownership = new InputOwnershipService();
      var lease = ownership.AcquireActionEnablement(action);
      try
      {
        Assert.That(action.enabled, Is.True, "The outstanding lease must really enable the action.");
        ownership.SetDesiredAction(action, desiredAtDisposal);
        ownership.Dispose();
        Assert.That(action.enabled, Is.EqualTo(desiredAtDisposal),
          "Disposing the ownership service retires its leases and applies the last desired state.");
        Assert.DoesNotThrow(() => lease.Dispose(), "A late component teardown remains idempotent.");
        Assert.That(action.enabled, Is.EqualTo(desiredAtDisposal));
      }
      finally { lease.Dispose(); ownership.Dispose(); }
    }

    [Test]
    public void CurrentModeStillConstrainsALiveEnablementLease()
    {
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      using var ownership = new InputOwnershipService();
      try
      {
        var map = asset.AddActionMap("Colony");
        var action = map.AddAction("Action", InputActionType.Button, "<Keyboard>/q");
        ownership.TrackGameplayMap(map);
        ownership.SetDesiredMap(map, false);
        using var lease = ownership.AcquireActionEnablement(action);
        Assert.That(action.enabled, Is.False, "An ineligible mode blocks an enablement lease.");
        ownership.SetDesiredMap(map, true);
        Assert.That(action.enabled, Is.True, "The live lease becomes eligible when the mode changes.");
        ownership.SetDesiredMap(map, false);
        Assert.That(action.enabled, Is.False);
      }
      finally { ownership.Dispose(); asset.Disable(); Object.DestroyImmediate(asset); }
    }
  }
}
