using UnityEngine;

namespace MToolKit.ContextMenus.Input
{
  /// <summary>Optional pointer-origin operations; legacy and custom targets retain the original semantic contract.</summary>
  public interface IMenuPointerConfirmationTarget
  {
    void ConfirmPointer();
    void EndPointerHold();
  }

  /// <summary>Optional routing for changing the root action set of an open menu.</summary>
  public interface IMenuWheelGroupInputTarget
  {
    void CycleWheel(int direction);
  }

  /// <summary>Completes a held activation only when the presenter has an eligible leaf target.</summary>
  public interface IMenuHeldLeafConfirmationTarget
  {
    void EndLeafHold(bool pointer);
  }

  /// <summary>Optional held-activation support for ReleaseRootLeafToConfirm.</summary>
  public interface IMenuHeldRootLeafConfirmationTarget
  {
    /// <summary>Finishes the hold, submitting only an eligible root leaf and keeping hierarchical navigation available.</summary>
    void EndRootLeafHold(bool pointer);
  }

  /// <summary>Semantic menu operations. The target coordinates the session and its current presenter.</summary>
  public interface IMenuInputTarget
  {
    void Navigate(Vector2 direction, bool analog);
    void Point(Vector2 screenPosition);
    void Confirm();
    void Back();
    void Cancel();
    void InvokeSecondary(int index);
    void Page(int direction);
    void SwitchRing();
    void BeginHold();
    void EndHold();
  }
}
