# Hierarchical action menus

Import **Hierarchical Action Menus** from the MToolKit Package Manager samples, import TMP Essentials if needed, open the included `ActionMenuGallery.unity` scene and enter Play Mode. The saved gallery ships presenter and widget prefabs, a host config, semantic themes, reusable actions, and Input System assets. Four root profiles share one starting action set. Additional profiles provide the custom child presenter and accessible list fallback. You do not need to run the generator to open the imported sample.

To create another editable gallery, call `MenuGalleryAssetBuilder.Build("Assets/MyMenuGallery")` with a fresh destination. The **Tools > MToolKit > Samples > Create Action Menu Gallery** command targets `Assets/Samples/MToolKit/<version>/HierarchicalActionMenus`; it refuses that folder once it contains the shipped gallery. Edit the imported assets directly or use a new destination instead of generating over them.

Save any open untitled scene and save or discard existing asset edits before generating. Unity's scene-saving API also writes unrelated dirty persistent assets; the builder therefore refuses those edits before creating output, identifying their paths and preserving their in-memory and on-disk state. Generation creates its temporary objects in a private saved authoring scene, restores the caller's active scene, and explicitly saves only assets in its generated folders. A destination containing generated data is refused before mutation. Importing the Runtime, Editor, and Tests source folders into a fresh destination is supported.

The refusal protects serializable native asset and importer edits. Imported shader/font/texture objects' internal dirty caches are excluded; Unity does not serialize those foreign objects back to their source files.

The four styles open the same initial action hierarchy.

| Profile | Composition |
| --- | --- |
| WheelContextMenu | Native ring with icons and artwork, an information center, and a group of Actions, Workshop, and Equipment wheels. |
| PieContextMenu | Individual buttons arranged around an optional information panel. Submenus replace the buttons and include a Back button. Equipment provides independent controls for the available weapons and ammunition. |
| ListContextMenu | Accessible scrolling list with inline triangle foldouts, checked-state indicators, and shared Back navigation. Equipment shows the active weapon and its rebindable controls. Expand the weapon?s arrow to show its ammunition options. |
| NestedWheelContextMenu | Default; independent parent/child rings, a 120-degree child arc, center information and secondary controls. Build > Doors > Metal doors demonstrates depth beyond two rings. |

Choose **WheelContextMenu** to see the named root sets. The binding above the tab names advances through Actions, Workshop, and Equipment. Switching tabs clears the selection. Aim at an equipment slot to cycle weapons with the glyphs beside its icon. The center option list shows the selected ammunition name, the cycling glyphs, and a row of available ammunition icons.
The Warfare and RPG sprite atlases are bundled under `Icons/PixelIcons` with their CC0 notice. The saved sample uses these copies for its equipment and action artwork.

The wheel's center is a configuration choice. Assign `Prefabs/CustomCenter.prefab` to its profile's `CenterPrefab` for the fully custom `GalleryCenterWidget`, which displays description, resource cost, variant and binding hints. It uses the same wheel profile and action hierarchy.

**Interactions** opens Greet, Chat, and Conversation using the active style. NestedWheel shows the actions on its child arc. Wheel and Pie replace the active ring or buttons, and List expands the branch inline. `ReplacementCards` is an opt-in example of a full presenter override that you can assign to a submenu asset.

Touch and hold the open area to open the current style, or tap a style button. Lifting the opening finger leaves the menu open. Tap an item to enter its submenu or run its action, and tap Back to return one level.

The state is a plain `MenuGalleryState` stored in `MenuContext.Target`. Reusable ScriptableObjects contain definitions only. Preferences includes a noninteractive header, toggle, exclusive choices, and an asynchronous inventory provider. Taking the last inventory item removes that choice on refresh. The disabled recipe displays a structured availability reason. Equipment has independently enabled variant actions, whose refresh updates the center without dismissing the menu.

The side controls change command and secondary availability, invalidate or restore the target, switch MTK themes, and open at a screen edge. Invalidating the target retires the session. Restore the target before opening another menu. At constrained viewport sizes the radial profiles use the configured list fallback. The scene uses a 1600 x 1000 CanvasScaler reference to accommodate the two-ring layout. `CanvasScaler` and `UserUiScaleCanvas` own resolution and preference scaling.

The bottom-left scale controls demonstrate `GlyphInputActionStrip` and `GlyphInputAction`. Click or tap the action text or its glyph to decrease or increase scale immediately. Close the menu to use **Reset scale**. Hold its hit area, Space, or the controller West button for half a second to return to 100%. The keyboard outline follows the keycap, and the controller outline follows the circular face-button glyph. The hint follows the effective binding when you rebind it. The radial menu owns West for paging while it is open.

| Operation | Keyboard/mouse default | Controller default |
| --- | --- | --- |
| Open | Right click or F1 | Select |
| Hold wheel | Hold Tab | Hold left shoulder |
| Aim in radial menus | Mouse | Right stick |
| Directional navigation | Arrows or WASD | D-pad up/down or left stick in lists |
| Confirm / Back / Cancel | Left click or Enter / Right click or Escape / Backspace | Right shoulder or South / East / Start |
| Previous / next weapon in the highlighted slot | Q / E | Left trigger / right trigger |
| Previous / next ammunition | Z / X | D-pad left / right |
| Next wheel tab | R | North face button (Y / Triangle) |
| Next / previous page | Page Down / Page Up | West face button / left stick press |
| Next style | F2 | Right stick press |
| Theme | F8 | Theme button |
| Larger / smaller UI | = / - | |
| Reset scale, with menu closed | Hold Space | Hold West face button (X / Square) |

The gallery uses rebindable Input System actions. The MTK prompt service resolves glyphs for the effective binding and can show a binding name when artwork is unavailable. In the sample, Enter is shared by `Player/Fire` and menu Confirm, and `Player/Move` uses the left stick and WASD. The status counters show whether gameplay input is suspended during the menu and restored after dismissal.

The gallery's held Wheel uses `ReleaseRootLeafToConfirm` both by default and in `Input/HeldGamepadWheel.asset`. Release Tab or the left shoulder with a root command highlighted to execute it. Use the shown confirm binding or click to enter a submenu and confirm a deeper action. The menu stays open when the hold is released on a branch or inside a submenu. NestedWheel uses explicit confirmation. Rebind `Menu/WheelNavigate` or `Menu/RadialNavigate` to the left stick to change radial aim. A device input profile can supply alternate contextual actions or confirmation for selected runtime platforms and device layouts.

The standalone sample ships with `Input/Glyphs/MenuPromptSettings.asset` using glyph-only output. Assign your application's existing `InputPromptSettings` to the gallery before initialization to use its catalog, localized keycaps and controller artwork through the same prompt service. Its editable keyboard recipe reuses MTK's keycap baker; mouse and neutral controller artwork uses MTK's native TMP atlas builder. Atlas names contain the glyph folder's persistent GUID so independent galleries can coexist. Rebake through the saved recipe and preserve those names. Injected application prompt services remain authoritative. Menu items have no confirmation hints. The selected action alone owns the center confirmation glyph; clearing selection unbinds it. Header, center, auxiliary and navigation hints follow runtime rebinding/device changes; action words remain text. Keyboard keycaps use white fill, a black border, and black lettering at their normal scale. Mouse and controller TMP sprite assets use 150% scale. Missing artwork uses the prompt service's readable fallback.

This sample's controller creates and disposes its MTK `InputService`, prompt service and menu host. Its scene-owned `MenuGalleryTheme` implements `IThemeService` without creating or replacing the application's `CurrentTheme` singleton, so additive scene loading does not take global theme ownership. In a game, register `ContextMenuHostService` through the framework plugin and use the application's existing input, prompt, theme and localization services. The sample does not replace an application's rebinding settings UI: all its bindings can be wired into MTK's existing rebinder by the consuming project.

`GalleryCommandDefinitionSO`, `GalleryToggleDefinitionSO`, `GalleryChoiceDefinitionSO` and `GalleryVariantDefinitionSO` demonstrate the protected `CreateAction` extension point. `GalleryChildrenProviderSO` demonstrates cancellation-aware runtime children. `GalleryCenterWidget` intentionally owns its own visuals without global theme opt-in. `GalleryCustomPresenter` demonstrates a complete behavioral/layout replacement. Every optional visual is assigned through public component contracts, rather than framework access to private child transforms.

Every root style renders the same media examples: **Build** has both a compact icon and a full-color image, **Equipment** has only an icon, **Interactions** has only an image, and **Preferences** has neither. The disabled recipe also has both. The same independent image appears in the selected equipment center, an auxiliary variant action, and dynamically generated inventory choices. Icons consume the semantic icon color; images retain their original colors. Both are optional, independent sprite references on action definitions and runtime descriptors. Default item and center prefabs expose separate targets; custom widgets can opt into either.

The icons and supply-crate artwork are generated original PNG sprites. No Asset Store content, UI Extensions or Procedural UI Tool is required. The sample requires the same Unity Input System, TMP and MTK dependencies as the context-menu module.

The installed package's `Documentation~/ContextMenus.md` and `Documentation~/ContextMenusMigration.md` describe authoring, customization and migration. Run `MToolKit.ContextMenus.Samples.Tests.Editor` in Unity's EditMode Test Runner and `MToolKit.ContextMenus.Samples.Tests.PlayMode` in PlayMode. Inspect the saved scene at different viewport sizes and UI scales, and exercise the mouse, keyboard and physical-controller controls above. Include a development-player check for the input and rendering paths you ship. Compiling the source or generating assets alone does not exercise those interactions.
The left column includes Theme and Next style buttons. The bottom-right HUD shows Hold when the menu is closed. An open menu shows the primary Confirm and Back glyphs for the active device. If a primary binding is unavailable, the hint shows the next available binding. Pie submenus put Back in the center. Style and debug information appear at the top right. One glyph-only button above the wheel names cycles to the next tab and wraps to the first. Paging controls appear when the focused menu has multiple pages. Confirm enters a nested submenu, and Back returns to its parent. The center stacks auxiliary actions vertically and shows confirmation while an action is selected.
