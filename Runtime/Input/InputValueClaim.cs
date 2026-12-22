using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  public enum InputValuePhase { Started, Changed, Repeated, Ended, Cancelled }

  public readonly struct InputValueEvent<TValue>
  {
    public InputValueEvent(TValue value, InputValuePhase phase, double time, InputCommandOrigin origin)
      : this(value, phase, time, origin, null) { }
    public InputValueEvent(TValue value, InputValuePhase phase, double time, InputCommandOrigin origin, InputControl control)
    { Value = value; Phase = phase; Time = time; Origin = origin; Control = control; }
    public TValue Value { get; }
    public InputValuePhase Phase { get; }
    public bool IsRepeat => Phase == InputValuePhase.Repeated;
    public double Time { get; }
    public InputCommandOrigin Origin { get; }
    /// <summary>The exact triggering execution control, or null for a synthetic event. Its device may have been removed.</summary>
    public InputControl Control { get; }
  }

  /// <summary>Supplies value-specific activation and direction comparison without widget key inspection.</summary>
  public interface IInputValueSemantics<TValue>
  {
    bool IsActuated(TValue value, float threshold);
    bool SameDirection(TValue previous, TValue current, float cosineThreshold);
  }

  internal interface IInputValueHandler
  {
    InputRepeatActivation Repeat { get; }
    bool ReportTerminal { get; }
    object NeutralValue { get; }
    object Read(InputAction.CallbackContext context);
    bool IsActuated(object value);
    bool SameDirection(object previous, object current);
    UniTask<InputInvocationResult> Invoke(object target, object value, InputValuePhase phase, double time,
      InputCommandOrigin origin, InputControl control, CancellationToken cancellation);
  }

  internal sealed class InputValueHandler<TTarget, TValue> : IInputValueHandler where TTarget : class
  {
    private readonly Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke;
    private readonly IInputValueSemantics<TValue> semantics;
    public InputValueHandler(Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      InputRepeatActivation repeat, IInputValueSemantics<TValue> semantics, bool reportTerminal)
    { this.invoke = invoke; Repeat = repeat; this.semantics = semantics; ReportTerminal = reportTerminal; }
    public InputRepeatActivation Repeat { get; }
    public bool ReportTerminal { get; }
    public object NeutralValue => default(TValue);
    public object Read(InputAction.CallbackContext context)
    {
      var value = context.ReadValueAsObject();
      if (!(value is TValue)) throw new InvalidOperationException("The action's processed value type does not match its typed claim.");
      return value;
    }
    public bool IsActuated(object value) => semantics.IsActuated((TValue)value, Repeat != null ? Repeat.ActuationThreshold : 0f);
    public bool SameDirection(object previous, object current)
      => semantics.SameDirection((TValue)previous, (TValue)current, Repeat != null ? Repeat.DirectionCosineThreshold : 1f);
    public UniTask<InputInvocationResult> Invoke(object target, object value, InputValuePhase phase, double time,
      InputCommandOrigin origin, InputControl control, CancellationToken cancellation)
      => invoke((TTarget)target, new InputValueEvent<TValue>((TValue)value, phase, time, origin, control), cancellation);
  }

  internal static class DefaultInputValueSemantics<TValue>
  {
    public static IInputValueSemantics<TValue> Create()
    {
      if (typeof(TValue) == typeof(Vector2)) return (IInputValueSemantics<TValue>)(object)new Vector2Semantics();
      if (typeof(TValue) == typeof(float)) return (IInputValueSemantics<TValue>)(object)new FloatSemantics();
      throw new ArgumentException("This value type requires an explicit IInputValueSemantics implementation.");
    }
    private sealed class Vector2Semantics : IInputValueSemantics<Vector2>
    {
      public bool IsActuated(Vector2 value, float threshold) => value.sqrMagnitude > threshold * threshold;
      public bool SameDirection(Vector2 previous, Vector2 current, float cosineThreshold)
        => previous.sqrMagnitude > 0f && current.sqrMagnitude > 0f && Vector2.Dot(previous.normalized, current.normalized) >= cosineThreshold;
    }
    private sealed class FloatSemantics : IInputValueSemantics<float>
    {
      public bool IsActuated(float value, float threshold) => Mathf.Abs(value) > threshold;
      public bool SameDirection(float previous, float current, float cosineThreshold) => previous * current > 0f;
    }
  }

  /// <summary>Creates a typed value contribution for the shared contextual coordinator.</summary>
  public static class InputValueClaim
  {
    /// <summary>Creates a lifecycle value claim from a resolved continuous or repeat binding, including its conflicts.</summary>
    /// <exception cref="ArgumentException">The resolved activation is neither continuous nor repeat.</exception>
    public static InputContextClaim CreateWithLifecycle<TTarget, TValue>(InputResolvedProfileBinding binding,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      InputPropagation propagation = InputPropagation.Stop) where TTarget : class
    {
      var repeat = binding.Activation as InputRepeatActivation;
      if (repeat == null && !(binding.Activation is InputContinuousValueActivation))
        throw new ArgumentException("A resolved value claim requires a continuous or repeat activation.", nameof(binding));
      return CreateCore(binding.Role, binding.Action, commandId, target, state, invoke,
        DefaultInputValueSemantics<TValue>.Create(), repeat, propagation, true, binding);
    }

    public static InputContextClaim Create<TTarget, TValue>(InputRoleId role, InputAction action,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      InputRepeatActivation repeat = null, InputPropagation propagation = InputPropagation.Stop)
      where TTarget : class
    {
      return CreateCore(role, action, commandId, target, state, invoke, DefaultInputValueSemantics<TValue>.Create(), repeat, propagation, false);
    }

    public static InputContextClaim Create<TTarget, TValue>(InputRoleId role, InputAction action,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      IInputValueSemantics<TValue> semantics, InputRepeatActivation repeat = null,
      InputPropagation propagation = InputPropagation.Stop) where TTarget : class
      => CreateCore(role, action, commandId, target, state, invoke, semantics, repeat, propagation, false);

    /// <summary>Opt in to neutral/cancellation events while the owning context remains eligible.</summary>
    /// <remarks>
    /// Terminal callbacks are not started after the owning generation retires. A newer value
    /// cancels the token of an already-running terminal callback, then may run immediately;
    /// asynchronous consumers must honor that token before applying side effects. A callback
    /// that ignores cancellation can still finish after newer input. An event's Control is
    /// the execution control, not a guarantee that its device is still connected.
    /// </remarks>
    public static InputContextClaim CreateWithLifecycle<TTarget, TValue>(InputRoleId role, InputAction action,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      InputRepeatActivation repeat = null, InputPropagation propagation = InputPropagation.Stop) where TTarget : class
      => CreateCore(role, action, commandId, target, state, invoke, DefaultInputValueSemantics<TValue>.Create(), repeat, propagation, true);

    public static InputContextClaim CreateWithLifecycle<TTarget, TValue>(InputRoleId role, InputAction action,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      IInputValueSemantics<TValue> semantics, InputRepeatActivation repeat = null,
      InputPropagation propagation = InputPropagation.Stop) where TTarget : class
      => CreateCore(role, action, commandId, target, state, invoke, semantics, repeat, propagation, true);

    private static InputContextClaim CreateCore<TTarget, TValue>(InputRoleId role, InputAction action,
      InputCommandId commandId, TTarget target, InputCommandState state,
      Func<TTarget, InputValueEvent<TValue>, CancellationToken, UniTask<InputInvocationResult>> invoke,
      IInputValueSemantics<TValue> semantics, InputRepeatActivation repeat,
      InputPropagation propagation, bool reportTerminal, InputResolvedProfileBinding? resolved = null) where TTarget : class
    {
      if (invoke == null) throw new ArgumentNullException(nameof(invoke));
      if (semantics == null) throw new ArgumentNullException(nameof(semantics));
      var command = InputCommand.Create<TTarget>(commandId, target, state,
        (_, __, ___) => UniTask.FromResult(InputInvocationResult.Unavailable));
      var claim = resolved.HasValue
        ? new InputContextClaim(role, action, command, resolved.Value.Gesture, resolved.Value.Activation, resolved.Value.Conflicts, propagation)
        : new InputContextClaim(role, action, command, propagation);
      claim.ValueHandler = new InputValueHandler<TTarget, TValue>(invoke, repeat, semantics, reportTerminal);
      return claim;
    }
  }
}
