using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input
{
  /// <summary>
  /// Reads the highest actuation from wildcard-matched devices other than keyboards and gamepads.
  /// Those device families use their separately editable bindings.
  /// </summary>
  public sealed class ContextualForeignUsageComposite : InputBindingComposite<float>
  {
    // Unity assigns this part number when it resolves a binding named "source".
    public int source;

    public override float ReadValue(ref InputBindingCompositeContext context) => ReadForeignMagnitude(ref context);
    public override float EvaluateMagnitude(ref InputBindingCompositeContext context) => ReadForeignMagnitude(ref context);

    private float ReadForeignMagnitude(ref InputBindingCompositeContext context)
    {
      var maximum = 0f;
      foreach (var part in context.controls)
      {
        var control = part.control;
        if (part.part != source || control == null || control.device is Keyboard || control.device is Gamepad)
          continue;

        var magnitude = control.EvaluateMagnitude();
        if (magnitude > maximum) maximum = magnitude;
      }
      return maximum;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register() => InputSystem.RegisterBindingComposite<ContextualForeignUsageComposite>("ContextualForeignUsage");

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    private static void RegisterForEditor() => Register();
#endif
  }
}
