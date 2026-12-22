using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MToolKit.Runtime.Input;
using MToolKit.Runtime.Input.Config;
using MToolKit.Runtime.Input.Prompts;
using MToolKit.Runtime.Localization;
using R3;
using Serilog;
using Sirenix.OdinInspector;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;

namespace MToolKit.Runtime.Components
{
  public class KeybindListElement : MonoBehaviour
  {
    private const string EMPTY_BINDING_DISPLAY = "-";
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<KeybindListElement>().ForFeature("Components.KeybindListElement"));
    private static List<KeybindListElement> keybindListElements;
    private static ILogger log => logLazy.Value ?? Logger.None;

    [field: SerializeField]
    [Required]
    public InputActionReference InputActionReference { get; private set; }

    [field: SerializeField]
    public InputBinding.DisplayStringOptions DisplayStringOptions { get; private set; } = InputBinding.DisplayStringOptions.DontUseShortDisplayNames;

    [field: SerializeField]
    [Required]
    public Button Button { get; private set; }

    [field: SerializeField]
    [Required]
    public TextMeshProUGUI TextKeybind { get; private set; }

    [field: SerializeField]
    [Required]
    public TextMeshProUGUI TextButton { get; private set; }

    [field: SerializeField]
    [Required]
    public Image IconButton { get; private set; }

    [field: SerializeField]
    [Required]
    public Button ButtonAlt { get; private set; }

    [field: SerializeField]
    [Required]
    public TextMeshProUGUI TextButtonAlt { get; private set; }

    [field: SerializeField]
    [Required]
    public Image IconButtonAlt { get; private set; }

    [field: SerializeField]
    [Required]
    public Button ButtonGamepad { get; private set; }

    [field: SerializeField]
    [Required]
    public TextMeshProUGUI TextButtonGamepad { get; private set; }

    [field: SerializeField]
    [Required]
    public Image IconButtonGamepad { get; private set; }

    [field: SerializeField]
    public TextMeshProUGUI TextRebindingHint { get; private set; }

    [field: SerializeField]
    public GameObject RebindingOverlay { get; private set; }

    [field: SerializeField]
    public Color NormalButtonColor { get; private set; } = Color.white;

    [field: SerializeField]
    public Color RebindingButtonColor { get; private set; } = Color.yellow;

    [field: SerializeField]
    public Color ConflictButtonColor { get; private set; } = Color.red;

    [field: SerializeField]
    [Required]
    public GamepadIconsData GamepadIconsData { get; private set; }

    private InputRebinderService rebinderService;
    private readonly InputRebindingOwner rebindingOwner = new();
    private IInputRebindingCapture rebindingCapture;
    private Action<bool> rebindingCompleted;
    private IInputPromptService suppliedPrompts;
    private IInputPromptService prompts;
    private InputPromptService ownedPrompts;
    private IDisposable promptSubscription;
    private IDisposable bindingDisplaySubscription;
    private bool initialized;
    private bool refreshing;
    private bool playerMayRebind = true;

    // When the action system re-resolves bindings, we want to update our UI in response
    private static void OnActionChange(object obj, InputActionChange change)
    {
      if (change != InputActionChange.BoundControlsChanged)
        return;

      InputAction action = obj as InputAction;
      InputActionMap actionMap = action?.actionMap ?? obj as InputActionMap;
      InputActionAsset actionAsset = actionMap?.asset ?? obj as InputActionAsset;

      foreach (KeybindListElement component in keybindListElements)
      {
        InputAction referencedAction = component.InputActionReference?.action;
        if (referencedAction == null)
          continue;

        if (referencedAction == action ||
            referencedAction.actionMap == actionMap ||
            referencedAction.actionMap?.asset == actionAsset)
          component.RefreshDisplay();
      }
    }

    public Subject<(KeybindListElement element, int bindingIndex, string newPath)> OnBindingChanged { get; } = new();
    public Subject<(KeybindListElement element, int bindingIndex)> OnRebindingStarted { get; } = new();
    public Subject<(KeybindListElement element, int bindingIndex, bool completed)> OnRebindingCompleted { get; } = new();

    public void Start()
    {
      Button.onClick.AddListener(() => StartRebinding(0));
      ButtonAlt.onClick.AddListener(() => StartRebinding(1));
      ButtonGamepad.onClick.AddListener(() => StartRebinding(2));

      if (!initialized && InputActionReference != null) Initialize(InputActionReference, rebinderService);
    }

    protected void OnEnable()
    {
      keybindListElements ??= new List<KeybindListElement>();
      keybindListElements.Add(this);
      if (keybindListElements.Count == 1)
        InputSystem.onActionChange += OnActionChange;
      if (initialized) { AttachPrompts(); RefreshDisplay(); }
    }

    protected void OnDisable()
    {
      ReleaseRebindingCapture();
      ReleasePrompts();
      if (keybindListElements == null) return;
      keybindListElements.Remove(this);
      if (keybindListElements.Count != 0) return;
      keybindListElements = null;
      InputSystem.onActionChange -= OnActionChange;
    }

    private void OnDestroy()
    {
      ReleaseRebindingCapture();
      ReleasePrompts();
      OnBindingChanged?.Dispose();
      OnRebindingStarted?.Dispose();
      OnRebindingCompleted?.Dispose();
    }

    public void Initialize(InputActionReference inputActionReference, InputRebinderService rebinderService = null,
      IInputPromptService inputPrompts = null)
    {
      ReleaseRebindingCapture();
      ReleasePrompts();
      InputActionReference = inputActionReference;
      this.rebinderService = rebinderService;
      suppliedPrompts = inputPrompts;
      prompts = inputPrompts;
      initialized = true;
      AttachPrompts();
      RefreshDisplay();
    }

    /// <summary>Controls player-facing rebinding independently of whether the action executes.</summary>
    public void SetRebindingPermission(bool allowed)
    {
      playerMayRebind = allowed;
      SetRebindingButtons(allowed && (rebinderService == null || !rebinderService.IsRebinding));
    }

    private void SetRebindingButtons(bool interactable)
    {
      if (Button != null) Button.interactable = interactable;
      if (ButtonAlt != null) ButtonAlt.interactable = interactable;
      if (ButtonGamepad != null) ButtonGamepad.interactable = interactable;
    }

    private void ReleaseRebindingCapture()
    {
      var capture = rebindingCapture;
      var handler = rebindingCompleted;
      rebindingCapture = null;
      rebindingCompleted = null;
      if (capture == null) return;
      if (handler != null) capture.Completed -= handler;
      capture.Dispose();
    }
    private void AttachPrompts()
    {
      promptSubscription?.Dispose();
      bindingDisplaySubscription?.Dispose();
      bindingDisplaySubscription = null;
      if (prompts == null)
        prompts = ownedPrompts = new InputPromptService(actions: InputActionReference?.action?.actionMap?.asset,
          bindingChanges: rebinderService);
      if (isActiveAndEnabled)
      {
        promptSubscription = prompts.Changed.Subscribe(_ => RefreshDisplay());
        if (rebinderService != null)
          bindingDisplaySubscription = rebinderService.OnBindingChanged.Subscribe(change =>
          {
            if (ReferenceEquals(change.action, InputActionReference?.action)) RefreshDisplay();
          });
      }
    }

    private void ReleasePrompts()
    {
      promptSubscription?.Dispose();
      promptSubscription = null;
      bindingDisplaySubscription?.Dispose();
      bindingDisplaySubscription = null;
      ownedPrompts?.Dispose();
      ownedPrompts = null;
      prompts = suppliedPrompts;
    }

    /// <summary>
    ///   Get the action and ensure it has at least 3 bindings for Primary/Secondary/Gamepad slots
    /// </summary>
    /// <param name="action"></param>
    /// <returns></returns>
    public bool ResolveAction(out InputAction action)
    {
      action = InputActionReference?.action;
      if (action == null)
        return false;

      // Ensure we have at least 3 bindings for Primary/Secondary/Gamepad
      while (action.bindings.Count < 3)
        action.AddBinding();

      return true;
    }

    public void RefreshDisplay()
    {
      if (refreshing || InputActionReference?.action == null) return;
      refreshing = true;
      try
      {
        InputAction action = InputActionReference.action;

        // Update main display
        if (TextKeybind != null) TextKeybind.text = prompts != null
          ? prompts.Localize(action.name, action.name) : LocalizationHelper.GetLocalizedString(action.name);

        // Update individual binding displays with icons when available
        UpdateBindingDisplayWithIcons(0, TextButton, IconButton);
        UpdateBindingDisplayWithIcons(1, TextButtonAlt, IconButtonAlt);
        UpdateBindingDisplayWithIcons(2, TextButtonGamepad, IconButtonGamepad);
      }
      finally { refreshing = false; }
    }

    private void UpdateBindingDisplay(int bindingIndex, TextMeshProUGUI textComponent)
    {
      if (textComponent == null) return;

      InputAction action = InputActionReference?.action;
      if (action == null || bindingIndex >= action.bindings.Count)
      {
        textComponent.text = EMPTY_BINDING_DISPLAY;
        return;
      }

      string displayString = InputPromptBindingDisplay.Resolve(prompts, action, bindingIndex,
        DisplayStringOptions, textComponent.font, GamepadIconsData);
      textComponent.richText = true;
      textComponent.text = displayString;
    }

    /// <summary>
    ///   Update binding display with gamepad icons when available
    /// </summary>
    /// <param name="bindingIndex">The binding index</param>
    /// <param name="textComponent">The text component to update</param>
    /// <param name="iconComponent">The icon component to update</param>
    private void UpdateBindingDisplayWithIcons(int bindingIndex, TextMeshProUGUI textComponent, Image iconComponent)
    {
      if (textComponent == null) return;

      InputAction action = InputActionReference?.action;
      if (action == null || bindingIndex >= action.bindings.Count)
      {
        textComponent.text = EMPTY_BINDING_DISPLAY;
        textComponent.gameObject.SetActive(true);
        if (iconComponent != null) iconComponent.gameObject.SetActive(false);
        return;
      }

      string displayString = InputPromptBindingDisplay.Resolve(prompts, action, bindingIndex,
        DisplayStringOptions, textComponent.font, GamepadIconsData);
      textComponent.richText = true;

      Sprite icon = null;
      if (iconComponent != null && !InputPromptBindingDisplay.UsesSprite(displayString))
      {
        action.GetBindingDisplayString(bindingIndex, out string deviceLayoutName, out string controlPath, DisplayStringOptions);
        icon = InputPromptBindingDisplay.Icon(prompts, GamepadIconsData, deviceLayoutName, controlPath);
      }

      if (icon != null)
      {
        // Hide text and show icon
        textComponent.gameObject.SetActive(false);
        iconComponent.sprite = icon;
        iconComponent.gameObject.SetActive(true);
      }
      else
      {
        // Show text and hide icon
        textComponent.text = displayString;
        textComponent.gameObject.SetActive(true);
        if (iconComponent != null) iconComponent.gameObject.SetActive(false);
      }
    }

    private void StartRebinding(int bindingIndex)
    {
      if (!playerMayRebind) return;
      if (!ResolveAction(out InputAction action))
      {
        log.Error("Cannot start rebinding: Could not resolve action");
        return;
      }

      if (rebinderService == null)
      {
        log.Error("Cannot start rebinding: InputRebinderService not found");
        return;
      }

      // bindingIndex: 0=Primary, 1=Secondary, 2=Gamepad
      if (bindingIndex < 0 || bindingIndex >= 3)
      {
        log.Error($"Invalid binding index: {bindingIndex}. Must be 0 (Primary), 1 (Secondary), or 2 (Gamepad)");
        return;
      }

      PerformInteractiveRebind(action, bindingIndex);
    }

    private void PerformInteractiveRebind(InputAction action, int bindingIndex)
    {
      // Register the action if not already registered
      rebinderService.RegisterAction(action);

      if (!rebinderService.TryStartScopedRebinding(rebindingOwner, action, bindingIndex, out var capture, new[] { "Mouse" })) return;
      rebindingCapture = capture;
      Action<bool> handler = null;
      handler = completed =>
      {
        if (!ReferenceEquals(rebindingCapture, capture)) return;
        capture.Completed -= handler;
        rebindingCapture = null;
        rebindingCompleted = null;
        ShowRebindingState(false, bindingIndex, !completed);
        RefreshDisplay();
        OnRebindingCompleted.OnNext((this, bindingIndex, completed));
      };
      rebindingCompleted = handler;
      capture.Completed += handler;
      if (capture.Result.HasValue) { handler(capture.Result.Value); return; }
      try
      {
        ShowRebindingState(true, bindingIndex);
        OnRebindingStarted.OnNext((this, bindingIndex));
      }
      catch
      {
        if (ReferenceEquals(rebindingCapture, capture)) ReleaseRebindingCapture();
        throw;
      }
    }

    /// <summary>
    ///   Remove currently applied binding overrides for all three slots (Primary/Secondary/Gamepad).
    /// </summary>
    public void ResetToDefault()
    {
      if (!ResolveAction(out InputAction action))
        return;

      // Reset all three binding slots
      for (int i = 0; i < 3 && i < action.bindings.Count; i++)
        if (action.bindings[i].isComposite)
          // It's a composite. Remove overrides from part bindings.
          for (int j = i + 1; j < action.bindings.Count && action.bindings[j].isPartOfComposite; ++j)
            ResetBindingOverride(action, j);
        else
          ResetBindingOverride(action, i);
      RefreshDisplay();
    }

    /// <summary>
    ///   Remove currently applied binding overrides for a specific slot.
    /// </summary>
    /// <param name="slotIndex">0=Primary, 1=Secondary, 2=Gamepad</param>
    public void ResetSlotToDefault(int slotIndex)
    {
      if (!ResolveAction(out InputAction action))
        return;

      if (slotIndex < 0 || slotIndex >= 3 || slotIndex >= action.bindings.Count)
        return;

      if (action.bindings[slotIndex].isComposite)
        // It's a composite. Remove overrides from part bindings.
        for (int i = slotIndex + 1; i < action.bindings.Count && action.bindings[i].isPartOfComposite; ++i)
          ResetBindingOverride(action, i);
      else
        ResetBindingOverride(action, slotIndex);
      RefreshDisplay();
    }

    private void ResetBindingOverride(InputAction action, int index)
    {
      if (rebinderService != null) rebinderService.RemoveBindingOverride(action, index);
      else action.RemoveBindingOverride(index);
    }

    /// <summary>
    ///   Show or hide rebinding state UI
    /// </summary>
    /// <param name="isRebinding">Whether rebinding is in progress</param>
    /// <param name="bindingIndex">The binding index being rebound</param>
    /// <param name="hasConflict">Whether there was a conflict</param>
    private void ShowRebindingState(bool isRebinding, int bindingIndex = -1, bool hasConflict = false)
    {
      if (isRebinding)
      {
        // Show rebinding overlay
        if (RebindingOverlay != null)
          RebindingOverlay.SetActive(true);

        // Update rebinding hint text
        if (TextRebindingHint != null)
        {
          TextRebindingHint.gameObject.SetActive(true);

          InputAction action = InputActionReference?.action;
          string slotName = bindingIndex switch
          {
            0 => "Primary",
            1 => "Secondary", 
            2 => "Gamepad",
            _ => "Unknown"
            };

          // If it's a part binding, show the name of the part in the UI like RebindActionUI does
          string partName = "";
          if (action != null && bindingIndex < action.bindings.Count && action.bindings[bindingIndex].isPartOfComposite)
            partName = $"Binding '{action.bindings[bindingIndex].name}'. ";

          TextRebindingHint.text =
            $"{partName}{LocalizationHelper.GetLocalizedString("Press any key to rebind")} {LocalizationHelper.GetLocalizedString(slotName)} {LocalizationHelper.GetLocalizedString("slot")}...";
        }

        // Highlight the button being rebound
        SetButtonHighlight(bindingIndex, true);

        // Disable all buttons during rebinding
        SetRebindingButtons(false);
      }
      else
      {
        // Hide rebinding overlay
        if (RebindingOverlay != null)
          RebindingOverlay.SetActive(false);

        // Hide rebinding hint
        if (TextRebindingHint != null)
          TextRebindingHint.gameObject.SetActive(false);

        // Reset button highlights
        SetButtonHighlight(-1, false);

        // Re-enable all buttons
        SetRebindingButtons(playerMayRebind);

        // Show conflict message if there was a conflict
        if (hasConflict && TextRebindingHint != null)
        {
          TextRebindingHint.gameObject.SetActive(true);
          TextRebindingHint.text = $"{LocalizationHelper.GetLocalizedString("Binding conflict!")} {LocalizationHelper.GetLocalizedString("Key already in use.")}";
          TextRebindingHint.color = ConflictButtonColor;

          // Hide the conflict message after 2 seconds
          StartCoroutine(HideConflictMessageAfterDelay(2f));
        }
      }
    }

    /// <summary>
    ///   Set visual highlight on a specific button
    /// </summary>
    /// <param name="bindingIndex">The binding index to highlight (-1 for none): 0=Primary, 1=Secondary, 2=Gamepad</param>
    /// <param name="highlight">Whether to highlight or reset</param>
    private void SetButtonHighlight(int bindingIndex, bool highlight)
    {
      Color targetColor = highlight ? RebindingButtonColor : NormalButtonColor;

      switch (bindingIndex)
      {
        case 0: // Primary
          Button.targetGraphic.color = targetColor;
          break;
        case 1: // Secondary
          ButtonAlt.targetGraphic.color = targetColor;
          break;
        case 2: // Gamepad
          ButtonGamepad.targetGraphic.color = targetColor;
          break;
        default:
          // Reset all buttons
          Button.targetGraphic.color = NormalButtonColor;
          ButtonAlt.targetGraphic.color = NormalButtonColor;
          ButtonGamepad.targetGraphic.color = NormalButtonColor;
          break;
      }
    }

    /// <summary>
    ///   Hide conflict message after a delay
    /// </summary>
    /// <param name="delay">Delay in seconds</param>
    private IEnumerator HideConflictMessageAfterDelay(float delay)
    {
      yield return new WaitForSeconds(delay);
      if (TextRebindingHint != null)
      {
        TextRebindingHint.gameObject.SetActive(false);
        TextRebindingHint.color = NormalButtonColor;
      }
    }

    /// <summary>
    ///   Get gamepad icon for a given device layout and control path
    /// </summary>
    /// <param name="deviceLayoutName">The device layout name</param>
    /// <param name="controlPath">The control path</param>
    /// <returns>Sprite icon or null if not found</returns>
    private Sprite GetGamepadIcon(string deviceLayoutName, string controlPath)
    {
      if (GamepadIconsData == null || string.IsNullOrEmpty(deviceLayoutName) || string.IsNullOrEmpty(controlPath))
        return null;

      return GamepadIconsData.GetIcon(deviceLayoutName, controlPath);
    }
  }
}
