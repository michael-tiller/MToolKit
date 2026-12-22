using System;
using MToolKit.Runtime.Settings.BoundSettings;
using MToolKit.Runtime.Settings.UI.Abstract;
using R3;
using Serilog;
using UnityEngine;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;

namespace MToolKit.Runtime.Settings.UI
{
  /// <summary>
  ///   Concrete implementation of GenericSliderWithLabel for controlling the master volume.
  ///   Handles binding to the reactive master volume setting and updating it when the slider changes.
  /// </summary>
  public class FloatBoundElementSlider : AbstractSettingsSlider
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<FloatBoundElementSlider>().ForFeature("Settings.UI"));
    private static ILogger log => logLazy.Value ?? Logger.None;
    // Caches the last slider value to prevent duplicate updates.
    private float previousSliderValue;
    // Subscription to the reactive setting.
    private IDisposable reactiveSubscription;
    // Holds the reactive setting this slider is bound to.
    public FloatBoundReactiveSetting FloatBoundReactiveSetting { get; set; } = new();

    protected override void OnEnable()
    {
      base.OnEnable();
      ObserveSetting();
    }

    protected override void OnDisable()
    {
      StopObserving();
      base.OnDisable();
    }

    private void OnDestroy() => StopObserving();

    /// <summary>
    ///   Binds this slider to the provided reactive setting for master volume.
    /// </summary>
    /// <param name="reactiveSetting">The reactive setting to bind.</param>
    public void Bind(ReactiveSetting<float> reactiveSetting)
    {
      // Check if the reactive setting is already disposed
      if (reactiveSetting?.Property is not { IsDisposed: false })
      {
        log.ForGameObject(gameObject).ForMethod().Warning("Cannot bind to null or disposed reactive setting");
        return;
      }

      StopObserving();
      FloatBoundReactiveSetting.Bind(reactiveSetting);
      Name = reactiveSetting.Name;
      if (isActiveAndEnabled) ObserveSetting();
      else SynchronizeSlider(reactiveSetting.Value);
    }

    private void ObserveSetting()
    {
      var property = FloatBoundReactiveSetting.Setting?.Property;
      if (property is not { IsDisposed: false }) return;
      reactiveSubscription = property.Subscribe(SynchronizeSlider);
      Slider.onValueChanged.AddListener(OnSliderValueChanged);
    }

    private void StopObserving()
    {
      reactiveSubscription?.Dispose();
      reactiveSubscription = null;
      if (Slider != null) Slider.onValueChanged.RemoveListener(OnSliderValueChanged);
    }

    private void SynchronizeSlider(float value)
    {
      Slider.SetValueWithoutNotify(Mathf.Clamp01(value));
      previousSliderValue = Slider.value;
      UpdatePercentageText(previousSliderValue);
    }

    /// <summary>
    ///   Called when the underlying slider's value changes.
    ///   Updates the reactive setting if the slider value has changed.
    /// </summary>
    /// <param name="newValue">The new slider value.</param>
    private void OnSliderValueChanged(float newValue)
    {
      // Prevent duplicate updates.
      if (Mathf.Approximately(previousSliderValue, newValue))
        return;

      previousSliderValue = newValue;
      FloatBoundReactiveSetting.Setting.Value = newValue;

      log.ForGameObject(gameObject).ForMethod().Information("Slider {name} value changed to {newValue}", FloatBoundReactiveSetting.Setting.Name, newValue);
    }
  }
}
