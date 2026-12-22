using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Invokes a single command once when its input has remained held for the authored duration.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Activation/Hold to Confirm")]
  public sealed class InputHoldActivation : InputTimedHoldActivation
  {
    [SerializeField, Min(0.01f)] private float holdSeconds = 0.5f;
    [SerializeField, Min(0f)] private float progressIntervalSeconds = 0.025f;

    public override float HoldSeconds => holdSeconds;
    public override float ProgressIntervalSeconds => progressIntervalSeconds;
  }
}
