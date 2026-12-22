using System;
using MToolKit.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class ScrollSelectionVisibilityTests
  {
    [Test]
    public void DisabledRevealDoesNotQueueSelectionScrolling()
    {
      using var fixture = new ScrollFixture();
      var reveal = fixture.Rows[0].GetComponent<ScrollIntoViewOnSelect>();
      reveal.enabled = false;

      reveal.OnSelect(null);

      Assert.That(reveal.HasPendingReveal, Is.False);
    }

    [Test]
    public void ScrollMovesNativeSelectionToTheNearestFullyVisibleRowWithoutMovingTheContent()
    {
      using var fixture = new ScrollFixture();
      using var clamp = Bind(fixture, () => true);
      fixture.Select(0);
      Canvas.ForceUpdateCanvases();
      fixture.Rows[2].interactable = false;
      fixture.Rows[3].navigation = new Navigation { mode = Navigation.Mode.None };

      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[4].gameObject));

      // The normal reveal component must leave the manual scroll and its momentum alone.
      Canvas.ForceUpdateCanvases();
      Assert.That(fixture.Content.anchoredPosition, Is.EqualTo(new Vector2(0, 90)));
      Assert.That(fixture.Scroll.velocity, Is.EqualTo(new Vector2(0, 50)));

      fixture.ScrollTo(170);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[5].gameObject),
        "A partly visible row at the upper edge is not the active slot.");

      fixture.Select(1);
      Canvas.ForceUpdateCanvases();
      Assert.That(fixture.Content.anchoredPosition, Is.EqualTo(new Vector2(0, 40)),
        "Ordinary native selection still reveals the row.");
    }

    [Test]
    public void ScrollNotificationBeforeNativeRevealKeepsTheNewSelection()
    {
      using var fixture = new ScrollFixture();
      using var clamp = Bind(fixture, () => true);
      fixture.Select(0);
      Canvas.ForceUpdateCanvases();

      fixture.Select(5);
      // ScrollRect.LateUpdate can report movement before the Canvas reveal callback runs.
      fixture.ScrollTo(10);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[5].gameObject));

      Canvas.ForceUpdateCanvases();
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[5].gameObject));
      Assert.That(fixture.Content.anchoredPosition, Is.EqualTo(new Vector2(0, 130)));
    }

    [TestCase(40, 3)]
    [TestCase(200, 4)]
    public void ScrollUsesFullRowBoundsWhenTheRowFitsAndControlBoundsOtherwise(int rowHeight, int expectedRow)
    {
      using var fixture = new ScrollFixture();
      using var clamp = Bind(fixture, () => true);
      fixture.Select(4);
      Canvas.ForceUpdateCanvases();
      fixture.ExtendRowBounds(4, rowHeight);

      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[expectedRow].gameObject));
    }

    [Test]
    public void ScrollDoesNotChangeVisibleUnrelatedUnownedOrMissingSelection()
    {
      using var fixture = new ScrollFixture();
      bool ownsSelection = true;
      using var clamp = Bind(fixture, () => ownsSelection);
      fixture.Select(1);
      Canvas.ForceUpdateCanvases();
      fixture.ScrollTo(30);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[1].gameObject));

      fixture.Select(0);
      Canvas.ForceUpdateCanvases();
      ownsSelection = false;
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[0].gameObject));

      ownsSelection = true;
      fixture.Events.SetSelectedGameObject(fixture.OtherControl);
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.OtherControl));

      fixture.Events.SetSelectedGameObject(null);
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.Null);
    }

    [Test]
    public void ScrollLeavesSelectionIfNothingFitsTheViewportOrTheSubscriptionStops()
    {
      using var fixture = new ScrollFixture();
      using var clamp = Bind(fixture, () => true);
      fixture.Select(0);
      Canvas.ForceUpdateCanvases();
      fixture.Viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 15);
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[0].gameObject));

      fixture.Viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 100);
      fixture.Scroll.enabled = false;
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[0].gameObject));

      fixture.Scroll.enabled = true;
      clamp.Dispose();
      fixture.ScrollTo(90);
      Assert.That(fixture.Events.currentSelectedGameObject, Is.SameAs(fixture.Rows[0].gameObject));
    }

    private static ScrollSelectionVisibility Bind(ScrollFixture fixture, Func<bool> ownsSelection)
      => new(fixture.Scroll, () => fixture.Rows, ownsSelection);

    [ExecuteAlways]
    public sealed class ScrollTestEventSystem : EventSystem { }

    private sealed class ScrollFixture : IDisposable
    {
      private readonly GameObject root = new("Scroll selection test");
      private readonly EventSystem previousEvents = EventSystem.current;

      public EventSystem Events { get; }
      public ScrollRect Scroll { get; }
      public RectTransform Viewport { get; }
      public RectTransform Content { get; }
      public Selectable[] Rows { get; } = new Selectable[6];
      public GameObject OtherControl { get; }

      public ScrollFixture()
      {
        Events = root.AddComponent<ScrollTestEventSystem>();
        EventSystem.current = Events;
        Assert.That(EventSystem.current, Is.SameAs(Events));
        var scrollTransform = CreateRect("Scroll", root.transform, 100);
        Scroll = scrollTransform.gameObject.AddComponent<ScrollRect>();
        Scroll.horizontal = false;
        Viewport = CreateRect("Viewport", scrollTransform, 100);
        Content = CreateRect("Content", Viewport, 270);
        Scroll.viewport = Viewport;
        Scroll.content = Content;
        for (int i = 0; i < Rows.Length; i++)
        {
          var control = CreateRect($"Row {i}", Content, 30);
          control.anchoredPosition = new Vector2(0, -40 * i);
          Rows[i] = control.gameObject.AddComponent<Button>();
        }
        ScrollIntoViewOnSelect.Install(scrollTransform);
        OtherControl = CreateRect("Outside", root.transform, 30).gameObject;
        OtherControl.AddComponent<Button>();
      }

      public void Select(int index) => Events.SetSelectedGameObject(Rows[index].gameObject);

      public void ExtendRowBounds(int index, float height)
      {
        var row = (RectTransform)Rows[index].transform;
        var related = CreateRect("Full row", Content, height);
        related.anchoredPosition = row.anchoredPosition;
        row.GetComponent<ScrollIntoViewOnSelect>().Related = related;
      }

      public void ScrollTo(float contentOffset)
      {
        Content.anchoredPosition = new Vector2(0, contentOffset);
        Scroll.velocity = new Vector2(0, 50);
        Scroll.onValueChanged.Invoke(Vector2.zero);
      }

      public void Dispose()
      {
        Events.SetSelectedGameObject(null);
        Object.DestroyImmediate(root);
        if (previousEvents != null) EventSystem.current = previousEvents;
      }

      private static RectTransform CreateRect(string name, Transform parent, float height)
      {
        var element = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)element.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.sizeDelta = new Vector2(100, height);
        rect.anchoredPosition = Vector2.zero;
        return rect;
      }
    }
  }
}
