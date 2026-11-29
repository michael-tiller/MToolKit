using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Authored timing and thresholds for repeated semantic values.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Activation/Repeat")]
  public sealed class InputRepeatActivation : InputActivationDefinition
  {
    [SerializeField] private float initialDelaySeconds = 0.5f;
    [SerializeField] private float repeatIntervalSeconds = 0.1f;
    [SerializeField] private float actuationThreshold = 0.1f;
    [SerializeField, Range(-1f, 1f)] private float directionCosineThreshold = 0.7071068f;
    public float InitialDelaySeconds => initialDelaySeconds;
    public float RepeatIntervalSeconds => repeatIntervalSeconds;
    public float ActuationThreshold => actuationThreshold;
    public float DirectionCosineThreshold => directionCosineThreshold;
  }
}
