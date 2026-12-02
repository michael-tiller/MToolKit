using System;
using System.Collections.Generic;
using MToolKit.Runtime.Input.Prompts;
using UnityEngine;

namespace MToolKit.Runtime.Input
{
  // Main-thread publication for the single live global execution source.
  internal static class InputActionSourceAvailability
  {
    private static readonly List<Subscription> subscriptions = new();
    private static IInputActionSource current;
    private static int generation;

    internal static IDisposable Observe(Action<IInputActionSource> observer)
    {
      if (observer == null) throw new ArgumentNullException(nameof(observer));
      var subscription = new Subscription(observer);
      subscriptions.Add(subscription);
      try { if (current != null) observer(current); }
      catch { subscription.Dispose(); throw; }
      return subscription;
    }

    internal static void Publish(IInputActionSource source)
    {
      if (source == null) throw new ArgumentNullException(nameof(source));
      if (ReferenceEquals(current, source)) return;
      if (current != null) throw new InvalidOperationException("An input execution source is already published.");
      current = source;
      Notify(source);
    }

    internal static void Retire(IInputActionSource source)
    {
      if (source == null || !ReferenceEquals(current, source)) return;
      current = null;
      Notify(null);
    }

    private static void Notify(IInputActionSource source)
    {
      int expected = ++generation;
      foreach (var subscription in subscriptions.ToArray())
      {
        if (generation != expected) return;
        if (!subscription.Active) continue;
        try { subscription.Observer(source); }
        catch (Exception ex) { Debug.LogException(ex); }
      }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
      current = null;
      generation++;
      foreach (var subscription in subscriptions) subscription.Deactivate();
      subscriptions.Clear();
    }

    private sealed class Subscription : IDisposable
    {
      internal Subscription(Action<IInputActionSource> observer) { Observer = observer; Active = true; }
      internal Action<IInputActionSource> Observer { get; private set; }
      internal bool Active { get; private set; }
      internal void Deactivate() { Active = false; Observer = null; }
      public void Dispose()
      {
        if (!Active) return;
        Deactivate();
        subscriptions.Remove(this);
      }
    }
  }
}
