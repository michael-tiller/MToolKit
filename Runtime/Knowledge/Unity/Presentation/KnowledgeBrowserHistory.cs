using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("MToolKit.Knowledge.Presentation.Tests")]

namespace MToolKit.Knowledge.Unity.Presentation
{
  internal enum KnowledgePage { Index, Category, Collection, Entry }

  internal readonly struct KnowledgeRoute : IEquatable<KnowledgeRoute>
  {
    private KnowledgeRoute(KnowledgePage page, KnowledgeId id, string target)
    {
      Page = page;
      Id = id;
      Target = target;
    }

    public KnowledgePage Page { get; }
    public KnowledgeId Id { get; }
    public string Target { get; }

    public static KnowledgeRoute Index => default;

    public static KnowledgeRoute Entry(KnowledgeId id, string section = null)
    {
      var reference = new KnowledgeReference(id, section);
      return new KnowledgeRoute(KnowledgePage.Entry, reference.EntryId, reference.SectionId);
    }

    public static KnowledgeRoute Category(string category)
    {
      if (string.IsNullOrWhiteSpace(category))
        throw new ArgumentException("A category path is required.", nameof(category));
      return new KnowledgeRoute(KnowledgePage.Category, default, category);
    }

    public static KnowledgeRoute Collection(KnowledgeId collection)
    {
      if (collection.Value == null)
        throw new ArgumentException("A collection identifier is required.", nameof(collection));
      return new KnowledgeRoute(KnowledgePage.Collection, collection, null);
    }

    public bool Equals(KnowledgeRoute other) => Page == other.Page && Id == other.Id &&
      string.Equals(Target, other.Target, StringComparison.Ordinal);
    public override bool Equals(object obj) => obj is KnowledgeRoute other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Page, Id, Target);
  }

  internal sealed class KnowledgeBrowserHistory
  {
    private readonly Stack<(KnowledgeRoute Route, float Scroll, int Page)> back = new();
    private readonly Stack<(KnowledgeRoute Route, float Scroll, int Page)> forward = new();

    public KnowledgeRoute Route { get; private set; }
    public float Scroll { get; private set; } = 1;
    public int ResultPage { get; set; }
    public bool CanForward => forward.Count != 0;

    public void Reset(KnowledgeRoute route)
    {
      back.Clear();
      forward.Clear();
      Set((route, 1, 0));
    }

    public bool Open(KnowledgeRoute route, float scroll)
    {
      if (route.Equals(Route)) return false;
      back.Push((Route, scroll, ResultPage));
      forward.Clear();
      Set((route, 1, 0));
      return true;
    }

    public bool TryBack(float scroll) => Move(back, forward, scroll);
    public bool TryForward(float scroll) => Move(forward, back, scroll);

    private bool Move(Stack<(KnowledgeRoute, float, int)> from,
      Stack<(KnowledgeRoute, float, int)> to, float scroll)
    {
      if (!from.TryPop(out var point)) return false;
      to.Push((Route, scroll, ResultPage));
      Set(point);
      return true;
    }

    private void Set((KnowledgeRoute Route, float Scroll, int Page) point)
    {
      Route = point.Route;
      Scroll = point.Scroll;
      ResultPage = point.Page;
    }
  }
}
