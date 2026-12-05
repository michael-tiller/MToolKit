using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Prompts;
using R3;
using UnityEngine.InputSystem;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Opaque authority to invoke one resolved command generation.</summary>
  public readonly struct InputCommandHandle
  {
    internal InputCommandHandle(object owner, InputContributionAuthority authority)
    { Owner = owner; Authority = authority; }
    internal object Owner { get; }
    internal InputContributionAuthority Authority { get; }
  }

  public readonly struct ResolvedBindingPart
  {
    internal ResolvedBindingPart(Guid bindingId, int bindingIndex, InputPromptControl control)
    { BindingId = bindingId; BindingIndex = bindingIndex; Control = control; }
    public Guid BindingId { get; }
    public int BindingIndex { get; }
    public InputPromptControl Control { get; }
  }

  public readonly struct ResolvedCommandBinding
  {
    internal ResolvedCommandBinding(InputAction action, Guid? rootId, int rootIndex,
      IReadOnlyList<ResolvedBindingPart> parts, InputPromptContext context, bool isBound, bool isFallback)
    {
      RuntimeAction = action; RootBindingId = rootId; RootBindingIndex = rootIndex;
      Parts = parts; Context = context; IsBound = isBound; IsPresentationFallback = isFallback;
    }
    public InputAction RuntimeAction { get; }
    public Guid? RootBindingId { get; }
    public int RootBindingIndex { get; }
    public IReadOnlyList<ResolvedBindingPart> Parts { get; }
    public InputPromptContext Context { get; }
    public bool IsBound { get; }
    public bool IsPresentationFallback { get; }
  }

  public enum InputActivationPhase { Unknown, Idle, Pressed, Holding, Completed, Released, Cancelled }
  public enum InputActivationCancellationReason
  {
    OwnerRetired, ContextReplaced, ActionDisabled, DeviceLost, FocusLost, CaptureInterrupted,
    SceneDestroyed, ExplicitCancel, Unknown, BindingChanged
  }

  public readonly struct ResolvedActivationState
  {
    internal ResolvedActivationState(InputActivationPhase phase, double startedAt, double deadline,
      float? progress = null, InputActivationCancellationReason? cancellation = null)
    { Phase = phase; StartedAt = startedAt; Deadline = deadline; Progress = progress; Cancellation = cancellation; }
    public InputActivationPhase Phase { get; }
    public double StartedAt { get; }
    public double Deadline { get; }
    public float? Progress { get; }
    public InputActivationCancellationReason? Cancellation { get; }
  }

  public readonly struct ResolvedInputCommand
  {
    internal ResolvedInputCommand(InputCommandHandle handle, InputContextContribution contribution,
      ResolvedCommandBinding binding, string prompt, string label, string disabledExplanation)
    {
      Handle = handle; Context = contribution.Context; Role = contribution.Role; Gesture = contribution.Gesture;
      Command = contribution.CommandId; Target = contribution.Target;
      HasBinding = contribution.Action != null; Binding = binding;
      LocalizedLabel = label; Prompt = prompt;
      Visible = contribution.State.Visible; Enabled = contribution.State.Enabled;
      DisabledExplanation = disabledExplanation; Activation = contribution.Activation;
      ActivationState = contribution.ActivationState; Lifetime = contribution.Lifetime;
    }
    public InputCommandHandle Handle { get; }
    public InputContextId Context { get; }
    public InputRoleId? Role { get; }
    /// <summary>The authored gesture shared by commands such as a tap and its alternate hold.</summary>
    public InputGestureId? Gesture { get; }
    public InputCommandId Command { get; }
    public object Target { get; }
    /// <summary>False for a direct-only command with no assigned physical input.</summary>
    public bool HasBinding { get; }
    public ResolvedCommandBinding Binding { get; }
    public string LocalizedLabel { get; }
    public string Prompt { get; }
    public bool Visible { get; }
    public bool Enabled { get; }
    public string DisabledExplanation { get; }
    public InputActivationDefinition Activation { get; }
    /// <summary>The required hold time for this command, including the hold half of paired gestures.</summary>
    public float? RequiredHoldSeconds => Activation switch
    {
      InputHoldActivation hold => hold.HoldSeconds,
      InputTapHoldActivation paired when Role.HasValue && paired.TryGetRoles(out _, out var holdRole) &&
        Role.Value.Equals(holdRole) => paired.HoldSeconds,
      _ => null
    };
    public ResolvedActivationState ActivationState { get; }
    public CancellationToken Lifetime { get; }
  }

  public interface IResolvedInputActionSet : IDisposable
  {
    IReadOnlyList<ResolvedInputCommand> Current { get; }
    Observable<IReadOnlyList<ResolvedInputCommand>> Changed { get; }
    UniTask<InputInvocationResult> TryInvokeAsync(InputCommandHandle handle, InputCommandOrigin origin,
      CancellationToken cancellation = default);
  }

  /// <summary>Projects a view's currently owned commands and their effective prompts.</summary>
  public sealed class ResolvedInputActionSet : IResolvedInputActionSet
  {
    private readonly Subject<IReadOnlyList<ResolvedInputCommand>> changed = new Subject<IReadOnlyList<ResolvedInputCommand>>();
    private readonly ContextualInputCoordinator coordinator;
    private readonly IInputContextLease view;
    private readonly IInputPromptService prompts;
    private readonly InputPromptContext? context;
    private readonly InputPromptStyle style;
    private readonly InputBindingResolver bindings = new InputBindingResolver();
    private readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;
    private readonly IDisposable contextSubscription;
    private readonly IDisposable promptSubscription;
    private readonly List<IDisposable> actionWatches = new List<IDisposable>();
    private IReadOnlyList<ResolvedInputCommand> current = Array.Empty<ResolvedInputCommand>();
    private bool disposed;
    private bool refreshing;
    private bool refreshPending;

    public ResolvedInputActionSet(IContextualInputCoordinator coordinator, IInputContextLease view,
      IInputPromptService prompts, InputPromptContext? context = null, InputPromptStyle style = InputPromptStyle.Auto)
    {
      this.coordinator = coordinator as ContextualInputCoordinator
        ?? throw new ArgumentException("A contextual coordinator with resolved-state support is required.", nameof(coordinator));
      this.view = view ?? throw new ArgumentNullException(nameof(view));
      this.prompts = prompts ?? throw new ArgumentNullException(nameof(prompts));
      this.context = context;
      this.style = style;
      contextSubscription = this.coordinator.ContextChanged.Subscribe(_ => Refresh());
      try
      {
        promptSubscription = prompts.Changed.Subscribe(_ => Refresh());
        Refresh();
      }
      catch
      {
        contextSubscription.Dispose(); promptSubscription?.Dispose();
        foreach (var watch in actionWatches) watch.Dispose();
        throw;
      }
    }

    public IReadOnlyList<ResolvedInputCommand> Current => current;
    public Observable<IReadOnlyList<ResolvedInputCommand>> Changed => changed;
    public UniTask<InputInvocationResult> TryInvokeAsync(InputCommandHandle handle, InputCommandOrigin origin,
      CancellationToken cancellation = default)
      => disposed || !ReferenceEquals(handle.Owner, this)
        ? UniTask.FromResult(InputInvocationResult.NotOwned)
        : coordinator.TryInvokeContributionAsync(handle.Authority, origin, cancellation);

    private void Refresh()
    {
      if (disposed) return;
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Resolved input state must be refreshed on its owning thread.");
      if (refreshing) { refreshPending = true; return; }
      refreshing = true;
      try
      {
        do
        {
          refreshPending = false;
          var contributions = coordinator.CaptureContributions(view);
          var effectiveContext = context ?? prompts.Context;
          var next = new List<ResolvedInputCommand>(contributions.Count);
          var nextWatches = new List<IDisposable>();
          var watched = new HashSet<InputAction>();
          try
          {
            foreach (var contribution in contributions)
            {
              var action = contribution.Action;
              if (action != null && watched.Add(action) && prompts is IInputPromptActionWatch watcher)
                nextWatches.Add(watcher.WatchAction(action));
              var binding = ResolveBinding(action, effectiveContext);
              var prompt = action != null ? prompts.Resolve(action, style, context) : string.Empty;
              var state = contribution.State;
              var label = Localize(state.LabelLocalizationKey, state.Label);
              var explanation = Localize(state.DisabledReasonLocalizationKey, state.DisabledReason);
              next.Add(new ResolvedInputCommand(new InputCommandHandle(this, contribution.Authority),
                contribution, binding, prompt, label, explanation));
            }
          }
          catch
          {
            foreach (var watch in nextWatches) watch.Dispose();
            throw;
          }
          foreach (var watch in actionWatches) watch.Dispose();
          actionWatches.Clear();
          actionWatches.AddRange(nextWatches);
          current = next.AsReadOnly();
          changed.OnNext(current);
        } while (refreshPending && !disposed);
      }
      finally { refreshing = false; }
    }

    private string Localize(string key, string fallback)
      => string.IsNullOrEmpty(key) ? fallback : prompts.Localize(key, fallback ?? string.Empty);

    private ResolvedCommandBinding ResolveBinding(InputAction action, InputPromptContext requested)
    {
      if (action == null)
        return new ResolvedCommandBinding(null, null, -1, Array.Empty<ResolvedBindingPart>(), requested, false, false);
      var selected = bindings.Resolve(action, requested);
      bool fallback = !selected.IsBound && requested.UnboundBehavior == InputPromptUnboundBehavior.KeyboardAndMouse;
      if (fallback) selected = bindings.ResolveKeyboardAndMouse(action, requested);
      fallback &= selected.IsBound;
      var parts = new List<ResolvedBindingPart>();
      foreach (var control in selected.Controls)
        if (control.BindingIndex >= 0 && control.BindingIndex < action.bindings.Count)
          parts.Add(new ResolvedBindingPart(action.bindings[control.BindingIndex].id, control.BindingIndex, control));
      int root = selected.BindingIndex;
      Guid? id = root >= 0 && root < action.bindings.Count ? action.bindings[root].id : (Guid?)null;
      return new ResolvedCommandBinding(action, id, root, parts.AsReadOnly(), requested, selected.IsBound, fallback);
    }

    public void Dispose()
    {
      if (disposed) return;
      if (Thread.CurrentThread.ManagedThreadId != ownerThread)
        throw new InvalidOperationException("Resolved input state must be retired on its owning thread.");
      disposed = true;
      contextSubscription.Dispose(); promptSubscription.Dispose();
      foreach (var watch in actionWatches) watch.Dispose();
      actionWatches.Clear();
      current = Array.Empty<ResolvedInputCommand>();
      changed.Dispose();
    }
  }
}
