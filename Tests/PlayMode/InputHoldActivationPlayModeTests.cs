using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.PlayMode
{
  public sealed class InputHoldActivationPlayModeTests
  {
    [UnityTest]
    public IEnumerator NativeGamepadDeadlineFillsCircularGlyphAndInvokesOnce()
    {
      var previous = Gamepad.current;
      var pad = InputSystem.AddDevice<Gamepad>();
      var asset = ScriptableObject.CreateInstance<InputActionAsset>();
      var policy = ScriptableObject.CreateInstance<InputHoldActivation>();
      var glyph = new GameObject("Native hold glyph", typeof(RectTransform));
      try
      {
        var map = asset.AddActionMap("Hold sample");
        var action = map.AddAction("Confirm", InputActionType.Button, "<Gamepad>/buttonSouth");
        asset.devices = new InputDevice[] { pad };
        map.Enable();
        var source = new ActionSource(asset);
        using var coordinator = new ContextualInputCoordinator(source);
        using var prompts = new InputPromptService(actionSource: source, actions: asset);
        var owner = new object();
        int calls = 0;
        var id = new InputCommandId(Guid.NewGuid());
        var command = InputCommand.Create<object>(id, owner, new InputCommandState(true, true),
          (_, __, ___) => { calls++; return UniTask.FromResult(InputInvocationResult.Invoked); });
        var claim = new InputContextClaim(new InputRoleId(Guid.NewGuid()), action, command,
          new InputGestureId(Guid.NewGuid()), policy);
        using var lease = coordinator.Register(new InputContextSpec(owner, new InputContextId(Guid.NewGuid()),
          10, false, true, new[] { claim }));
        using var set = new ResolvedInputActionSet(coordinator, lease, prompts, new InputPromptContext(pad),
          InputPromptStyle.Glyph);
        var progress = glyph.AddComponent<InputHoldGlyphProgress>();
        progress.Configure(set, id);
        Assert.That(progress.ResolvedShape, Is.EqualTo(InputHoldGlyphShape.Circle));

        InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
        var timeout = Time.realtimeSinceStartupAsDouble + 5;
        bool sawPartialFill = false;
        while (calls == 0 && Time.realtimeSinceStartupAsDouble < timeout)
        {
          sawPartialFill |= progress.Progress > 0 && progress.Progress < 1;
          yield return null;
        }
        Assert.That(sawPartialFill, Is.True, "The native timeout should publish visible hold progress before invoking.");
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(progress.Progress, Is.EqualTo(1f));

        yield return new WaitForSecondsRealtime(policy.HoldSeconds + 0.1f);
        Assert.That(calls, Is.EqualTo(1), "Keeping the controller button down must not repeat the action.");
        InputSystem.QueueStateEvent(pad, new GamepadState());
        timeout = Time.realtimeSinceStartupAsDouble + 2;
        while (progress.Progress != 0 && Time.realtimeSinceStartupAsDouble < timeout) yield return null;
        Assert.That(progress.Progress, Is.Zero);
        Assert.That(calls, Is.EqualTo(1), "Releasing a completed hold must not submit again.");
      }
      finally
      {
        asset.Disable();
        Object.Destroy(glyph);
        Object.Destroy(policy);
        Object.Destroy(asset);
        InputSystem.RemoveDevice(pad);
        if (previous != null && previous.added) previous.MakeCurrent();
      }
    }

    private sealed class ActionSource : IInputActionSource
    {
      public ActionSource(InputActionAsset asset) => RuntimeActions = asset;
      public InputActionAsset RuntimeActions { get; }
      public InputAction ResolveRuntimeAction(InputAction action) => action;
    }
  }
}
