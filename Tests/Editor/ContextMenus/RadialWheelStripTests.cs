using System;
using System.Collections.Generic;
using System.Linq;
using MToolKit.ContextMenus;
using MToolKit.ContextMenus.Configuration;
using MToolKit.ContextMenus.Presentation;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.ContextMenus
{
  public sealed class RadialWheelStripTests
  {
    [Test]
    public void SessionExposesReadOnlyWheelOrderWhileTheGroupIsOpen()
    {
      // Resolve the API by name so the baseline compiles and can demonstrate the missing contract.
      var wheelsProperty = typeof(MenuSession).GetProperty("Wheels");
      Assert.That(wheelsProperty, Is.Not.Null, "The wheel strip needs the session's ordered wheel sets.");

      using var session = new MenuSession();
      var equipment = Wheel("equipment", "Equipment");
      var tools = Wheel("tools", "Tools");
      var group = new MenuWheelGroup(new[] { equipment, tools }, initialWheelId: "tools");
      IReadOnlyList<MenuWheelSet> Wheels() => (IReadOnlyList<MenuWheelSet>)wheelsProperty.GetValue(session);

      Assert.That(Wheels(), Is.Empty);
      session.OpenGroup(group, new MenuContext());
      Assert.That(Wheels(), Is.SameAs(group.Wheels));
      Assert.That(Wheels(), Is.EqualTo(new[] { equipment, tools }));
      Assert.That(session.ActiveWheel, Is.SameAs(tools));

      Assert.That(session.CycleWheel(1), Is.True);
      Assert.That(Wheels(), Is.EqualTo(new[] { equipment, tools }));
      Assert.That(session.ActiveWheel, Is.SameAs(equipment));

      session.Close();
      Assert.That(Wheels(), Is.Empty);
      session.Open(equipment.Actions, new MenuContext());
      Assert.That(Wheels(), Is.Empty);
    }

    [Test]
    public void StripUsesLocalizedNamesAndMovesItsPassiveMarkerWithoutOverlap()
    {
      var type = typeof(RadialMenuPresenter).Assembly.GetType("MToolKit.ContextMenus.Presentation.RadialWheelStrip");
      Assert.That(type, Is.Not.Null, "The radial layout needs a strip for the ordered wheel names.");
      var bind = type.GetMethod("Bind");
      Assert.That(bind, Is.Not.Null);

      var canvasObject = new GameObject("Wheel strip canvas", typeof(RectTransform), typeof(Canvas));
      var root = MenuWidgetFactory.Rect("Presenter", canvasObject.transform);
      var skin = ScriptableObject.CreateInstance<MenuSkin>();
      var strip = (IDisposable)Activator.CreateInstance(type, new object[] { root });
      try
      {
        using var session = new MenuSession();
        using var context = new MenuPresentationContext(canvasObject.GetComponent<Canvas>(), Vector2.zero,
          labelOverride: label => label.IsLocalized ? new string('W', 80) + label.Key : label.Fallback);
        skin.SetColor(MenuVisualRole.Label, Color.white, MenuThemeState.Normal);
        skin.SetColor(MenuVisualRole.Label, Color.yellow, MenuThemeState.Selected);
        skin.SetColor(MenuVisualRole.Selected, Color.cyan, MenuThemeState.Selected);
        var equipment = Wheel("equipment", "Equipment");
        var tools = Wheel("tools", "Tools");
        var supplies = Wheel("supplies", "Supplies");
        void Bind() => bind.Invoke(strip, new object[] { session, context, new MenuThemeContext(skin), 100f, 8f });

        session.OpenGroup(new MenuWheelGroup(new[] { equipment, tools, supplies }, initialWheelId: "tools"),
          new MenuContext());
        Bind();
        var labels = root.GetComponentsInChildren<TMP_Text>(false);
        Assert.That(labels.Select(label => label.text).ToArray(), Is.EqualTo(new[]
        {
          new string('W', 80) + "equipment", new string('W', 80) + "tools", new string('W', 80) + "supplies"
        }));
        Assert.That(labels.All(label => !label.raycastTarget && label.overflowMode == TextOverflowModes.Ellipsis), Is.True);

        var marker = root.GetComponentsInChildren<Image>(false).Single();
        Assert.That(marker.raycastTarget, Is.False);
        Assert.That(marker.color, Is.EqualTo(Color.cyan));
        Assert.That(labels[1].color, Is.EqualTo(Color.yellow));
        Assert.That(marker.rectTransform.anchoredPosition.x, Is.EqualTo(labels[1].rectTransform.anchoredPosition.x));
        var corners = new Vector3[4];
        float previousRight = -100;
        foreach (var label in labels)
        {
          label.rectTransform.GetWorldCorners(corners);
          var left = root.InverseTransformPoint(corners[0]);
          var right = root.InverseTransformPoint(corners[2]);
          Assert.That(left.y, Is.GreaterThanOrEqualTo(108));
          Assert.That(left.x, Is.GreaterThanOrEqualTo(previousRight - .01f));
          Assert.That(right.x, Is.LessThanOrEqualTo(100.01f));
          previousRight = right.x;
        }

        Assert.That(session.CycleWheel(1), Is.True);
        Bind();
        Assert.That(labels[1].color, Is.EqualTo(Color.white));
        Assert.That(labels[2].color, Is.EqualTo(Color.yellow));
        Assert.That(marker.rectTransform.anchoredPosition.x, Is.EqualTo(labels[2].rectTransform.anchoredPosition.x));

        session.OpenGroup(new MenuWheelGroup(new[] { equipment }), new MenuContext());
        Bind();
        Assert.That(root.GetComponentsInChildren<TMP_Text>(false), Is.Empty);
        Assert.That(root.GetComponentsInChildren<Image>(false), Is.Empty);
      }
      finally
      {
        strip.Dispose();
        Object.DestroyImmediate(skin);
        Object.DestroyImmediate(canvasObject);
      }
    }

    private static MenuWheelSet Wheel(string id, string label)
      => new MenuWheelSet(id, new MenuLabel(label, id), new[]
      {
        new MenuAction(id, new MenuLabel(label), new MenuCommandBehavior(_ => { }, MenuActionOutcome.Keep))
      });
  }
}
