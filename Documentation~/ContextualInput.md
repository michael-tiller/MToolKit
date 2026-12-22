# Contextual input API

MToolKit 1.22.0 provides typed contextual input, scoped ownership, and resolved command state.
Dirigible PR #74 integrates these APIs with its authored actions and Settings UI. Its downstream
handoff records the accepted dependency commit and proof for the consuming build.

## Execution identity

Dirigible owns `Assets/_Dirigible/Config/InputSystem_Actions.asset`, its `.inputactions` mirror and player overrides. `InputService.Initialize` clones the configured canonical asset; `IInputActionSource.RuntimeActions` is the execution instance. `ResolveRuntimeAction(authoredAction)` recognizes an action by its actual membership in the authored source and returns its runtime counterpart. It leaves the runtime action and unrelated foreign actions alone, even if a foreign asset has matching GUIDs. Do not compare GUIDs as a substitute for object ownership, or subscribe to the authored asset expecting the clone's callbacks. `InputActionReference.Set(asset, mapId.ToString(), actionId.ToString())` supports assets whose map has a null `asset` back-reference; inspect the result's actual `.action`.

Do not assume assigning `InputSystemUIInputModule.actionsAsset` safely rewrites individual references: Unity remaps by names. `NativeUiInputBoundary` resolves each authored module reference through the supplied source and retains deliberately foreign references. Dirigible's `UiRootNativeInputBridge` installs that boundary on its authored endpoint. Native capture, transition and production-route evidence remain subject to the focused checks recorded in the Dirigible closeout; this draft does not claim complete acceptance.

## Roles, templates and defaults

`InputRoleId`, `InputGestureId`, `InputCommandId`, `InputContextId` and `InputActionSlotId` are distinct value types. `InputStandardRoles` includes Navigate, Point, Scroll, Submit, Back, DismissAll, Previous, Next, PreviousSecondary, NextSecondary, Auxiliary, Additional, FurtherAuxiliary1, FurtherAuxiliary2, CategoryPrevious, CategoryNext, VariantPrevious, VariantNext and OpenContext. Their precise GUIDs are in `Runtime/Input/InputStandardRoles.cs` and matching `Runtime/Input/Profiles/Roles/*.asset`; they must remain stable. Back is `UI/Cancel`, never a second UI/Back action.

`Runtime/Input/Profiles/GenericMenu.asset` is an `InputContextProfileTemplate`. Each typed role maps to an `InputActionSlotId`; the project supplies `IReadOnlyDictionary<InputActionSlotId, InputActionReference>` and calls `TryResolve(source, slots, out bindings)`. Resolution is all-or-nothing and returns `InputResolvedProfileBinding` values with role, actual action, gesture, activation, policy and conflict actions. The template's physical defaults are authoring metadata, not an instruction to alter actions or player overrides. `ProjectAuthoredComposite` and `ProjectAuthoredPointer` preserve existing processed navigation and pointer sources. `InputContextProfile` remains available for directly authored action references. `TryGetBinding` / `InputTemplateBinding.TryGetRole` let the caller inspect the template; additional role assets can extend the vocabulary.

| Operation | Keyboard primary / alternate | Xbox position |
| --- | --- | --- |
| Submit | Enter / Numpad Enter | A, south |
| Back (`UI/Cancel`) | Escape / Backspace | B, east |
| Auxiliary | Space / unassigned | X, west |
| Additional | F / unassigned | Y, north |
| Further auxiliary 1 | Ctrl / unassigned | left-stick click |
| Further auxiliary 2 | Tab / unassigned | right-stick click |
| Previous | Q / Page Up | LB |
| Next | E / Page Down | RB |
| Previous secondary | Z / unassigned | LT |
| Next secondary | X / unassigned | RT |
| Navigate | WASD / arrow-key composite | left/right sticks and D-pad; joystick stick also supported |
| Point | mouse/pen position; touchscreen touch position | — |
| Click | mouse left, pen tip, touchscreen touch press | XR controller trigger |
| RightClick | mouse right | — |
| MiddleClick | mouse middle | — |
| ScrollWheel | mouse scroll | — |
| TrackedDevicePosition | — | XR controller position |
| TrackedDeviceOrientation | — | XR controller rotation |
| AnyKey | keyboard any key / mouse left | gamepad south |
| UI/Pause | Escape | gamepad Start |

The separate existing `Shared/Pause` action also uses Escape and must participate in the game ownership boundary. The authored generic Next default changed R to E. The action ID and editable three-slot layout are preserved; a saved player R override remains an override. Submit/Cancel retain their explicit slots and `ContextualForeignUsage` aliases. Navigate retains keyboard composites, gamepad sticks/D-pad and joystick; Point/Click retain mouse, pen, touch and XR sources; scrolling and tracked-device actions stay in the project asset. Device-family and localized glyph presentation belongs to `IInputPromptService`.

`Tests/Editor/Runtime/Input/Fixtures/ContextReference.asset` is a reference profile for a different context: Tab/LB opens, R/RB changes category, Q/E and LT/RT select variants, Z/X and D-pad left/right supply secondary navigation. It is an authored mapping example, not an active procedural menu and not a global replacement for the generic mapping. Different meanings need separate roles and context registrations; alternate physical bindings of one action do not create additional contextual commands.

## Registration and disposal

A claim combines an actual action with a typed command target and state. This is the current public shape; `source`, `coordinator`, `profile`, `role`, `owner`, and stable IDs below are supplied by the application:

```csharp
if (!profile.TryResolve(source, role, out var binding))
    throw new InvalidOperationException("Input profile is incomplete.");

var command = InputCommand.Create(commandId, owner,
    new InputCommandState(visible: true, enabled: true, label: "Next"),
    (MyView target, InputCommandOrigin origin, CancellationToken token) =>
        target.SelectNextAsync(origin, token));

var claim = new InputContextClaim(binding.Role, binding.Action, command,
    binding.Gesture, binding.Activation, binding.Conflicts);
var lease = coordinator.Register(new InputContextSpec(owner, contextId,
    priority: 10, modal: false, focused: true, claims: new[] { claim }));
// Retain lease for exactly the view's lifetime; dispose it when the view retires.
```

The command callback returns `UniTask<InputInvocationResult>`. Contribute focused-item commands through a focused child `InputContextSpec` with its parent lease, rather than rebuilding the view's navigation. Roles and command IDs must be distinct within one registration. Modal ownership covers lower contexts; `InputPropagation.Stop` is the default and `ContinueAfterInvocation` is explicit. Unavailable owned operations do not automatically fall through. `TryReplace` replaces a registration generation; a lease implementing `IInputContextStateUpdaterSource` can capture an `IInputContextStateUpdater` for non-retiring state updates. Old updater authority cannot update a replacement generation. A focused descendant with a competing claim takes precedence over its ancestor; otherwise higher priority wins and the newer registration wins a priority tie. Calls and disposal must occur on the owner thread; cancellable context lifetimes require an available `IInputOwnerDispatcher`.

`ResolvedInputActionSet` combines a coordinator, view lease and `IInputPromptService`; observe `.Current` and `.Changed`. Each `ResolvedInputCommand` exposes its generation-bound `Handle`, stable command/role, actual target, effective binding and binding identity, localized label and prompt, visibility, enabled state, disabled explanation, activation metadata and lifetime. `ResolvedActivationState` supplies phase, start, deadline, optional progress and cancellation reason when the relevant activation reports them. `Unknown` remains possible for commands without reported activation state. Dispose the action set with the view and do not retain handles across changed ownership generations.

For a validated direct invocation, call `TryInvokeAsync(handle, InputCommandOrigin.Pointer)` or `.Touch` on the resolved action set. Use `InputContextSpec(..., directCommands: ...)` for commands that have no physical action, such as a touch-only button. Their resolved commands have no role or binding. Calls with Pointer or Touch origin on `InputReleaseCommitActivation` or `InputTapHoldActivation` return `Unavailable` until the caller uses the gesture API. The authoritative callback validates domain state at invocation time.

## Command strips

Use `GlyphInputActionStrip` for interactive footers with buttons, device glyphs, and gesture progress. [Input Actions](InputActions.md)

Add `InputCommandStrip` to your footer's TextMeshPro UI text. Style and position that text as you would any other footer. Set the separator and disabled opacity on the strip. You can use right alignment and disable wrapping for a bottom-right command line.

```csharp
var commands = new ResolvedInputActionSet(coordinator, owner, prompts, style: InputPromptStyle.Glyph);
commandStrip.Configure(commands);
```

The strip uses the command owner's localized labels, current device glyphs, and availability. It keeps the contribution order, skips hidden commands, and dims disabled ones. A paired tap and hold shares one slot. The slot shows the hold command during progress and after completion until release, then returns to the tap command.

The view disposes the resolved action set with its input lease. Use the existing command and gesture APIs for activation from your screen controls.

## Gestures, native UI and gameplay

`InputPressActivation`, `InputReleaseCommitActivation`, `InputTapHoldActivation`, `InputRepeatActivation` and `InputContinuousValueActivation` are authored types. `InputValueClaim.Create<TTarget,TValue>` handles processed values; pass `InputRepeatActivation` explicitly for repeat. For physical actions, tap/hold uses two semantic roles sharing one gesture and action; a completed hold suppresses its competing tap. Press, release, hold progress, repeat and cancellation are reported through the resolved state where supported. Action disable, context retirement, focus/device loss and cancellation must not be treated as a successful release-to-commit. Input System monitors, timers and scoped callbacks drive these behaviors; virtual-device tests are not physical acceptance.

### Hold a shortcut to confirm

Use the supplied **HoldToConfirm** asset or create one under **MToolKit → Input → Activation → Hold to Confirm**. Assign it to a single command's activation in its input context profile. The default duration is half a second. The gesture invokes once at the deadline and can be retried after release. Early release, owner retirement, and focus or device loss clear an unfinished hold. Keep the action's keyboard and controller bindings in the project's Input System asset so rebinds use the same gesture.

For a mouse- or touch-operable shortcut, put an `InputDirectGestureAdapter` on the interactive control and configure it with the same input owner and command ID. Route the control through that adapter so a regular click cannot commit a hold-required command. Trusted scripted calls can use the explicit programmatic origin.

Add `InputHoldGlyphProgress` on a sibling RectTransform behind the existing TMP binding glyph. Size the track to leave room around the glyph. Assign an optional localized **Hold** label and set the progress graphic's color, track color, and thickness. Use **Automatic** for circular gamepad face buttons and rectangular keycaps. Choose **Circle** or **Rectangle** for a custom glyph set.

```csharp
var commands = new ResolvedInputActionSet(coordinator, owner, prompts, style: InputPromptStyle.Glyph);
holdProgress.Configure(commands, restoreDefaultsCommand);
directGesture.Configure(directGestureSource, owner, restoreDefaultsCommand);
```

Dispose the resolved action set with the input owner. The progress track uses its current binding and reported activation state, including the hold command of a paired tap/hold gesture. This lets the same widget follow a rebound glyph without owning input or running a separate timer.

### Transfer a held opening gesture

For a hold-open interaction, call `InputGestureTransferCoordinator.TryTransfer(openingOwner, gesture, destinationOwner, releaseCommand, cancellationCommand)` during the opening command. The opening button must still be held, both leases active, and the destination command available. The destination may suppress the opening gameplay action as part of acquiring modal ownership. An independent cancellation, including cancellation delivered before the action-disable notification, prevents transfer. Replacements retire the old destination generation, and a successful transfer never replays the press. Handle a false result without committing a release.

```csharp
var transfer = new InputGestureTransferCoordinator(coordinator);
bool accepted = transfer.TryTransfer(openingLease, openingGestureId,
    destinationLease, releaseCommandId, cancellationCommandId);
// If false, keep the destination's existing ownership and cancellation policy.
```

`InputDirectGestureRouter` implements `IInputDirectGestureSource`. `TryBegin` takes the context lease, command ID, Pointer or Touch origin, and an `InputDirectContact` for the EventSystem, device, and contact. `ConfirmClickAsync` is a confirmation from the caller. For Unity controls, use `InputDirectGestureAdapter`, which requires the matching native up/click and physical release, and avoid wiring a second `Button.onClick` invocation. Press can invoke immediately, paired tap and hold use their authored timing and independent availability, and a completed hold suppresses the tap. Call `Cancel(reason)` or dispose an unconfirmed handle when the owner or contact retires.

`NativeUiInputBoundary` owns an explicitly supplied EventSystem and InputSystemUIInputModule. `AcquireNavigationOwnership(NativeUiNavigationOperations.Cancel)` temporarily detaches native Cancel while leaving Move, Submit, pointer, touch and selected updates available. `AcquireNavigationOwnership()` gates all native navigation via the EventSystem while leaving pointer processing available. Its neutral/transition fence delays exposure after a held gesture. Call `SetDesiredNavigationEnabled` for a desired-state change during ownership and `NotifyEndpointStateChanged` when endpoint/routing activation changes. Dispose each lease and the boundary with their owner. The Dirigible UIRoot bridge observes ownership of its exact Cancel action and acquires all-navigation ownership during rebinding capture.

`INativeFocusViewInstaller.Install(Transform)` installs scoped relays for existing TMP and legacy input fields in that subtree. Hold and dispose the returned idempotent scope for the subtree lifetime; call `Install` again for controls created later. Installation reconciles an already-selected field, and `NavigationService` installs the view scope before showing it and retires it with the view. The installer uses the active EventSystem and associates a focused field with an enclosing active modal by owner ancestry; it fails closed if that association cannot be established. New claims are installed before previous claims retire during a focus replacement. This is source behavior, not blanket evidence for every canvas, field state or physical device. A focused native-field test passed for one callback order; the remaining focused-field, navigation and production-view cases must be reconciled with their actual evidence before acceptance.

`IInputOwnershipSource.Ownership` exposes `TrackGameplayAction`/`TrackGameplayMap`, `SetDesiredAction`/`SetDesiredMap`, `AcquireModal` and `AcquireCapture`. The game must report its current desired mode rather than restore an old map-enable snapshot. Conflicting gameplay consumers must participate in the same execution boundary (`Ownership.Conflicts.IsConsumed` or `InputGatedActionGateway` as applicable). A declaration of owned sharing is not proof that all real consumers are gated; `InputVerifiedSharingPolicy` is currently an inert exemption scaffold and must not be documented as authorizing a conflict exemption.

For a gameplay fallback that reads a physical control outside an `InputAction`, retain the scope returned by `TrackGameplayControl(control)` and check `IsGameplayControlEligible(control)` before acting on that exact control. Multiple scopes coexist, and retiring one does not clear another's registration or an existing held-control fence. Replace the registration when the device/control changes. Modal and capture transitions quarantine tracked held controls until neutral; an absent, unregistered or quarantined control is ineligible. The focused virtual-mouse tests cover the three integrated game fallbacks and nested/device-loss behavior, not every other physical input consumer.

## Rebinding and availability

`InputRebinderService` resolves source-owned references, exposes `StartInteractiveRebinding`, `CancelRebinding`, `RemoveBindingOverride`, `ResetActionBindings`, `BindingChanges` and scoped `RegisterBindingPolicy`. Internal bindability, settings visibility and player permission are separate policy fields. `IInputBindingConflictPolicy` / `InputCoexistenceCatalog` describe possible coexistence; unknown combinations remain conservative. The current Dirigible catalog declares a specific `Colony/ToolDig` and `ARPG/Interact` pair; it does not establish blanket map-wide exclusivity. `ResolveBindingConflict` writes an empty path override to suppress the binding; resetting an override restores its authored default. Use the existing `InputSettingsModule` transaction/JSON and migration profiles, not a second store. `InputSettingsInitializer` borrows the settings transaction rebinder only when the configured action asset resolves by exact membership to the entire transaction; a genuinely foreign asset receives an independent rebinder. It retains an injected `IInputPromptService`, and its rows observe their own rebinder. See `IInputPromptActionWatch.WatchAction` for scoped observation of foreign actions by a prompt service that receives the relevant binding-change source.

A settings view or other capture owner creates a distinct `InputRebindingOwner` and asks the existing service for a handle:

```csharp
var owner = new InputRebindingOwner(); // retain with the owning view
if (rebinder.TryStartScopedRebinding(owner, action, bindingIndex, out var capture))
{
    capture.Completed += HandleResult; // Action<bool>: true means a completed rebind
    if (capture.Result.HasValue) HandleResult(capture.Result.Value); // synchronous completion
    // Retain capture until completion or until its owner is disabled/destroyed.
}
```

`IInputRebindingCapture.IsActive`, nullable `Result`, `Completed` and idempotent `Dispose()` refer to one capture generation, including composite parts. A rejected competing start does not acquire a handle; a stale handle must not cancel a later capture, even on the same action and binding. Subscribe and inspect `Result` on the owning thread. The legacy `CancelRebinding()` is global; it is not an owner-scoped teardown API. A row that owns a capture must retire it on disable, destruction, or reuse. The rebinder does not configure Escape as a built-in cancellation binding; an owner that supplies a cancellation affordance must explicitly retire its own handle. Register scoped conflict and binding policies with the same rebinder that owns the execution action.

The non-menu Dirigible consumer is `KeybindActionMapTabs` inside the settings input subview. It contributes Previous and Next commands and direct tab commands to the coordinator while that subview is active. Previous/Next stops at the first and last section instead of wrapping; an edge is consumed as a no-op. A selected active, interactable TMP or legacy text field makes these tab commands unavailable. `SettingsView` separately owns semantic Back against the existing Cancel action and its Shared/Pause conflict. Pending ordinary and timed Settings confirmations keep modal ownership until the exact popup receives its lease or navigation retires the cancelled/failed placement.
Dirigible's `ActionRequestInputCommandFactory.Create` invokes the authoritative `IActionInvocationService`, which revalidates the captured request at invocation. `ActionRequestInputAvailabilityBinding` takes an existing context lease, invocation service, `ActionRequestInputAvailabilityEntry` list and an injected owner-thread `R3.Observable<Unit>`; invalidation reevaluates and updates that generation without moving roles. Consumers must compose *all* relevant context, catalog and feature-owned eligibility events: there is no generic domain event proving every handler change. Its focused 10/10 fixture result is at the separately retained source snapshot; live feature wiring remains incomplete.

## Modal placement

Use `IModalService.CreateModalView<T>` with `postInit` to attach ownership to the exact
initialized popup. `ITimedModalInitializationService` offers the same handoff for a
timed popup. Keep an opening lease until the callback attaches the popup's lease or
creation returns after cleanup. Cancel the creation token if its owner retires.
Navigation stages new modals inactive through injection, and retires the exact placed
view when creation is cancelled or initialization fails.

`InputContinuousValueActivation` describes authored metadata. For executable value
claims, use `InputValueClaim.Create` with the processed value and optional repeat
policy. Digital claims use the provided press, release, or tap/hold activation types.

## Evidence

The Dirigible closeout records focused Unity results for the shared gesture, Settings, native capture,
and prompt behavior at their actual input revisions. The native tests use Unity's native module with
virtual devices. Review the consuming build's proof and hardware acceptance separately.
