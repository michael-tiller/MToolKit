using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Unity.Presentation.Tests
{
  public sealed class KnowledgeReadingTests
  {
    private readonly KnowledgeId book = new("lore.journal");

    [TestCase(KnowledgeReadingMode.Paginated, true, false)]
    [TestCase(KnowledgeReadingMode.Continuous, false, false)]
    [TestCase(KnowledgeReadingMode.InformationPopup, false, true)]
    [TestCase(KnowledgeReadingMode.InformationSequence, true, true)]
    public void ModesShareTheRouteWithExplicitPresentationSemantics(
      KnowledgeReadingMode mode, bool paginated, bool informational)
    {
      Assert.That(KnowledgeRoute.Entry(book, "page-one", mode).ReadingMode, Is.EqualTo(mode));
      Assert.That(KnowledgeReading.IsPaginated(mode), Is.EqualTo(paginated));
      Assert.That(KnowledgeReading.IsInformational(mode), Is.EqualTo(informational));
    }

    [Test]
    public void ReaderRouteAndPagePersistAcrossReviewWithoutMutatingProgress()
    {
      var state = new KnowledgeState();
      var history = new KnowledgeBrowserHistory();
      history.Reset(KnowledgeRoute.Entry(book, readingMode: KnowledgeReadingMode.InformationSequence));
      history.ResultPage = 2;
      Assert.That(history.Open(KnowledgeRoute.Entry(book), .5f), Is.True);
      Assert.That(history.TryBack(1), Is.True);
      Assert.That(history.Route.ReadingMode, Is.EqualTo(KnowledgeReadingMode.InformationSequence));
      Assert.That(history.ResultPage, Is.EqualTo(2));
      Assert.That(history.Scroll, Is.EqualTo(.5f));
      Assert.That(state.IsRead(book), Is.False);
      Assert.That(state.IsDiscovered(book), Is.False);
    }

    [Test]
    public void PageResolutionUsesOnlyCurrentlyVisibleSectionsAndClampsAfterRefresh()
    {
      var sections = new List<KnowledgeSection>
      {
        new("open", "markdown", "Together."),
        new("appendix", "markdown", "Ending.")
      };
      Assert.That(KnowledgeReading.ResolvePage(sections, 0, "appendix"), Is.EqualTo(1));
      Assert.That(KnowledgeReading.ResolvePage(sections, 4, "locked"), Is.EqualTo(1));
      Assert.That(KnowledgeReading.ResolvePage(sections, -1, null), Is.EqualTo(0));
      Assert.That(KnowledgeReading.ResolvePage(Array.Empty<KnowledgeSection>(), 9, null), Is.EqualTo(0));
    }

    [Test]
    public void InvalidReadingModeCannotEnterHistory()
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => KnowledgeRoute.Entry(book, readingMode: (KnowledgeReadingMode)55));
    }
  }
}
