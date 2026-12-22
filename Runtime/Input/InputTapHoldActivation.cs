using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Authored semantic roles and timing for one shared tap/hold gesture.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Input/Activation/Tap Hold")]
  public sealed class InputTapHoldActivation : InputTimedHoldActivation
  {
    [SerializeField] private InputRoleDefinition tapRole;
    [SerializeField] private InputRoleDefinition holdRole;
    [SerializeField] private float tapLimitSeconds = 0.2f;
    [SerializeField] private float holdSeconds = 0.5f;
    [SerializeField, Min(0f)] private float progressIntervalSeconds = 0.1f;

    public float TapLimitSeconds => tapLimitSeconds;
    public override float HoldSeconds => holdSeconds;
    /// <summary>Progress notification cadence; zero disables intermediate notifications.</summary>
    public override float ProgressIntervalSeconds => progressIntervalSeconds;

    public bool TryGetRoles(out InputRoleId tap, out InputRoleId hold)
    {
      tap = default;
      hold = default;
      if (tapRole == null || holdRole == null || !tapRole.TryGetId(out var authoredTap) ||
          !holdRole.TryGetId(out var authoredHold) || authoredTap.Equals(authoredHold)) return false;
      tap = authoredTap;
      hold = authoredHold;
      return true;
    }
  }
}
