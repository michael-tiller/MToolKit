using System;
using System.Linq;
using System.Reflection;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed partial class ContextualInputCoordinatorTests
  {
    [TestCase(false, InputHoldGlyphShape.Rectangle)]
    [TestCase(true, InputHoldGlyphShape.Circle)]
    public void HoldGlyphFollowsResolvedBindingShapeAndGestureLifetime(bool controller, InputHoldGlyphShape expected)
    {
      var scheduler = new ManualGestureScheduler();
      using var fixture = new Fixture(scheduler: scheduler);
      using var assets = new ActivationAssets();
      using var prompts = new InputPromptService(actionSource: fixture.ExecutionSource,
        actions: fixture.ExecutionSource.RuntimeActions);
      var previousGamepad = Gamepad.current;
      Gamepad pad = null;
      var item = new GameObject("Hold glyph", typeof(RectTransform));
      try
      {
        if (controller)
        {
          pad = InputSystem.AddDevice<Gamepad>();
          fixture.ExecutionSource.RuntimeActions.devices = new InputDevice[] { pad };
          fixture.HighRuntime.ApplyBindingOverride(0, "<Gamepad>/buttonSouth");
        }
        var scope = new object();
        int calls = 0;
        var command = GestureCommand(scope, () => calls++);
        var claim = new InputContextClaim(fixture.Role, fixture.HighAction, command,
          new InputGestureId(Guid.NewGuid()), CreateHoldOnly(assets));
        var lease = fixture.Register(fixture.Spec(scope, NewContext(), 10, false, false, claim));
        InputDevice displayDevice = controller ? (InputDevice)pad : fixture.TestKeyboard;
        using var actions = new ResolvedInputActionSet(fixture.Router, lease, prompts,
          new InputPromptContext(displayDevice), InputPromptStyle.Glyph);
        Assert.That(actions.Current.Single().RequiredHoldSeconds, Is.EqualTo(0.5f));
        Assert.That(actions.Current.Single().Binding.IsBound, Is.True);
        var graphic = item.AddComponent<InputHoldGlyphProgress>();
        Assert.That(item.GetComponent<CanvasRenderer>(), Is.Not.Null, "A stand-alone glyph overlay must install its renderer.");
        graphic.rectTransform.sizeDelta = new Vector2(120f, 48f);
        graphic.Configure(actions, command.Id);
        Assert.That(graphic.ResolvedShape, Is.EqualTo(expected));
        Assert.That(graphic.raycastTarget, Is.False);
        Assert.That(graphic.Progress, Is.Zero);

        using var vertices = new VertexHelper();
        PopulateHoldGlyph(graphic, vertices);
        int fullTrackVertices = vertices.currentVertCount;
        Assert.That(fullTrackVertices, Is.GreaterThan(0));
        var firstVertex = new UIVertex();
        vertices.PopulateUIVertex(ref firstVertex, 0);
        float maxX = 0f, maxY = 0f;
        for (int index = 0; index < vertices.currentVertCount; index++)
        {
          vertices.PopulateUIVertex(ref firstVertex, index);
          maxX = Mathf.Max(maxX, Mathf.Abs(firstVertex.position.x));
          maxY = Mathf.Max(maxY, Mathf.Abs(firstVertex.position.y));
        }
        Assert.That(maxX, Is.EqualTo(controller ? 24f : 60f).Within(0.01f));
        Assert.That(maxY, Is.EqualTo(24f).Within(0.01f));

        scheduler.SynchronizeAfterSetup();
        if (controller)
        {
          InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South), scheduler.Now);
          InputSystem.Update();
        }
        else fixture.PressAt(scheduler.Now);
        scheduler.AdvanceBy(0.26);
        Assert.That(graphic.Progress, Is.InRange(0.45f, 0.55f));
        Assert.That(calls, Is.Zero);
        PopulateHoldGlyph(graphic, vertices);
        Assert.That(vertices.currentVertCount, Is.GreaterThan(fullTrackVertices));

        if (controller)
        {
          fixture.HighRuntime.ApplyBindingOverride(0, "<Gamepad>/leftShoulder");
          InputSystem.Update();
          Assert.That(graphic.ResolvedShape, Is.EqualTo(InputHoldGlyphShape.Rectangle));
          Assert.That(graphic.Progress, Is.Zero, "Rebinding retires the old contact and its visible progress.");
        }
        lease.Dispose();
        Assert.That(graphic.Progress, Is.Zero);
        PopulateHoldGlyph(graphic, vertices);
        Assert.That(vertices.currentVertCount, Is.Zero);
        scheduler.AdvanceBy(1);
        Assert.That(calls, Is.Zero);
      }
      finally
      {
        Object.DestroyImmediate(item);
        if (pad != null && pad.added) InputSystem.RemoveDevice(pad);
        if (previousGamepad != null && previousGamepad.added) previousGamepad.MakeCurrent();
      }
    }

    private static void PopulateHoldGlyph(InputHoldGlyphProgress graphic, VertexHelper vertices)
    {
      var method = typeof(InputHoldGlyphProgress).GetMethod("OnPopulateMesh",
        BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(VertexHelper) }, null);
      method.Invoke(graphic, new object[] { vertices });
    }
  }
}
