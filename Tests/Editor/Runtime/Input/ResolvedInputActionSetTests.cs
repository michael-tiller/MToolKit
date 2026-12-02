using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class ResolvedInputActionSetTests
  {
    [Test]
    public void ViewAndFocusedChildExposeActualTargetsActionsAndBindingIds()
    {
      using var fixture = new Fixture();
      var viewRole = NewRole();
      var childRole = NewRole();
      var viewId = NewContext();
      var childId = NewContext();
      var viewCommand = NewCommand();
      var childCommand = NewCommand();
      var owner = new object();
      var childOwner = new object();
      var viewTarget = new Target();
      var childTarget = new Target();
      var view = fixture.Register(owner, viewId, false, null,
        fixture.Claim(viewRole, fixture.AuthoredNext, viewCommand, viewTarget, true, true, "Next section"));
      var activation = fixture.Own(ScriptableObject.CreateInstance<InputReleaseCommitActivation>());
      var gesture = new InputGestureId(Guid.NewGuid());
      var childClaim = new InputContextClaim(childRole, fixture.AuthoredAux,
        fixture.Command(childCommand, childTarget, true, false, "Inspect", "Not available"),
        gesture, activation);
      var childLease = fixture.Register(childOwner, childId, true, view, childClaim);
      var context = new InputPromptContext(bindingGroup: "Desktop", familyOverride: InputGlyphFamily.KeyboardAndMouse);
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, context,
        InputPromptStyle.LocalizedName);

      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.AuthoredNext), Is.SameAs(fixture.RuntimeNext));
      Assert.That(set.Current.Count, Is.EqualTo(2), "The focused child contributes beside its enclosing view.");
      var next = set.Current.Single(command => command.Role.Equals(viewRole));
      var child = set.Current.Single(command => command.Role.Equals(childRole));
      Assert.That(next.Context, Is.EqualTo(viewId));
      Assert.That(next.Command, Is.EqualTo(viewCommand));
      Assert.That(next.Target, Is.SameAs(viewTarget));
      Assert.That(next.Binding.RuntimeAction, Is.SameAs(fixture.RuntimeNext));
      Assert.That(next.Binding.RootBindingIndex, Is.Zero);
      Assert.That(next.Binding.RootBindingId, Is.EqualTo(fixture.RuntimeNext.bindings[0].id));
      Assert.That(next.LocalizedLabel, Is.EqualTo("Next section"));
      Assert.That(next.Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context)));
      Assert.That(next.Visible, Is.True);
      Assert.That(next.Enabled, Is.True);
      Assert.That(next.Lifetime.CanBeCanceled, Is.True);
      Assert.That(child.Context, Is.EqualTo(childId));
      Assert.That(child.Command, Is.EqualTo(childCommand));
      Assert.That(child.Target, Is.SameAs(childTarget));
      Assert.That(child.Binding.RuntimeAction, Is.SameAs(fixture.RuntimeAux));
      Assert.That(child.Binding.RootBindingId, Is.EqualTo(fixture.RuntimeAux.bindings[0].id));
      Assert.That(child.Visible, Is.True);
      Assert.That(child.Enabled, Is.False);
      Assert.That(child.DisabledExplanation, Is.EqualTo("Not available"));
      Assert.That(child.Activation, Is.SameAs(activation));
      var enabledClaim = new InputContextClaim(childRole, fixture.AuthoredAux,
        fixture.Command(childCommand, childTarget, true, true, "Inspect"),
        gesture, activation);
      Assert.That(childLease.TryReplace(fixture.Spec(childOwner, childId, true, view, enabledClaim), out var error), Is.True, error);
      Assert.That(set.Current.Count, Is.EqualTo(2));
      Assert.That(set.Current.Single(command => command.Role.Equals(viewRole)).Command, Is.EqualTo(viewCommand));
      var enabledChild = set.Current.Single(command => command.Role.Equals(childRole));
      Assert.That(enabledChild.Command, Is.EqualTo(childCommand));
      Assert.That(enabledChild.Target, Is.SameAs(childTarget));
      Assert.That(enabledChild.Enabled, Is.True, "Availability changes do not reassign another command's role.");
    }

    [Test]
    public void UnboundDevicePromptAndSnapshotShareTheSameKeyboardFallback()
    {
      using var fixture = new Fixture();
      var role = NewRole();
      var target = new Target();
      var view = fixture.Register(new object(), NewContext(), false, null,
        fixture.Claim(role, fixture.AuthoredAux, NewCommand(), target, true, true, "Auxiliary"));
      var fallback = new InputPromptContext(null, "Pad", InputGlyphFamily.Xbox, null, null, null,
        InputPromptUnboundBehavior.KeyboardAndMouse);
      var desktop = new InputPromptContext(bindingGroup: "Desktop", familyOverride: InputGlyphFamily.KeyboardAndMouse);
      var direct = new InputBindingResolver().Resolve(fixture.RuntimeAux, fallback);
      var expectedPrompt = fixture.Prompts.Resolve(fixture.RuntimeAux, InputPromptStyle.LocalizedName, fallback);
      Assert.That(direct.IsBound, Is.False, "The requested Pad group must be unbound before fallback.");
      Assert.That(expectedPrompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeAux, InputPromptStyle.LocalizedName, desktop)),
        "The real existing prompt service must choose its keyboard fallback.");
      Assert.That(expectedPrompt, Is.Not.Empty);
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, fallback,
        InputPromptStyle.LocalizedName);

      Assert.That(set.Current.Count, Is.EqualTo(1));
      var resolved = set.Current[0];
      Assert.That(resolved.Binding.RuntimeAction, Is.SameAs(fixture.RuntimeAux));
      Assert.That(resolved.Binding.IsBound, Is.True);
      Assert.That(resolved.Binding.IsPresentationFallback, Is.True);
      Assert.That(resolved.Binding.RootBindingIndex, Is.Zero);
      Assert.That(resolved.Binding.RootBindingId, Is.EqualTo(fixture.RuntimeAux.bindings[0].id));
      Assert.That(resolved.Prompt, Is.EqualTo(expectedPrompt));
    }

    [Test]
    public void ForeignSameGuidActionKeepsItsOwnTargetOverrideAndBindingIdentity()
    {
      using var fixture = new Fixture();
      var ownedRole = NewRole();
      var foreignRole = NewRole();
      var ownedTarget = new Target();
      var foreignTarget = new Target();
      fixture.RuntimeNext.ApplyBindingOverride(0, "<Keyboard>/e");
      fixture.ForeignNext.ApplyBindingOverride(0, "<Keyboard>/r");
      var owner = new object();
      var view = fixture.Register(owner, NewContext(), false, null,
        fixture.Claim(ownedRole, fixture.AuthoredNext, NewCommand(), ownedTarget, true, true, "Owned"),
        fixture.Claim(foreignRole, fixture.ForeignNext, NewCommand(), foreignTarget, true, true, "Foreign"));
      var context = new InputPromptContext(bindingGroup: "Desktop");
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, context,
        InputPromptStyle.LocalizedName);
      Assert.That(fixture.ForeignNext.id, Is.EqualTo(fixture.AuthoredNext.id));
      Assert.That(fixture.ForeignNext.bindings[0].id, Is.EqualTo(fixture.AuthoredNext.bindings[0].id));
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.AuthoredNext), Is.SameAs(fixture.RuntimeNext));
      Assert.That(fixture.Service.ResolveRuntimeAction(fixture.ForeignNext), Is.SameAs(fixture.ForeignNext));

      Assert.That(set.Current.Count, Is.EqualTo(2));
      var owned = set.Current.Single(command => command.Role.Equals(ownedRole));
      var foreign = set.Current.Single(command => command.Role.Equals(foreignRole));
      Assert.That(owned.Target, Is.SameAs(ownedTarget));
      Assert.That(foreign.Target, Is.SameAs(foreignTarget));
      Assert.That(owned.Binding.RuntimeAction, Is.SameAs(fixture.RuntimeNext));
      Assert.That(foreign.Binding.RuntimeAction, Is.SameAs(fixture.ForeignNext));
      Assert.That(owned.Binding.RootBindingId, Is.EqualTo(fixture.RuntimeNext.bindings[0].id));
      Assert.That(foreign.Binding.RootBindingId, Is.EqualTo(fixture.ForeignNext.bindings[0].id));
      Assert.That(owned.Binding.RuntimeAction.bindings[owned.Binding.RootBindingIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
      Assert.That(foreign.Binding.RuntimeAction.bindings[foreign.Binding.RootBindingIndex].effectivePath, Is.EqualTo("<Keyboard>/r"));
      Assert.That(owned.Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context)));
      Assert.That(foreign.Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.ForeignNext, InputPromptStyle.LocalizedName, context)));
    }

    [Test]
    public void CompositeSnapshotKeepsTheExactSelectedPartBindingIds()
    {
      using var fixture = new Fixture();
      var role = NewRole();
      var target = new Target();
      var view = fixture.Register(new object(), NewContext(), false, null,
        fixture.Claim(role, fixture.AuthoredMove, NewCommand(), target, true, true, "Navigate"));
      var context = new InputPromptContext(bindingGroup: "Desktop");
      var baseline = new InputBindingResolver().Resolve(fixture.RuntimeMove, context);
      Assert.That(baseline.IsBound, Is.True, "The actual composite resolver must find the authored controls.");
      Assert.That(baseline.BindingIndex, Is.Zero);
      Assert.That(baseline.Controls, Has.Count.EqualTo(4), "Only the first eligible Up part is selected.");
      CollectionAssert.AreEquivalent(new[] { 1, 3, 4, 5 }, baseline.Controls.Select(control => control.BindingIndex),
        "The prompt resolver retains the exact selected composite binding indices.");
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, context,
        InputPromptStyle.LocalizedName);

      Assert.That(set.Current.Count, Is.EqualTo(1));
      var binding = set.Current[0].Binding;
      Assert.That(binding.RuntimeAction, Is.SameAs(fixture.RuntimeMove));
      Assert.That(binding.RootBindingId, Is.EqualTo(fixture.RuntimeMove.bindings[0].id));
      CollectionAssert.AreEquivalent(new[] { 1, 3, 4, 5 }, binding.Parts.Select(part => part.BindingIndex));
      CollectionAssert.AreEquivalent(new[] { 1, 3, 4, 5 }.Select(index => fixture.RuntimeMove.bindings[index].id),
        binding.Parts.Select(part => part.BindingId));
      CollectionAssert.DoesNotContain(binding.Parts.Select(part => part.BindingId).ToArray(), fixture.RuntimeMove.bindings[2].id,
        "The unselected Up alternative is not the displayed composite part.");
      Assert.That(set.Current[0].Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeMove, InputPromptStyle.LocalizedName, context)));
    }

    [Test]
    public void LocaleChangeRefreshesCommandLabelAndDisabledExplanation()
    {
      using var fixture = new Fixture();
      using var localized = new LocalizedPrompts(fixture.Prompts);
      var target = new Target();
      var state = new InputCommandState(true, false, "Inspect", "Unavailable", "command.inspect", "reason.unavailable");
      var command = InputCommand.Create(NewCommand(), target, state,
        (Target _, InputCommandOrigin origin, System.Threading.CancellationToken token)
          => UniTask.FromResult(InputInvocationResult.Invoked));
      var view = fixture.Register(new object(), NewContext(), false, null,
        new InputContextClaim(NewRole(), fixture.AuthoredAux, command));
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, localized);
      Assert.That(set.Current.Count, Is.EqualTo(1));
      Assert.That(set.Current[0].LocalizedLabel, Is.EqualTo("Inspect"));
      Assert.That(set.Current[0].DisabledExplanation, Is.EqualTo("Unavailable"));
      localized.SetTranslations("Examiner", "Indisponible");
      Assert.That(set.Current[0].LocalizedLabel, Is.EqualTo("Examiner"));
      Assert.That(set.Current[0].DisabledExplanation, Is.EqualTo("Indisponible"));
      Assert.That(set.Current[0].Target, Is.SameAs(target));
    }

    [Test]
    public async Task CoordinatorDisposalClearsProjectionAndRetiresForeignActionWatch()
    {
      using var fixture = new Fixture();
      var target = new Target();
      var view = fixture.Register(new object(), NewContext(), false, null,
        fixture.Claim(NewRole(), fixture.ForeignNext, NewCommand(), target, true, true, "Foreign"));
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts);
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var handle = set.Current[0].Handle;
      fixture.Coordinator.Dispose();
      Assert.That(set.Current.Count, Is.Zero, "Disposal retires presented commands immediately.");
      Assert.That(await set.TryInvokeAsync(handle, InputCommandOrigin.Pointer).AsTask(), Is.EqualTo(InputInvocationResult.NotOwned));
      int promptUpdates = 0;
      using var changed = fixture.Prompts.Changed.Subscribe(_ => promptUpdates++);
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.ForeignNext, 0, "<Keyboard>/r"));
      Assert.That(promptUpdates, Is.Zero, "The disposed coordinator's foreign action watch was retired.");
    }

    [Test]
    public void ReentrantRebindRefreshesFinalSnapshotAndPrompt()
    {
      using var fixture = new Fixture();
      var target = new Target();
      var view = fixture.Register(new object(), NewContext(), false, null,
        fixture.Claim(NewRole(), fixture.AuthoredNext, NewCommand(), target, true, true, "Next"));
      var context = new InputPromptContext(bindingGroup: "Desktop");
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, context,
        InputPromptStyle.LocalizedName);
      bool changedAgain = false;
      using var changed = set.Changed.Subscribe(_ =>
      {
        if (changedAgain) return;
        changedAgain = true;
        fixture.RuntimeNext.ApplyBindingOverride(0, "<Keyboard>/t");
        fixture.Rebinder.OnBindingChanged.OnNext((fixture.RuntimeNext, 0, "<Keyboard>/t"));
      });
      fixture.RuntimeNext.ApplyBindingOverride(0, "<Keyboard>/e");
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.RuntimeNext, 0, "<Keyboard>/e"));
      Assert.That(changedAgain, Is.True);
      Assert.That(fixture.RuntimeNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/t"));
      Assert.That(set.Current[0].Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context)));
    }

    [Test]
    public async Task DirectOnlyCommandHasNoInventedRoleOrBindingAndUsesTheSameTarget()
    {
      using var fixture = new Fixture();
      var target = new Target();
      var commandId = NewCommand();
      var owner = new object();
      var view = fixture.Coordinator.Register(new InputContextSpec(owner, NewContext(), 0, false, true,
        Array.Empty<InputContextClaim>(), directCommands: new[] { fixture.Command(commandId, target, true, true, "Inspect") }));
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts);
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var command = set.Current[0];
      Assert.That(command.Command, Is.EqualTo(commandId));
      Assert.That(command.Target, Is.SameAs(target));
      Assert.That(command.Role.HasValue, Is.False);
      Assert.That(command.HasBinding, Is.False);
      Assert.That(command.Binding.RuntimeAction, Is.Null);
      Assert.That(command.Binding.RootBindingId.HasValue, Is.False);
      Assert.That(command.Binding.RootBindingIndex, Is.EqualTo(-1));
      Assert.That(command.Prompt, Is.Empty);
      Assert.That(await set.TryInvokeAsync(command.Handle, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(target.Calls, Is.EqualTo(1));
    }

    [Test]
    public void ForeignWatchRejectedOnWorkerCanStillBeRetiredByOwner()
    {
      using var fixture = new Fixture();
      var watch = fixture.Prompts.WatchAction(fixture.ForeignNext);
      var failure = Task.Run(() =>
      {
        try { watch.Dispose(); return null; }
        catch (Exception error) { return error; }
      }).GetAwaiter().GetResult();
      Assert.That(failure, Is.TypeOf<InvalidOperationException>());
      watch.Dispose();
      int updates = 0;
      using var changed = fixture.Prompts.Changed.Subscribe(_ => updates++);
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.ForeignNext, 0, "<Keyboard>/r"));
      Assert.That(updates, Is.Zero, "A rejected worker disposal must not prevent owner-thread cleanup.");
    }

    [Test]
    public void ScopedPromptWatchObservesForeignBindingChangesAndRetires()
    {
      using var fixture = new Fixture();
      int updates = 0;
      using var changed = fixture.Prompts.Changed.Subscribe(_ => updates++);
      var watch = ((IInputPromptActionWatch)fixture.Prompts).WatchAction(fixture.ForeignNext);
      fixture.ForeignNext.ApplyBindingOverride(0, "<Keyboard>/r");
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.ForeignNext, 0, "<Keyboard>/r"));
      Assert.That(updates, Is.GreaterThan(0), "The scoped watch makes foreign binding changes observable.");
      watch.Dispose();
      int retired = updates;
      fixture.ForeignNext.ApplyBindingOverride(0, "<Keyboard>/t");
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.ForeignNext, 0, "<Keyboard>/t"));
      Assert.That(updates, Is.EqualTo(retired), "A retired watch must not keep the foreign action subscribed.");
    }

    [Test]
    public void BindingChangeRefreshesSnapshotAndExistingPromptTogether()
    {
      using var fixture = new Fixture();
      var role = NewRole();
      var target = new Target();
      var view = fixture.Register(new object(), NewContext(), false, null,
        fixture.Claim(role, fixture.AuthoredNext, NewCommand(), target, true, true, "Next"));
      var context = new InputPromptContext(bindingGroup: "Desktop");
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts, context,
        InputPromptStyle.LocalizedName);
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var before = set.Current[0];
      var updates = new List<IReadOnlyList<ResolvedInputCommand>>();
      int promptChanges = 0;
      using var changed = set.Changed.Subscribe(value => updates.Add(value));
      using var promptChanged = fixture.Prompts.Changed.Subscribe(_ => promptChanges++);
      fixture.RuntimeNext.ApplyBindingOverride(0, "<Keyboard>/e");
      fixture.Rebinder.OnBindingChanged.OnNext((fixture.RuntimeNext, 0, "<Keyboard>/e"));

      Assert.That(promptChanges, Is.GreaterThan(0), "The existing prompt service must observe the change.");
      Assert.That(updates, Is.Not.Empty, "The resolved action set must publish a coherent update.");
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var after = set.Current[0];
      Assert.That(after.Role, Is.EqualTo(before.Role));
      Assert.That(after.Command, Is.EqualTo(before.Command));
      Assert.That(after.Target, Is.SameAs(target));
      Assert.That(after.Binding.RuntimeAction, Is.SameAs(fixture.RuntimeNext));
      Assert.That(after.Binding.RootBindingId, Is.EqualTo(before.Binding.RootBindingId));
      Assert.That(after.Binding.RuntimeAction.bindings[after.Binding.RootBindingIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
      Assert.That(fixture.AuthoredNext.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
      Assert.That(after.Prompt, Is.EqualTo(fixture.Prompts.Resolve(fixture.RuntimeNext, InputPromptStyle.LocalizedName, context)));
      Assert.That(after.Prompt, Is.Not.EqualTo(before.Prompt));
    }

    [Test]
    public async Task StaleHandleCannotInvokeReplacementTarget()
    {
      using var fixture = new Fixture();
      var owner = new object();
      var context = NewContext();
      var role = NewRole();
      var command = NewCommand();
      var oldTarget = new Target();
      var newTarget = new Target();
      var view = fixture.Register(owner, context, false, null,
        fixture.Claim(role, fixture.AuthoredNext, command, oldTarget, true, true, "Execute"));
      using var set = new ResolvedInputActionSet(fixture.Coordinator, view, fixture.Prompts,
        new InputPromptContext(bindingGroup: "Desktop"), InputPromptStyle.LocalizedName);
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var old = set.Current[0];
      Assert.That(old.Target, Is.SameAs(oldTarget));
      Assert.That(old.Lifetime.CanBeCanceled, Is.True);
      var replacement = fixture.Spec(owner, context, false, null,
        fixture.Claim(role, fixture.AuthoredNext, command, newTarget, true, true, "Execute"));
      Assert.That(view.TryReplace(replacement, out var error), Is.True, error);
      Assert.That(old.Lifetime.IsCancellationRequested, Is.True);

      Assert.That(await set.TryInvokeAsync(old.Handle, InputCommandOrigin.Pointer).AsTask(),
        Is.EqualTo(InputInvocationResult.NotOwned));
      Assert.That(oldTarget.Calls, Is.Zero);
      Assert.That(newTarget.Calls, Is.Zero, "An old pointer handle cannot retarget to the new generation.");
      Assert.That(set.Current.Count, Is.EqualTo(1));
      var current = set.Current[0];
      Assert.That(current.Target, Is.SameAs(newTarget));
      Assert.That(current.Role, Is.EqualTo(role));
      Assert.That(current.Command, Is.EqualTo(command));
      Assert.That(await set.TryInvokeAsync(current.Handle, InputCommandOrigin.Touch).AsTask(),
        Is.EqualTo(InputInvocationResult.Invoked));
      Assert.That(newTarget.Calls, Is.EqualTo(1));
    }

    private static InputRoleId NewRole() => new InputRoleId(Guid.NewGuid());
    private static InputContextId NewContext() => new InputContextId(Guid.NewGuid());
    private static InputCommandId NewCommand() => new InputCommandId(Guid.NewGuid());
    private sealed class Target { public int Calls; }

    private sealed class LocalizedPrompts : IInputPromptService, IInputPromptActionWatch, IDisposable
    {
      private readonly InputPromptService inner;
      private readonly Subject<Unit> changes = new Subject<Unit>();
      private readonly IDisposable subscription;
      private string label = "Inspect", reason = "Unavailable";
      public LocalizedPrompts(InputPromptService inner)
      { this.inner = inner; subscription = inner.Changed.Subscribe(_ => changes.OnNext(Unit.Default)); }
      public Observable<Unit> Changed => changes;
      public InputPromptContext Context => inner.Context;
      public string Resolve(InputAction action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
        => inner.Resolve(action, style, context);
      public string ResolveReference(InputActionReference action, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
        => inner.ResolveReference(action, style, context);
      public string ResolvePath(string path, InputPromptStyle style = InputPromptStyle.Auto, InputPromptContext? context = null)
        => inner.ResolvePath(path, style, context);
      public string Localize(string key, string fallback, params object[] arguments)
        => key == "command.inspect" ? label : key == "reason.unavailable" ? reason : fallback;
      public string Compose(string key, string fallback, params InputPromptArgument[] arguments)
        => inner.Compose(key, fallback, arguments);
      public IDisposable Bind(TMPro.TMP_Text text, Func<string> render) => inner.Bind(text, render);
      public IDisposable WatchAction(InputAction action) => inner.WatchAction(action);
      public void SetTranslations(string newLabel, string newReason)
      { label = newLabel; reason = newReason; changes.OnNext(Unit.Default); }
      public void Dispose() { subscription.Dispose(); changes.Dispose(); }
    }

    private sealed class Fixture : IDisposable
    {
      private readonly InputActionAsset authoredAsset;
      private readonly InputActionAsset foreignAsset;
      private readonly List<Object> objects = new List<Object>();
      public InputService Service { get; }
      public ContextualInputCoordinator Coordinator { get; }
      public InputRebinderService Rebinder { get; }
      public InputPromptService Prompts { get; }
      public InputAction AuthoredNext { get; }
      public InputAction AuthoredAux { get; }
      public InputAction AuthoredMove { get; }
      public InputAction RuntimeNext { get; }
      public InputAction RuntimeAux { get; }
      public InputAction RuntimeMove { get; }
      public InputAction ForeignNext { get; }

      public Fixture()
      {
        authoredAsset = ScriptableObject.CreateInstance<InputActionAsset>();
        var map = authoredAsset.AddActionMap("UI");
        AuthoredNext = map.AddAction("Next", InputActionType.Button);
        AuthoredNext.AddBinding("<Keyboard>/q", groups: "Desktop");
        AuthoredNext.AddBinding("<Keyboard>/pageUp", groups: "Desktop");
        AuthoredNext.AddBinding("<Gamepad>/rightShoulder", groups: "Pad");
        AuthoredAux = map.AddAction("Auxiliary", InputActionType.Button);
        AuthoredAux.AddBinding("<Keyboard>/f", groups: "Desktop");
        AuthoredMove = map.AddAction("Navigate", InputActionType.Value);
        AuthoredMove.AddCompositeBinding("2DVector")
          .With("Up", "<Keyboard>/w")
          .With("Up", "<Keyboard>/upArrow")
          .With("Down", "<Keyboard>/s")
          .With("Left", "<Keyboard>/a")
          .With("Right", "<Keyboard>/d");
        _ = AuthoredNext.id;
        _ = AuthoredAux.id;
        _ = AuthoredMove.id;
        foreignAsset = InputActionAsset.FromJson(authoredAsset.ToJson());
        ForeignNext = foreignAsset.FindAction(AuthoredNext.id);
        Service = new InputService();
        Service.Initialize(authoredAsset);
        RuntimeNext = Service.RuntimeActions.FindAction(AuthoredNext.id);
        RuntimeAux = Service.RuntimeActions.FindAction(AuthoredAux.id);
        RuntimeMove = Service.RuntimeActions.FindAction(AuthoredMove.id);
        Assert.That(ForeignNext, Is.Not.Null);
        Assert.That(RuntimeNext, Is.Not.Null);
        Assert.That(RuntimeAux, Is.Not.Null);
        Assert.That(RuntimeMove, Is.Not.Null);
        Coordinator = new ContextualInputCoordinator(Service);
        Rebinder = new InputRebinderService();
        Prompts = new InputPromptService(actionSource: Service, bindingChanges: Rebinder, actions: Service.RuntimeActions);
      }

      public T Own<T>(T value) where T : Object { objects.Add(value); return value; }

      public InputCommand Command(InputCommandId id, Target target, bool visible, bool enabled, string label,
        string disabledReason = null)
        => InputCommand.Create<Target>(id, target, new InputCommandState(visible, enabled, label, disabledReason),
          (actual, origin, cancellation) =>
          {
            actual.Calls++;
            return UniTask.FromResult(InputInvocationResult.Invoked);
          });

      public InputContextClaim Claim(InputRoleId role, InputAction action, InputCommandId id, Target target,
        bool visible, bool enabled, string label)
        => new InputContextClaim(role, action, Command(id, target, visible, enabled, label));

      public InputContextSpec Spec(object owner, InputContextId id, bool focused, IInputContextLease parent,
        params InputContextClaim[] claims)
        => new InputContextSpec(owner, id, 10, false, focused, claims, parent);

      public IInputContextLease Register(object owner, InputContextId id, bool focused, IInputContextLease parent,
        params InputContextClaim[] claims) => Coordinator.Register(Spec(owner, id, focused, parent, claims));

      public void Dispose()
      {
        Coordinator.Dispose();
        Prompts.Dispose();
        Rebinder.Dispose();
        for (int i = objects.Count - 1; i >= 0; i--)
          if (objects[i] != null) Object.DestroyImmediate(objects[i]);
        Service.Dispose();
        if (foreignAsset != null) Object.DestroyImmediate(foreignAsset);
        if (authoredAsset != null) Object.DestroyImmediate(authoredAsset);
      }
    }
  }
}
