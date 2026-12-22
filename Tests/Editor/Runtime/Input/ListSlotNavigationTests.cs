using System.Collections.Generic;
using MToolKit.Runtime.Navigation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityNavigation = UnityEngine.UI.Navigation;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class ListSlotNavigationTests
  {
    private readonly List<GameObject> objects = new();
    private EventSystem events;

    [SetUp]
    public void SetUp()
    {
      events = Track(new GameObject("EventSystem")).AddComponent<EventSystem>();
    }

    [TearDown]
    public void TearDown()
    {
      for (int i = objects.Count - 1; i >= 0; i--)
        Object.DestroyImmediate(objects[i]);
      objects.Clear();
    }

    [Test]
    public void NativeMoveTravelsWithinColumnsAndReturnsToEachRememberedRow()
    {
      var header = AddButton("Header");
      var leftFirst = AddButton("Left first");
      var leftSecond = AddButton("Left second");
      var rightFirst = AddButton("Right first");
      var rightSecond = AddButton("Right second");
      using var left = new ListSlotNavigation();
      using var right = new ListSlotNavigation();
      left.SetRows(new[] { leftFirst, leftSecond }, upExit: header);
      right.SetRows(new[] { rightFirst, rightSecond }, preferred: rightSecond);
      left.SetNeighbors(right: right);
      right.SetNeighbors(left: left);

      var notifications = new List<Selectable>();
      left.RowSelected += notifications.Add;
      events.SetSelectedGameObject(leftFirst.gameObject);
      Move(MoveDirection.Down, leftSecond);
      Move(MoveDirection.Right, rightSecond);
      Move(MoveDirection.Up, rightFirst);
      Move(MoveDirection.Left, leftSecond);
      Move(MoveDirection.Up, leftFirst);
      Move(MoveDirection.Up, header);

      Assert.That(right.SelectedRow, Is.SameAs(rightFirst));
      Assert.That(left.SelectedRow, Is.SameAs(leftFirst));
      Assert.That(notifications, Is.EqualTo(new[] { leftFirst, leftSecond, leftSecond, leftFirst }));
    }

    [Test]
    public void RebuildUsesTheCallerRestoredRowAndSkipsUnavailableRows()
    {
      var leftRow = AddButton("Left");
      var previous = AddButton("Previous right");
      var unavailable = AddButton("Unavailable");
      unavailable.interactable = false;
      var restored = AddButton("Restored");
      var last = AddButton("Last");
      using var left = new ListSlotNavigation();
      using var right = new ListSlotNavigation();
      left.SetRows(new[] { leftRow });
      right.SetRows(new[] { previous });
      // A single directed link still observes changes at its destination.
      left.SetNeighbors(right: right);
      Assert.That(leftRow.FindSelectableOnRight(), Is.SameAs(previous));

      right.SetRows(new[] { unavailable, restored, last }, preferred: restored);
      Assert.That(previous.navigation.mode, Is.EqualTo(UnityNavigation.Mode.Automatic));
      events.SetSelectedGameObject(leftRow.gameObject);
      Move(MoveDirection.Right, restored);
      Move(MoveDirection.Down, last);
      Assert.That(restored.FindSelectableOnUp(), Is.Null);

      last.interactable = false;
      right.Refresh();
      Assert.That(leftRow.FindSelectableOnRight(), Is.SameAs(restored));
      Assert.That(restored.FindSelectableOnDown(), Is.Null);
    }

    [Test]
    public void MoveGuardCanRejectAndThenAllowNativeMoveBetweenLists()
    {
      var leftRow = AddButton("Left");
      var rightFirst = AddButton("Right first");
      var rightSecond = AddButton("Right second");
      bool allowMove = false;
      int checks = 0;
      using var left = new ListSlotNavigation(data =>
      {
        Assert.That(data.moveDir, Is.EqualTo(MoveDirection.Right));
        checks++;
        return allowMove;
      });
      using var right = new ListSlotNavigation();
      left.SetRows(new[] { leftRow });
      right.SetRows(new[] { rightFirst, rightSecond }, preferred: rightSecond);
      left.SetNeighbors(right: right);
      right.SetNeighbors(left: left);
      events.SetSelectedGameObject(leftRow.gameObject);

      Assert.That(leftRow.navigation.mode, Is.EqualTo(UnityNavigation.Mode.Explicit));
      Assert.That(leftRow.FindSelectableOnRight(), Is.Null,
        "The guarded move must run before any links can change selection.");
      Move(MoveDirection.Right, leftRow);
      allowMove = true;
      Move(MoveDirection.Right, rightSecond);
      Assert.That(checks, Is.EqualTo(2));
      Move(MoveDirection.Left, leftRow);
    }

    [Test]
    public void RemovingRowsAndDisposingRestoresTheirAuthoredNavigation()
    {
      var target = AddButton("Target");
      var row = AddButton("Row");
      var previousNavigation = new UnityNavigation
      {
        mode = UnityNavigation.Mode.Explicit,
        selectOnUp = target,
        selectOnRight = target,
      };
      row.navigation = previousNavigation;
      using var left = new ListSlotNavigation();
      using var right = new ListSlotNavigation();
      left.SetRows(new[] { target });
      right.SetRows(new[] { row });
      left.SetNeighbors(right: right);

      int selections = 0;
      right.RowSelected += _ => selections++;
      Assert.That(row.FindSelectableOnUp(), Is.Null);
      events.SetSelectedGameObject(row.gameObject);
      Assert.That(selections, Is.EqualTo(1));

      right.Dispose();
      Assert.That(row.navigation, Is.EqualTo(previousNavigation));
      Assert.That(target.FindSelectableOnRight(), Is.Null);
      events.SetSelectedGameObject(target.gameObject);
      events.SetSelectedGameObject(row.gameObject);
      Assert.That(selections, Is.EqualTo(1));
    }

    private GameObject Track(GameObject gameObject)
    {
      objects.Add(gameObject);
      return gameObject;
    }

    private Button AddButton(string name)
      => Track(new GameObject(name, typeof(RectTransform))).AddComponent<Button>();

    private void Move(MoveDirection direction, Selectable expected)
    {
      var move = new AxisEventData(events) { moveDir = direction };
      Assert.That(ExecuteEvents.Execute(events.currentSelectedGameObject, move, ExecuteEvents.moveHandler), Is.True);
      Assert.That(events.currentSelectedGameObject, Is.SameAs(expected.gameObject));
    }
  }
}
