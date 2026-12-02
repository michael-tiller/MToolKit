using System;

namespace MToolKit.Runtime.Input
{
  /// <summary>Identifies a capture owner by reference identity, independently of its action.</summary>
  public sealed class InputRebindingOwner { }

  /// <summary>One capture generation, including all parts of a composite transaction.</summary>
  public interface IInputRebindingCapture : IDisposable
  {
    bool IsActive { get; }
    bool? Result { get; }
    event Action<bool> Completed;
  }
}
