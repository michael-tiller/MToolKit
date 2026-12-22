using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MToolKit.Runtime.Input.Contexts;
using R3;
using TMPro;
using UnityEngine;

namespace MToolKit.Runtime.Input.Prompts
{
  /// <summary>Presents a view's owned commands as one line of localized labels and binding glyphs.</summary>
  [AddComponentMenu("MToolKit/Input/Command Strip")]
  [DisallowMultipleComponent]
  [RequireComponent(typeof(TextMeshProUGUI))]
  public sealed class InputCommandStrip : MonoBehaviour
  {
    [SerializeField] private string separator = "    ";
    [SerializeField, Range(0f, 1f)] private float disabledOpacity = 0.5f;

    private readonly StringBuilder line = new StringBuilder();
    private IResolvedInputActionSet commands;
    private TextMeshProUGUI target;
    private IDisposable subscription;

    public void Configure(IResolvedInputActionSet resolvedCommands)
    {
      subscription?.Dispose();
      subscription = null;
      commands = resolvedCommands;
      if (isActiveAndEnabled) Attach();
    }

    private void OnEnable() => Attach();

    private void OnDisable()
    {
      subscription?.Dispose();
      subscription = null;
      Clear();
    }

    private void Attach()
    {
      if (target == null) target = GetComponent<TextMeshProUGUI>();
      var source = commands;
      if (source == null) { Clear(); return; }

      target.richText = true;
      try
      {
        subscription = source.Changed.Subscribe(Refresh, onCompleted: _ =>
        {
          if (!ReferenceEquals(commands, source)) return;
          commands = null;
          Clear();
        });
      }
      catch (ObjectDisposedException)
      {
        commands = null;
        Clear();
        return;
      }
      if (ReferenceEquals(commands, source)) Refresh(source.Current);
    }

    private void Clear()
    {
      if (target != null && !string.IsNullOrEmpty(target.text)) target.text = string.Empty;
    }

    private void Refresh(IReadOnlyList<ResolvedInputCommand> resolved)
    {
      if (target == null) return;
      line.Clear();
      for (int index = 0; index < resolved.Count; index++)
      {
        var command = resolved[index];
        if (!IsVisible(command)) continue;
        int partner = FindPartner(resolved, index, command, out bool isTap);
        if (partner >= 0)
        {
          // Keep the slot in the first authored position even when the other action is shown.
          if (partner < index) continue;
          var tap = isTap ? command : resolved[partner];
          var hold = isTap ? resolved[partner] : command;
          command = hold.Enabled && (!tap.Enabled || hold.ActivationState.Phase is
            InputActivationPhase.Holding or InputActivationPhase.Completed) ? hold : tap;
        }
        Append(command);
      }

      var displayed = target.text;
      if (displayed != null && displayed.Length == line.Length)
      {
        int index = 0;
        while (index < line.Length && displayed[index] == line[index]) index++;
        if (index == line.Length) return;
      }
      target.text = line.ToString();
    }

    private static bool IsVisible(ResolvedInputCommand command)
      => command.Visible && !command.Lifetime.IsCancellationRequested;

    private static int FindPartner(IReadOnlyList<ResolvedInputCommand> commands, int index,
      ResolvedInputCommand command, out bool isTap)
    {
      isTap = false;
      if (command.Activation is not InputTapHoldActivation paired ||
          !command.Gesture.HasValue || !command.Role.HasValue || !paired.TryGetRoles(out var tap, out var hold))
        return -1;

      var role = command.Role.Value;
      isTap = role.Equals(tap);
      if (!isTap && !role.Equals(hold)) return -1;
      var otherRole = isTap ? hold : tap;
      for (int candidate = 0; candidate < commands.Count; candidate++)
      {
        if (candidate == index) continue;
        var other = commands[candidate];
        if (IsVisible(other) && other.Role.HasValue && other.Role.Value.Equals(otherRole) &&
            other.Gesture.Equals(command.Gesture) && other.Lifetime.Equals(command.Lifetime) &&
            ReferenceEquals(other.Activation, paired) &&
            ReferenceEquals(other.Binding.RuntimeAction, command.Binding.RuntimeAction))
          return candidate;
      }
      return -1;
    }

    private void Append(ResolvedInputCommand command)
    {
      bool hasLabel = !string.IsNullOrWhiteSpace(command.LocalizedLabel);
      bool hasPrompt = !string.IsNullOrWhiteSpace(command.Prompt);
      if (!hasLabel && !hasPrompt) return;

      if (line.Length > 0) line.Append(separator);
      if (!command.Enabled) AppendAlpha(target.color.a * disabledOpacity);
      if (hasLabel) line.Append(InputPromptRichText.Escape(command.LocalizedLabel));
      if (hasLabel && hasPrompt) line.Append(' ');
      if (hasPrompt) line.Append(command.Prompt);
      if (!command.Enabled) AppendAlpha(target.color.a);
    }

    private void AppendAlpha(float alpha)
      => line.Append("<alpha=#").Append(Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f)
        .ToString("X2", CultureInfo.InvariantCulture)).Append('>');
  }
}
