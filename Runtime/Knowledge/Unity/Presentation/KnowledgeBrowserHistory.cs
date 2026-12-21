using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("MToolKit.Knowledge.Presentation.Tests")]

namespace MToolKit.Knowledge.Unity.Presentation
{
  internal enum KnowledgePage { Index, Category, Collection, Entry, All }

  internal readonly struct KnowledgeRoute : IEquatable<KnowledgeRoute>
  {
    private KnowledgeRoute(KnowledgePage page, KnowledgeId id, string target,
      KnowledgeReadingMode readingMode = KnowledgeReadingMode.Continuous, string browsePath = null)
    {
      Page = page;
      Id = id;
      Target = target;
      ReadingMode = readingMode;
      BrowsePath = browsePath;
    }

    public KnowledgePage Page { get; }
    public KnowledgeId Id { get; }
    public string Target { get; }
    public KnowledgeReadingMode ReadingMode { get; }
    public string BrowsePath { get; }

    public static KnowledgeRoute Index => default;
    public static KnowledgeRoute All => new KnowledgeRoute(KnowledgePage.All, default, null);

    public static KnowledgeRoute Entry(KnowledgeId id, string section = null,
      KnowledgeReadingMode readingMode = KnowledgeReadingMode.Continuous, string browsePath = null)
    {
      if (!Enum.IsDefined(typeof(KnowledgeReadingMode), readingMode))
        throw new ArgumentOutOfRangeException(nameof(readingMode));
      var reference = new KnowledgeReference(id, section);
      return new KnowledgeRoute(KnowledgePage.Entry, reference.EntryId, reference.SectionId, readingMode, browsePath);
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

    public bool Equals(KnowledgeRoute other) => Page == other.Page && Id == other.Id && ReadingMode == other.ReadingMode &&
      string.Equals(Target, other.Target, StringComparison.Ordinal) &&
      string.Equals(BrowsePath, other.BrowsePath, StringComparison.Ordinal);
    public override bool Equals(object obj) => obj is KnowledgeRoute other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Page, Id, Target, ReadingMode, BrowsePath);
  }

  internal sealed class KnowledgeBrowserHistory
  {
    private readonly Stack<Visit> back = new();
    private readonly Stack<Visit> forward = new();
    private Dictionary<string, int> rendererPages;

    public KnowledgeRoute Route { get; private set; }
    public float Scroll { get; private set; } = 1;
    public int ResultPage { get; set; }
    public int RelationshipPage { get; set; }
    public string Focus { get; private set; }
    public string Query { get; set; } = string.Empty;
    public bool CanForward => forward.Count != 0;

    public int GetRendererPage(string region) =>
      rendererPages != null && rendererPages.TryGetValue(region, out int page) ? page : 0;

    public void SetRendererPage(string region, int page)
    {
      if (page > 0) (rendererPages ??= new Dictionary<string, int>(StringComparer.Ordinal))[region] = page;
      else rendererPages?.Remove(region);
    }

    public void Reset(KnowledgeRoute route)
    {
      back.Clear();
      forward.Clear();
      Set(new Visit(route));
    }

    public bool Open(KnowledgeRoute route, float scroll, string focus = null)
    {
      if (route.Equals(Route)) return false;
      back.Push(Capture(scroll, focus));
      forward.Clear();
      Set(new Visit(route));
      return true;
    }

    public bool TryBack(float scroll, string focus = null) => Move(back, forward, scroll, focus);
    public bool TryForward(float scroll, string focus = null) => Move(forward, back, scroll, focus);

    private bool Move(Stack<Visit> from, Stack<Visit> to, float scroll, string focus)
    {
      if (!from.TryPop(out var point)) return false;
      to.Push(Capture(scroll, focus));
      Set(point);
      return true;
    }

    private Visit Capture(float scroll, string focus) =>
      new Visit(Route, scroll, ResultPage, RelationshipPage, focus, rendererPages, Query);

    private void Set(Visit point)
    {
      Route = point.Route;
      Scroll = point.Scroll;
      ResultPage = point.ResultPage;
      RelationshipPage = point.RelationshipPage;
      Focus = point.Focus;
      Query = point.Query;
      rendererPages = point.RendererPages;
    }

    private readonly struct Visit
    {
      public Visit(KnowledgeRoute route, float scroll = 1, int resultPage = 0, int relationshipPage = 0,
        string focus = null, Dictionary<string, int> rendererPages = null, string query = "")
      {
        Route = route;
        Scroll = scroll;
        ResultPage = resultPage;
        RelationshipPage = relationshipPage;
        Focus = focus;
        RendererPages = rendererPages;
        Query = query;
      }

      public KnowledgeRoute Route { get; }
      public float Scroll { get; }
      public int ResultPage { get; }
      public int RelationshipPage { get; }
      public string Focus { get; }
      public Dictionary<string, int> RendererPages { get; }
      public string Query { get; }
    }
  }
}
