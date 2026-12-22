using System;
using MToolKit.Runtime.Settings.Enums;
using Serilog;
using Sirenix.OdinInspector;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;

namespace MToolKit.Runtime.Settings.UI
{
  public class ModalButton : MonoBehaviour
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<ModalButton>().ForFeature("Settings.UI"));
    private static ILogger log => logLazy.Value ?? Logger.None;

    [SerializeField]
    [Required]
    private Button primaryButtonPrefab;

    [SerializeField]
    [Required]
    private Button secondaryButtonPrefab;

    [SerializeField]
    [Required]
    private Button positiveButtonPrefab;

    [SerializeField]
    [Required]
    private Button negativeButtonPrefab;

    [ShowInInspector]
    [ReadOnly]
    private Button instance;

    [ShowInInspector]
    [ReadOnly]
    private EModalButtonType type;

    public Button Instance => instance;
    public string Caption { get; private set; }

    public void Setup(EModalButtonType modalButtonType, UnityAction onClick, string text)
    {

      if (instance != null)
      {
        Destroy(instance.gameObject);
      }
      instance = null;

      log.ForGameObject(gameObject).ForMethod().Verbose("Setting up button {2} as {0} with text {1}", modalButtonType, text, gameObject.name);

      Button buttonPrefab = GetButtonPrefab(modalButtonType);
      type = modalButtonType;
      Caption = text;
      instance = Instantiate(buttonPrefab, transform);
      instance.onClick.AddListener(onClick);
      if (instance.GetComponentInChildren<TextMeshProUGUI>() is TextMeshProUGUI label)
        label.SetText(Caption);
    }

    private Button GetButtonPrefab(EModalButtonType modalButtonType)
    {
      log.ForGameObject(gameObject).ForMethod().Verbose("Lookup: {0}", modalButtonType);
      switch (modalButtonType)
      {
        case EModalButtonType.Primary:
          return primaryButtonPrefab;
        case EModalButtonType.Secondary:
          return secondaryButtonPrefab;
        case EModalButtonType.Positive:
          return positiveButtonPrefab;
        case EModalButtonType.Negative:
          return negativeButtonPrefab;
        default:
          log.ForGameObject(gameObject).ForMethod().Error("Unexpected ModalButtonType: {0}", modalButtonType);
          return null;
      }
    }
  }
}
