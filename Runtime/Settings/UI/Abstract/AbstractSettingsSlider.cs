using System;
using MToolKit.Runtime.Settings.Interfaces;
using Sirenix.OdinInspector;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MToolKit.Runtime.Settings.UI.Abstract
{
  public abstract class AbstractSettingsSlider : AbstractSettingsElement, ISettingsSlider
  {
    [SerializeField]
    [Required]
    protected TextMeshProUGUI pct;

    [SerializeField]
    [Required]
    protected Slider slider;

    protected virtual void OnEnable()
    {
      slider.onValueChanged.AddListener(OnSliderValueChangedHandler);
      OnValueChanged -= UpdatePercentageText;
      OnValueChanged += UpdatePercentageText;
    }

    protected virtual void OnDisable()
    {
      slider.onValueChanged.RemoveListener(OnSliderValueChangedHandler);
      OnValueChanged -= UpdatePercentageText;
    }

    public Slider Slider => slider;

    public event Action<float> OnValueChanged;

    public float Value
    {
      get => slider.value;
      set => UpdateSliderValue(value);
    }

    public virtual void ConfigureSlider(string sliderName, float normalizedValue)
    {
      Name = sliderName;
      UpdateSliderValue(normalizedValue);
    }

    public virtual void UpdateSliderValue(float normalizedValue)
    {
      float clamped = Mathf.Clamp01(normalizedValue);
      if (!Mathf.Approximately(slider.value, clamped))
        slider.value = clamped;
      UpdatePercentageText(slider.value);
    }

    protected virtual void OnSliderValueChangedHandler(float value)
    {
      OnValueChanged?.Invoke(value);
    }

    protected virtual void UpdatePercentageText(float value)
    {
      int percentage = Mathf.RoundToInt(value * 100f);
      pct.text = $"{percentage}%";
    }
  }
}