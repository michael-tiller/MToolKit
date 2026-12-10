# Input Actions

`GlyphInputAction` presents a localized action name and the current binding for a Unity UI button. `GlyphInputActionStrip` arranges a screen's actions in an interactive footer. A **Go Back** button can show Escape for a keyboard or B for an Xbox controller through the same authored `UI/Cancel` action. The prompt follows the current device and its effective binding, including player overrides.

## Author an action

1. Use the project's existing Input System action. For example, use `UI/Cancel` for Back and `UI/Submit` for Accept. Keep the keyboard and controller bindings on that action.
2. Author the action caption separately in the project's localization table. **Go Back** names the operation. **Escape** is the optional name of its current control.
3. Place a `GlyphInputAction` on a UI button with TextMeshPro text. Assign separate caption and glyph targets for independent layout, or let the first text child show both. Style the button and its focus and disabled states in the prefab. The control creates the hold outline when needed, and an authored `InputHoldGlyphProgress` can supply custom styling.
4. Choose `Glyph` for the device glyph or `GlyphAndName` for the glyph and its localized control name. Choose this at the native bind call or on the screen's `ResolvedInputActionSet` for contextual actions.

The glyph uses the existing prompt catalog and TMP sprite assets. Keep one binding per control for the intended action. Adding a button or a footer representation requires no extra Input System action or binding. [Input glyphs and localized TMP prompts](InputPrompts.md)

## Connect a contextual action

Register the input claim with the screen's contextual owner and project its state through an `IResolvedInputActionSet`. Use `InputPressActivation` for immediate execution or `InputHoldActivation` for hold-to-confirm. Assign the activation to the claim in the input context profile. The supplied **HoldToConfirm** asset uses half a second and can be replaced with an authored hold policy.

```csharp
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Input.Prompts;

var actions = new ResolvedInputActionSet(coordinator, owner, prompts,
    style: InputPromptStyle.Glyph);
var gestures = new InputDirectGestureRouter(coordinator);

apply.Bind(actions, applyCommand, gestures, owner);
goBack.Bind(actions, backCommand, gestures, owner);
footer.SetActions(new[] { apply, goBack });
```

The screen owns `owner`, `actions`, and the action callbacks. Given `gestures` and `owner`, the control uses `InputDirectGestureAdapter` for pointer and touch activation. Leave the contextual button's Unity `onClick` free of command execution so the gesture owner handles activation once. For an authored tap-and-hold pair, pass the tap command as `command` and its related hold command as `holdCommand`. Use the same action and gesture for both claims.

Set command visibility and enabled state through the context owner. An unavailable visible command remains in the footer with a disabled button. Hidden commands leave space for the remaining actions. Clear a control when releasing that presentation and dispose the resolved set and lease when the screen retires. [Contextual input API](ContextualInput.md)

## Connect a native-owned action

For a screen that already handles native input, bind just the prompt to its exact runtime action. The screen supplies the button callback and owns any timing or gesture policy.

```csharp
var cancel = inputSource.ResolveRuntimeAction(cancelReference.action);
goBack.BindNative(prompts, cancel, "Go Back", captionKey: "Go Back",
    style: InputPromptStyle.GlyphAndName);
goBack.Button.onClick.AddListener(CloseScreen);

// On screen teardown, remove the listener owned by this screen.
goBack.Button.onClick.RemoveListener(CloseScreen);
goBack.Clear();
```

Call `SetAvailability(visible, enabled)` when the screen updates native action availability. Set `showHold: true` for an existing native hold action when showing its progress. That display option leaves the action's input interactions and execution policy with the screen.

## Lay out a footer

- Add `GlyphInputActionStrip` to a layout-group container. Put it in the screen's footer and use the screen's spacing, alignment, and UI scale.
- Put the buttons directly under the strip. Assign them in display order in the Inspector or with `SetActions`. To bind an ordered set of contextual commands, supply the resolved set, the owning lease, the gesture source, and the command IDs to the strip's `Bind` API.
- Keep the localized action caption visible when the binding is unfamiliar or absent. Give focus and disabled states a visual change other than color, such as a border. Leave space for long translations, glyphs plus key names, and the hold graphic at supported UI scales.
- Use a progress outline sized to the binding glyph. Automatic shape uses a circle for controller face-button glyphs and a rectangle for keyboard keycaps. Verify a short release, a full hold, and a rebound key in the consuming screen. [Hold setup](ContextualInput.md#hold-a-shortcut-to-confirm)

Use the same components for standalone shortcuts and footer buttons. For a footer that only announces shortcuts as text, `InputCommandStrip` provides the existing one-line TMP display. [Text command strips](ContextualInput.md#command-strips)
