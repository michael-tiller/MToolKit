using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Contexts;
using UnityEngine;
using UnityEngine.UI;

namespace MToolKit.Runtime.Input.Prompts
{
  /// <summary>Orders a footer's reusable input action controls.</summary>
  [AddComponentMenu("MToolKit/Input/Glyph Input Action Strip")]
  [DisallowMultipleComponent]
  [RequireComponent(typeof(HorizontalLayoutGroup))]
  public sealed class GlyphInputActionStrip : MonoBehaviour
  {
    [SerializeField] private GlyphInputAction[] actions = Array.Empty<GlyphInputAction>();

    public IReadOnlyList<GlyphInputAction> Actions => actions;

    public void SetActions(IReadOnlyList<GlyphInputAction> controls)
    {
      if (controls == null) throw new ArgumentNullException(nameof(controls));
      var next = new GlyphInputAction[controls.Count];
      var seen = new HashSet<GlyphInputAction>();
      for (int i = 0; i < next.Length; i++)
      {
        var control = controls[i];
        if (control == null || control.transform.parent != transform || !seen.Add(control))
          throw new ArgumentException("Strip controls must be distinct, direct children.", nameof(controls));
        next[i] = control;
      }
      foreach (var prior in actions)
        if (prior != null && !seen.Contains(prior)) prior.Clear();
      actions = next;
      foreach (var control in actions) control.transform.SetAsLastSibling();
    }

    public void Bind(IResolvedInputActionSet commands, IInputContextLease owner,
      IInputDirectGestureSource gestures, IReadOnlyList<InputCommandId> orderedCommands)
    {
      if (orderedCommands == null) throw new ArgumentNullException(nameof(orderedCommands));
      if (orderedCommands.Count != actions.Length)
        throw new ArgumentException("The number of commands must match the authored controls.", nameof(orderedCommands));
      SetActions(actions);
      for (int i = 0; i < actions.Length; i++) actions[i].Bind(commands, orderedCommands[i], gestures, owner);
    }
  }
}
