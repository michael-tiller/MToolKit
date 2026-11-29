using System;
using MToolKit.Runtime.Input;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputRebinderConflictPolicyLifetimeTests
  {
    [Test]
    public void DisposingOneScopePreservesRemainingOwnerAndLastDisposalRestoresConflicts()
    {
      using var first = new InputAction("First", InputActionType.Button, "<Keyboard>/q");
      using var second = new InputAction("Second", InputActionType.Button, "<Keyboard>/q");
      using var rebinder = new InputRebinderService();
      rebinder.RegisterAction(second);
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.True,
        "Without an ownership declaration the real competing binding conflicts.");
      var ownerA = rebinder.RegisterConflictPolicy(new Policy((_, _) => false));
      var ownerB = rebinder.RegisterConflictPolicy(new Policy((_, _) => false));
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.False);
      ownerA.Dispose();
      ownerA.Dispose();
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.False,
        "A different live owner retains its exclusion when the first scope is retired.");
      ownerB.Dispose();
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.True,
        "The final scope retirement returns to conservative conflict checking.");
    }

    [Test]
    public void CoactivePolicyCannotBeOverriddenByAnotherOwnerOrConstructorPolicy()
    {
      using var first = new InputAction("First", InputActionType.Button, "<Keyboard>/q");
      using var second = new InputAction("Second", InputActionType.Button, "<Keyboard>/q");
      using var rebinder = new InputRebinderService(null, new Policy((_, _) => false));
      rebinder.RegisterAction(second);
      using var exclusive = rebinder.RegisterConflictPolicy(new Policy((_, _) => false));
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.False);
      var unknownOrCoactive = rebinder.RegisterConflictPolicy(new Policy((_, _) => true));
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.True,
        "An active policy that cannot prove exclusivity must keep the conflict.");
      unknownOrCoactive.Dispose();
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.False,
        "Removing one restrictive owner leaves the other live policies in effect.");
    }

    [Test]
    public void ReentrantLeaseReplacementKeepsCurrentCheckConservativeAndNextCheckUsesReplacement()
    {
      using var first = new InputAction("First", InputActionType.Button, "<Keyboard>/q");
      using var second = new InputAction("Second", InputActionType.Button, "<Keyboard>/q");
      using var rebinder = new InputRebinderService();
      rebinder.RegisterAction(second);
      IDisposable retiring = null;
      IDisposable replacement = null;
      int calls = 0;
      retiring = rebinder.RegisterConflictPolicy(new Policy((_, _) =>
      {
        calls++;
        retiring.Dispose();
        replacement = rebinder.RegisterConflictPolicy(new Policy((__, ___) => false));
        return false;
      }));
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.True,
        "A lease swap during evaluation cannot authorize that same conflict check.");
      Assert.That(calls, Is.EqualTo(1), "The original policy actually ran and replaced itself.");
      Assert.That(replacement, Is.Not.Null);
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.False,
        "A subsequent check observes the still-live replacement scope.");
      replacement.Dispose();
      Assert.That(rebinder.CheckBindingConflict(first, 0, "<Keyboard>/q"), Is.True);
    }

    private sealed class Policy : IInputBindingConflictPolicy
    {
      private readonly Func<InputAction, InputAction, bool> canCoexist;
      public Policy(Func<InputAction, InputAction, bool> canCoexist) => this.canCoexist = canCoexist;
      public bool CanCoexist(InputAction first, InputAction second) => canCoexist(first, second);
    }
  }
}
