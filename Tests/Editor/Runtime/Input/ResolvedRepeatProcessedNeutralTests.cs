using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ProcessedValueRepeatTests
  {
    [Test]
    public void ActionDeadzoneNeutralDoesNotReportAnInterruption()
    {
      using var fixture = new Fixture();
      var runtime = fixture.Source.ResolveRuntimeAction(fixture.Stick);
      runtime.Disable();
      runtime.ApplyBindingOverride(0, new InputBinding
      {
        overrideProcessors = "stickDeadzone(min=0.5,max=0.9)"
      });
      runtime.Enable();

      using var coordinator = new ContextualInputCoordinator(fixture.Source, new CurrentThreadDispatcher(), fixture.Scheduler);
      using var prompts = new InputPromptService(actionSource: fixture.Source, actions: fixture.Source.RuntimeActions);
      var policy = ScriptableObject.CreateInstance<InputRepeatActivation>();
      try
      {
        var target = new Target();
        var calls = new List<Sample>();
        var claim = InputValueClaim.Create<Target, Vector2>(new InputRoleId(Guid.NewGuid()), fixture.Stick,
          new InputCommandId(Guid.NewGuid()), target, new InputCommandState(true, true),
          (actual, value, cancellation) =>
          {
            calls.Add(new Sample(actual, value.Value, value.IsRepeat));
            return UniTask.FromResult(InputInvocationResult.Invoked);
          }, policy);
        using var lease = coordinator.Register(new InputContextSpec(target, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        using var set = new ResolvedInputActionSet(coordinator, lease, prompts);
        var states = new List<ResolvedActivationState>();
        using var changed = set.Changed.Subscribe(values =>
        {
          if (values.Count != 0) states.Add(values.Single().ActivationState);
        });
        int nativeCanceled = 0;
        void OnCanceled(InputAction.CallbackContext _) => nativeCanceled++;
        runtime.canceled += OnCanceled;
        try
        {
          fixture.StickEvent(new Vector2(0.9f, 0f));
          Assert.That(fixture.StickCallbacks.Count, Is.EqualTo(1), "The real processed execution action must perform.");
          Assert.That(calls.Count, Is.EqualTo(1));
          Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Holding));
          Assert.That(fixture.Scheduler.PendingCount, Is.GreaterThan(0));

          // Still outside the device control deadzone but inside this binding's larger deadzone.
          fixture.StickEvent(new Vector2(0.4f, 0f));
          Assert.That(fixture.TestGamepad.leftStick.ReadValue().magnitude, Is.GreaterThan(0f),
            "SETUP: the actual control remains physically nonzero.");
          Assert.That(runtime.enabled, Is.True, "SETUP: the action was not disabled.");
          Assert.That(fixture.TestGamepad.added, Is.True, "SETUP: the device was not removed.");
          Assert.That(runtime.ReadValue<Vector2>().sqrMagnitude, Is.LessThan(0.000001f),
            "SETUP: the binding processor actually returns the action to neutral.");
          // Unity's Value action phase uses control magnitude. A binding processor can
          // return zero while the still-actuated control produces another performed event.
          Assert.That(fixture.StickCallbacks.Count, Is.GreaterThanOrEqualTo(2),
            "SETUP: the actual value action must perform again for the nonzero control change.");
          Assert.That(fixture.StickCallbacks.Last().sqrMagnitude, Is.LessThan(0.000001f),
            "SETUP: the native performed callback itself must carry processed zero.");
          Assert.That(nativeCanceled, Is.Zero,
            "SETUP: this processor-only neutral case must not be an action cancellation.");
          Assert.That(set.Current.Single().ActivationState.Phase, Is.EqualTo(InputActivationPhase.Idle),
            "Processed neutral is an ordinary release, not action disable or device loss.");
          Assert.That(states.Any(value => value.Phase == InputActivationPhase.Cancelled), Is.False,
            "A nonzero physical control inside the action deadzone is not an interruption.");
          Assert.That(fixture.Scheduler.PendingCount, Is.Zero);
          fixture.Scheduler.Advance(2);
          Assert.That(calls.Count, Is.EqualTo(1));
        }
        finally { runtime.canceled -= OnCanceled; }
      }
      finally { Object.DestroyImmediate(policy); }
    }
  }
}
