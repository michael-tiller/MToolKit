using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputOwnershipModeAuthorityTests
  {
    [Test]
    public void ExternallyEnabledIneligibleActionRemainsDisabledUntilItsModeIsEligible()
    {
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      using var ownership = new InputOwnershipService();
      try
      {
        var map = asset.AddActionMap("Colony");
        var center = map.AddAction("Center", InputActionType.Button, "<Keyboard>/home");
        var deliberatelyDisabled = map.AddAction("Other", InputActionType.Button, "<Keyboard>/x");
        map.Enable();
        deliberatelyDisabled.Disable();
        ownership.TrackGameplayMap(map);
        ownership.SetDesiredMap(map, false);
        Assert.That(center.enabled, Is.False, "Precondition: Colony is ineligible.");
        Assert.That(deliberatelyDisabled.enabled, Is.False);

        // Models a legacy consumer enabling the exact tracked execution action.
        center.Enable();
        Assert.That(center.enabled, Is.False,
          "An external individual enable must not bypass the current map mode.");
        Assert.That(deliberatelyDisabled.enabled, Is.False);

        ownership.SetDesiredMap(map, true);
        Assert.That(center.enabled, Is.True, "Current mode makes the desired action eligible.");
        Assert.That(deliberatelyDisabled.enabled, Is.False,
          "Mode restoration preserves a separately disabled action.");
        ownership.SetDesiredMap(map, false);
        Assert.That(center.enabled, Is.False);
      }
      finally { ownership.Dispose(); asset.Disable(); Object.DestroyImmediate(asset); }
    }

    [Test]
    public void ModeChangeDuringModalAppliesCurrentModeAfterReleaseWithoutRestoringOldMode()
    {
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      using var ownership = new InputOwnershipService();
      try
      {
        var colony = asset.AddActionMap("Colony");
        var colonyAction = colony.AddAction("ColonyAction", InputActionType.Button, "<Keyboard>/q");
        var arpg = asset.AddActionMap("ARPG");
        var arpgAction = arpg.AddAction("ArpgAction", InputActionType.Button, "<Keyboard>/e");
        var intentionallyDisabled = arpg.AddAction("Other", InputActionType.Button, "<Keyboard>/x");
        colony.Enable();
        arpg.Enable();
        intentionallyDisabled.Disable();
        ownership.TrackGameplayMap(colony);
        ownership.TrackGameplayMap(arpg);
        ownership.SetDesiredMap(arpg, false);
        Assert.That(colonyAction.enabled, Is.True);
        Assert.That(arpgAction.enabled, Is.False);
        using (ownership.AcquireModal())
        {
          ownership.SetDesiredMap(colony, false);
          ownership.SetDesiredMap(arpg, true);
          colonyAction.Enable();
          Assert.That(colonyAction.enabled, Is.False, "An ineligible action stays suppressed inside a modal.");
          Assert.That(arpgAction.enabled, Is.False);
        }
        Assert.That(colonyAction.enabled, Is.False, "Closing must not restore the obsolete Colony mode.");
        Assert.That(arpgAction.enabled, Is.True, "The desired current ARPG mode is applied.");
        Assert.That(intentionallyDisabled.enabled, Is.False);
      }
      finally { ownership.Dispose(); asset.Disable(); Object.DestroyImmediate(asset); }
    }
  }
}
