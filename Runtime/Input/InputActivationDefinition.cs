using UnityEngine;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Base type for authored, extensible activation policies.</summary>
  public abstract class InputActivationDefinition : ScriptableObject { }

  /// <summary>Shared timing consumed by physical and direct hold gesture owners.</summary>
  public abstract class InputTimedHoldActivation : InputActivationDefinition
  {
    public abstract float HoldSeconds { get; }
    public abstract float ProgressIntervalSeconds { get; }
  }
}
