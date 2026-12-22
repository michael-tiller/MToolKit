# Native UI focus

The navigation service determines which view receives input. `NavigationSystem.Focus` reports the owning view, its current valid selection, and its remembered, default, and available recovery targets. `GetOpenFocusScopes()` includes covered stack entries and active scene views so diagnostics can distinguish open, visible, and input-owning views.

Native Move, Submit, and Cancel establish navigation intent. Native pointer actions establish direct intent. The framework uses the current EventSystem and its configured Unity Input System bindings, so keyboard and controller navigation share the same focus rules. Mouse and touch can interact with controls directly. An input that arrives without a valid target can establish selection after native dispatch. A fresh Submit activates the recovered selection.

## Authoring a view

1. Register the view as usual with the navigation canvas that owns it. Set `Default Navigation Target` in the View inspector if the initial choice needs to differ from the first eligible native selectable.
2. For a view with stable selection semantics, use `GetNavigationSelection()` before changing the list to read the current or remembered target in that scope. Override `FindNavigationRecoveryTarget(previousSelection)` to propose a replacement. For example, resolve the selected item by its data ID after rebuilding a list, then use the adjacent visible item if that ID has been removed. Return an active, interactable selectable under the current view.
3. Call `NotifyNavigationTargetsChanged()` after programmatic changes such as a filter, rebuild, or subview switch. The navigation service validates the latest selection once after the UI transition. Lifecycle changes on the selected object also trigger validation. A subsequent native navigation action validates silent changes to Unity's `Selectable.enabled` property.
4. Use the existing native text-focus installer for editable input fields and the consumer's controller text entry flow. Keep the selected field in its original scope when launching a picker. A child modal covers its parent until popped, then the stack can restore the parent's selection.

Recovery preserves a valid current target. If it is invalid, recovery tries the remembered target, the view's proposed replacement, the authored default, and then the first eligible selectable in that scope. An empty scope can have no selection. A direct pointer gesture does not generate fallback selection. A remembered valid selection can be restored when the screen returns to the top.

When a recovered target is inside a scroll view, the existing scroll-on-select component reveals it when layout is ready. The navigation service respects the native input fence during contextual ownership and ensures recovered selections stay within the owning view.

## Scene-owned views

Register an embedded modal screen with `NavigationSystem.RegisterSceneView(this)` after showing it. Dispose the returned registration when closing or disabling the view. The scene keeps responsibility for the object's lifetime. Stacked screens and modals take precedence and the last registered eligible scene view receives input when the stacks have no eligible view.

Use `CanReceiveScreenInput` and `ScreenInputChanged` to control commands and hints. The owning view uses the navigation service's existing gameplay suppression. Call `RequestNavigationFocus()` if the view opens from a navigation shortcut such as a dedicated Pause binding. A pointer-driven opener can leave selection to direct interaction and the next navigation action.

For a scene window that can stay open while gameplay continues, use `NavigationService.RegisterNonmodalFocus(view)`. Registration makes the window visible to focus diagnostics. An explicit `FocusNonmodalView(view)` request or a completed native primary click inside it grants input ownership. Switching between open windows keeps the others clickable. A primary click outside the registered windows releases focus after the gesture. A stacked screen or an exclusive scene view takes precedence.
