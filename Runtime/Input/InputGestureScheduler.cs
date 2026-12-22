// Proposed compile-only scaffold; no production scheduler or timer behavior.
using System;

namespace MToolKit.Runtime.Input.Contexts
{
  public interface IInputGestureScheduler
  {
    double Now { get; }
    IDisposable Schedule(double deadline, Action callback);
  }
}
