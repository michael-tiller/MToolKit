using System;
using System.Linq;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Interfaces;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class InputRebindingContextConflictTests
  {
    [Test]
    public void ScopedRegistrationResolvesAuthoredActionButKeepsSameGuidForeignActionIndependent()
    {
      using var fixture = new Fixture();
      using var rebinder = new InputRebinderService(fixture.Source);
      var scoped = (IScopedInputRebinderService)rebinder;
      var runtimeOwner = scoped.RegisterScopedAction(fixture.FirstAuthored);
      var foreignOwner = scoped.RegisterScopedAction(fixture.ForeignFirst);
      Assert.That(rebinder.RegisteredActions.Count, Is.EqualTo(2));
      Assert.That(rebinder.RegisteredActions.Any(action => ReferenceEquals(action, fixture.FirstRuntime)), Is.True);
      Assert.That(rebinder.RegisteredActions.Any(action => ReferenceEquals(action, fixture.ForeignFirst)), Is.True);
      Assert.That(rebinder.RegisteredActions.Any(action => ReferenceEquals(action, fixture.FirstAuthored)), Is.False);
      runtimeOwner.Dispose();
      Assert.That(rebinder.RegisteredActions.Count, Is.EqualTo(1));
      Assert.That(rebinder.RegisteredActions.Single(), Is.SameAs(fixture.ForeignFirst));
      foreignOwner.Dispose();
      Assert.That(rebinder.RegisteredActions, Is.Empty);
    }

    [Test]
    public void SimultaneousActionsAcrossMapsConflictByDefault()
    {
      using var fixture = new Fixture();
      using var rebinder = new InputRebinderService(fixture.Source);
      rebinder.RegisterAction(fixture.FirstAuthored);
      rebinder.RegisterAction(fixture.SecondAuthored);
      InputAction found = null;
      using var conflicts = rebinder.OnBindingConflictFound.Subscribe(value => found = value.conflictingAction);
      Assert.That(rebinder.CheckBindingConflict(fixture.FirstAuthored, 0, "<Keyboard>/q"), Is.True,
        "Different maps do not prove that their actions are mutually exclusive.");
      Assert.That(found, Is.SameAs(fixture.SecondRuntime));
    }

    [Test]
    public void ExplicitExclusivePairCanShareButOtherActionsStillConflict()
    {
      using var fixture = new Fixture();
      var policy = new ExclusivePair(fixture.FirstRuntime, fixture.SecondRuntime);
      using var rebinder = new InputRebinderService(fixture.Source, policy);
      rebinder.RegisterAction(fixture.FirstAuthored);
      rebinder.RegisterAction(fixture.SecondAuthored);
      Assert.That(rebinder.CheckBindingConflict(fixture.FirstAuthored, 0, "<Keyboard>/q"), Is.False,
        "Authored exclusivity permits the same physical binding.");
      Assert.That(policy.SawResolvedPair, Is.True, "The policy receives actual execution actions.");
      rebinder.RegisterAction(fixture.ThirdAuthored);
      Assert.That(rebinder.CheckBindingConflict(fixture.FirstAuthored, 0, "<Keyboard>/q"), Is.True,
        "Exclusivity for one pair cannot exempt another simultaneous action.");
    }

    [Test]
    public void ConflictClearPersistsAnUnboundSlotWhereResetRestoresTheDefault()
    {
      using var fixture = new Fixture();
      using var rebinder = new InputRebinderService(fixture.Source);
      rebinder.RegisterAction(fixture.SecondAuthored);
      fixture.SecondRuntime.ApplyBindingOverride(0, "<Keyboard>/r");
      string reportedPath = null;
      using var changes = rebinder.OnBindingChanged.Subscribe(value => reportedPath = value.newPath);
      Assert.That(rebinder.ResolveBindingConflict(fixture.SecondAuthored, 0), Is.True);
      Assert.That(fixture.SecondRuntime.bindings[0].overridePath, Is.EqualTo(string.Empty));
      Assert.That(fixture.SecondRuntime.bindings[0].effectivePath, Is.EqualTo(string.Empty),
        "Clearing a conflict must not expose its authored Q default.");
      Assert.That(reportedPath, Is.EqualTo(string.Empty));
      string saved = fixture.Source.RuntimeActions.SaveBindingOverridesAsJson();
      fixture.Source.RuntimeActions.RemoveAllBindingOverrides();
      fixture.Source.RuntimeActions.LoadBindingOverridesFromJson(saved);
      Assert.That(fixture.SecondRuntime.bindings[0].effectivePath, Is.EqualTo(string.Empty),
        "An explicitly unbound slot must survive the existing Unity persistence format.");
      rebinder.RemoveBindingOverride(fixture.SecondAuthored, 0);
      Assert.That(fixture.SecondRuntime.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"),
        "Explicit reset has the distinct meaning of restoring the authored default.");
    }

    [Test]
    public void ForeignSameGuidIsIndependentlyRegisteredAndCleared()
    {
      using var fixture = new Fixture();
      using var rebinder = new InputRebinderService(fixture.Source);
      Assert.That(fixture.ForeignFirst.id, Is.EqualTo(fixture.FirstAuthored.id));
      Assert.That(fixture.Source.ResolveRuntimeAction(fixture.ForeignFirst), Is.SameAs(fixture.ForeignFirst));
      rebinder.RegisterAction(fixture.FirstAuthored);
      rebinder.RegisterAction(fixture.ForeignFirst);
      InputAction found = null;
      using var conflicts = rebinder.OnBindingConflictFound.Subscribe(value => found = value.conflictingAction);
      Assert.That(rebinder.CheckBindingConflict(fixture.FirstAuthored, 0, "<Keyboard>/q"), Is.True);
      Assert.That(found, Is.SameAs(fixture.ForeignFirst),
        "A same-GUID foreign member is not the execution clone or a duplicate registration.");
      Assert.That(rebinder.ResolveBindingConflict(fixture.ForeignFirst, 0), Is.True);
      Assert.That(fixture.ForeignFirst.bindings[0].effectivePath, Is.EqualTo(string.Empty));
      Assert.That(fixture.FirstRuntime.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(fixture.FirstAuthored.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
    }

    private sealed class ExclusivePair : IInputBindingConflictPolicy
    {
      private readonly InputAction first, second;
      public bool SawResolvedPair { get; private set; }
      public ExclusivePair(InputAction first, InputAction second) { this.first = first; this.second = second; }
      public bool CanCoexist(InputAction left, InputAction right)
      {
        bool exclusive = ReferenceEquals(left, first) && ReferenceEquals(right, second)
          || ReferenceEquals(left, second) && ReferenceEquals(right, first);
        SawResolvedPair |= exclusive;
        return !exclusive;
      }
    }

    private sealed class Fixture : IDisposable
    {
      private InputActionAsset authored, foreign;
      public InputAction FirstAuthored, SecondAuthored, ThirdAuthored, FirstRuntime, SecondRuntime, ForeignFirst;
      public InputService Source;

      public Fixture()
      {
        try
        {
          authored = ScriptableObject.CreateInstance<InputActionAsset>();
          FirstAuthored = authored.AddActionMap("First").AddAction("First", binding: "<Keyboard>/q");
          SecondAuthored = authored.AddActionMap("Second").AddAction("Second", binding: "<Keyboard>/q");
          ThirdAuthored = authored.AddActionMap("Third").AddAction("Third", binding: "<Keyboard>/q");
          _ = FirstAuthored.id; _ = SecondAuthored.id; _ = ThirdAuthored.id;
          foreign = InputActionAsset.FromJson(authored.ToJson());
          ForeignFirst = foreign.FindAction(FirstAuthored.id);
          Source = new InputService();
          Source.Initialize(authored);
          FirstRuntime = Source.ResolveRuntimeAction(FirstAuthored);
          SecondRuntime = Source.ResolveRuntimeAction(SecondAuthored);
          Assert.That(ForeignFirst, Is.Not.Null);
          Assert.That(FirstRuntime, Is.Not.SameAs(FirstAuthored));
          Assert.That(SecondRuntime, Is.Not.SameAs(SecondAuthored));
        }
        catch { Dispose(); throw; }
      }

      public void Dispose()
      {
        try { Source?.Dispose(); }
        finally
        {
          try { if (foreign != null) Object.DestroyImmediate(foreign); }
          finally { if (authored != null) Object.DestroyImmediate(authored); }
        }
      }
    }
  }
}
