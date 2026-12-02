#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Contexts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
    // Proposed appended InputContextSpec directCommands parameter; no placeholder physical action is used.
    public sealed class DirectOnlyContextCommandTests
    {
        private InputActionAsset asset;
        private InputAction physical;
        private InputService source;
        private ContextualInputCoordinator coordinator;

        [SetUp]
        public void Setup()
        {
            Assert.That(Object.FindFirstObjectByType<PlayerInput>(), Is.Null);
            asset = ScriptableObject.CreateInstance<InputActionAsset>();
            physical = asset.AddActionMap("UI").AddAction("Physical", InputActionType.Button, "<Keyboard>/e");
            source = new InputService(); source.Initialize(asset);
            coordinator = new ContextualInputCoordinator(source);
        }

        [TearDown]
        public void Cleanup()
        {
            coordinator?.Dispose(); source?.Dispose();
            if (asset != null) Object.DestroyImmediate(asset);
        }

        [Test]
        public async Task DirectCommandsInvokeExactTargetForPointerAndTouchWithoutPhysicalClaims()
        {
            var first = new Target(); var second = new Target();
            var firstId = Id("37fd1c46-3ab5-495d-a682-14c515e4f101");
            var secondId = Id("37fd1c46-3ab5-495d-a682-14c515e4f102");
            using var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(),
                Command(firstId, first), Command(secondId, second)));
            Assert.That(await coordinator.TryInvokeAsync(lease, firstId, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.Invoked));
            Assert.That(await coordinator.TryInvokeAsync(lease, secondId, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Invoked));
            Assert.That(first.Origins, Is.EqualTo(new[] { InputCommandOrigin.Pointer }));
            Assert.That(second.Origins, Is.EqualTo(new[] { InputCommandOrigin.Touch }));
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task HiddenOrDisabledDirectCommandIsConsumedWithoutInvocation(bool visible, bool enabled)
        {
            var target = new Target(); var id = Id("37fd1c46-3ab5-495d-a682-14c515e4f103");
            using var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(),
                Command(id, target, visible, enabled)));
            Assert.That(await coordinator.TryInvokeAsync(lease, id, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.Unavailable));
            Assert.That(target.Origins, Is.Empty);
        }

        [Test]
        public async Task CoveredAndDisposedOwnersCannotInvokeDirectCommands()
        {
            var target = new Target(); var id = Id("37fd1c46-3ab5-495d-a682-14c515e4f104");
            var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(), Command(id, target)));
            using (coordinator.Register(Spec(new object(), 10, true, Array.Empty<InputContextClaim>())))
                Assert.That(await coordinator.TryInvokeAsync(lease, id, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.NotOwned));
            Assert.That(target.Origins, Is.Empty);
            lease.Dispose();
            Assert.That(await coordinator.TryInvokeAsync(lease, id, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.NotOwned));
            Assert.That(target.Origins, Is.Empty);
        }

        [Test]
        public async Task ReplacementRetiresOldCommandAndNeverRetargetsIt()
        {
            var first = new Target(); var second = new Target();
            var oldId = Id("37fd1c46-3ab5-495d-a682-14c515e4f105");
            var newId = Id("37fd1c46-3ab5-495d-a682-14c515e4f106");
            using var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(), Command(oldId, first)));
            bool replaced = lease.TryReplace(Spec(this, 0, false, Array.Empty<InputContextClaim>(), Command(newId, second)), out var error);
            Assert.That(replaced, Is.True, error);
            Assert.That(await coordinator.TryInvokeAsync(lease, oldId, InputCommandOrigin.Pointer), Is.EqualTo(InputInvocationResult.NotOwned));
            Assert.That(await coordinator.TryInvokeAsync(lease, newId, InputCommandOrigin.Touch), Is.EqualTo(InputInvocationResult.Invoked));
            Assert.That(first.Origins, Is.Empty);
            Assert.That(second.Origins, Is.EqualTo(new[] { InputCommandOrigin.Touch }));
        }

        [Test]
        public async Task ReplacementCancelsInFlightDirectInvocationAndFencesLateSuccess()
        {
            var target = new Target();
            var oldId = Id("37fd1c46-3ab5-495d-a682-14c515e4f108");
            var newId = Id("37fd1c46-3ab5-495d-a682-14c515e4f109");
            var completion = new UniTaskCompletionSource<InputInvocationResult>();
            CancellationToken observed = default;
            var slow = InputCommand.Create(oldId, target, new InputCommandState(true, true),
                (Target _, InputCommandOrigin origin, CancellationToken cancellation) =>
                { observed = cancellation; return completion.Task; });
            using var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(), slow));
            Task<InputInvocationResult> pending = coordinator.TryInvokeAsync(lease, oldId, InputCommandOrigin.Pointer).AsTask();
            Assert.That(observed.CanBeCanceled, Is.True);
            bool replaced = lease.TryReplace(Spec(this, 0, false, Array.Empty<InputContextClaim>(), Command(newId, new Target())), out var error);
            Assert.That(replaced, Is.True, error);
            Assert.That(observed.IsCancellationRequested, Is.True);
            completion.TrySetResult(InputInvocationResult.Invoked);
            Assert.That(await pending, Is.EqualTo(InputInvocationResult.Cancelled), "Late work cannot commit after context replacement.");
        }

        [Test]
        public void DuplicateIdsAcrossDirectCommandsAndPhysicalClaimsAreRejected()
        {
            var id = Id("37fd1c46-3ab5-495d-a682-14c515e4f107");
            var first = Command(id, new Target()); var second = Command(id, new Target());
            var duplicateDirect = Spec(this, 0, false, Array.Empty<InputContextClaim>(), first, second);
            Assert.Catch<ArgumentException>(() => coordinator.Register(duplicateDirect),
                "Different direct targets must not share one command ID.");
            var claim = new InputContextClaim(new InputRoleId(Guid.Parse("e43b9248-b057-474d-b90c-0bf0c0cb93c1")), physical, first);
            var duplicateMixed = Spec(this, 0, false, new[] { claim }, second);
            Assert.Catch<ArgumentException>(() => coordinator.Register(duplicateMixed),
                "A physical command and a direct command must not collide within one context.");
        }

        [Test]
        public void DirectOnlyRegistrationAddsNoPerformedHandlerToRepresentativeAction()
        {
            var runtime = source.RuntimeActions.FindAction(physical.id);
            Assert.That(runtime, Is.Not.Null);
            int before = PerformedCallbackCount(runtime);
            var direct = Command(Id("37fd1c46-3ab5-495d-a682-14c515e4f110"), new Target());
            using var lease = coordinator.Register(Spec(this, 0, false, Array.Empty<InputContextClaim>(), direct));
            Assert.That(PerformedCallbackCount(runtime), Is.EqualTo(before),
                "A direct-only contribution must not add a performed handler to this representative runtime action.");

            var physicalCommand = Command(Id("37fd1c46-3ab5-495d-a682-14c515e4f111"), new Target());
            var physicalClaim = new InputContextClaim(new InputRoleId(Guid.Parse("e43b9248-b057-474d-b90c-0bf0c0cb93c2")), physical, physicalCommand);
            using (coordinator.Register(Spec(new object(), 1, false, new[] { physicalClaim })))
                Assert.That(PerformedCallbackCount(runtime), Is.EqualTo(before + 1),
                    "The probe must detect the coordinator's actual subscription for a physical claim.");
            Assert.That(PerformedCallbackCount(runtime), Is.EqualTo(before));
        }

        private static InputCommandId Id(string value) => new InputCommandId(Guid.Parse(value));
        private static InputCommand Command(InputCommandId id, Target target, bool visible = true, bool enabled = true)
            => InputCommand.Create(id, target, new InputCommandState(visible, enabled, "fixture"),
                (Target actual, InputCommandOrigin origin, CancellationToken cancellation) =>
                { actual.Origins.Add(origin); return UniTask.FromResult(InputInvocationResult.Invoked); });

        private static InputContextSpec Spec(object owner, int priority, bool modal,
            IReadOnlyList<InputContextClaim> claims, params InputCommand[] directCommands)
        {
            var constructor = typeof(InputContextSpec).GetConstructors().SingleOrDefault(candidate =>
            {
                var parameters = candidate.GetParameters();
                return parameters.Length == 10 && parameters[9].Name == "directCommands" &&
                    typeof(IReadOnlyList<InputCommand>).IsAssignableFrom(parameters[9].ParameterType);
            });
            Assert.That(constructor, Is.Not.Null, "Add a typed directCommands context contribution; do not fabricate an input action.");
            return (InputContextSpec)constructor.Invoke(new object[] { owner,
                new InputContextId(Guid.Parse("4d289654-b86f-4bd6-95b0-4c6e1d272001")),
                priority, modal, true, claims, null, null, CancellationToken.None, directCommands });
        }

        private static int PerformedCallbackCount(InputAction action)
        {
            var field = typeof(InputAction).GetField("m_OnPerformed", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "Installed Input System callback probe must match its source.");
            var callbacks = field.GetValue(action);
            var length = callbacks.GetType().GetProperty("length", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(length, Is.Not.Null);
            return (int)length.GetValue(callbacks);
        }

        private sealed class Target { public readonly List<InputCommandOrigin> Origins = new(); }
    }
}
#endif
