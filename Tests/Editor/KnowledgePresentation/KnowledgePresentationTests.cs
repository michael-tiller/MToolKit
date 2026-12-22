using System;
using System.Linq;
using NUnit.Framework;

namespace MToolKit.Knowledge.Unity.Presentation.Tests
{
  public sealed class KnowledgePresentationTests
  {
    [Test]
    public void HistoryPreservesSectionTargetsAndOriginAndClearsForwardOnNewNavigation()
    {
      var origin = KnowledgeRoute.Category("workshop/materials");
      var iron = KnowledgeRoute.Entry(new KnowledgeId("materials.iron"), "strength");
      var recipe = KnowledgeRoute.Entry(new KnowledgeId("recipes.smelt"));
      var history = new KnowledgeBrowserHistory();
      history.Reset(origin);
      history.Open(iron, .31f);
      history.Open(recipe, .64f);
      Assert.That(history.TryBack(.23f), Is.True);
      Assert.That(history.Route, Is.EqualTo(iron));
      Assert.That(history.Scroll, Is.EqualTo(.64f));
      Assert.That(history.TryBack(.64f), Is.True);
      Assert.That(history.Route, Is.EqualTo(origin));
      Assert.That(history.Scroll, Is.EqualTo(.31f));
      Assert.That(history.TryBack(.31f), Is.False);
      Assert.That(history.TryForward(.31f), Is.True);
      Assert.That(history.Route, Is.EqualTo(iron));
      Assert.That(history.CanForward, Is.True);
      history.Open(KnowledgeRoute.Index, .64f);
      Assert.That(history.CanForward, Is.False);
    }

    [Test]
    public void HistoryRestoresOriginatingVisualSlotAndItsRelationshipPage()
    {
      var history = new KnowledgeBrowserHistory();
      var material = KnowledgeRoute.Entry(new KnowledgeId("materials.iron"));
      var recipe = KnowledgeRoute.Entry(new KnowledgeId("recipes.smelt"));
      history.Reset(material);
      history.RelationshipPage = 2;
      history.SetRendererPage("section:ingredients/ingredient:0", 2);
      history.Open(recipe, .37f, "ingredients/item-slot:materials.iron");

      Assert.That(history.RelationshipPage, Is.Zero);
      Assert.That(history.GetRendererPage("section:ingredients/ingredient:0"), Is.Zero);
      Assert.That(history.TryBack(.63f, "recipe/outputs"), Is.True);
      Assert.That(history.Focus, Is.EqualTo("ingredients/item-slot:materials.iron"));
      Assert.That(history.Scroll, Is.EqualTo(.37f));
      Assert.That(history.RelationshipPage, Is.EqualTo(2));
      Assert.That(history.GetRendererPage("section:ingredients/ingredient:0"), Is.EqualTo(2));
      Assert.That(history.TryForward(.4f), Is.True);
      Assert.That(history.Focus, Is.EqualTo("recipe/outputs"));
    }

    [Test]
    public void HistoryRestoresBrowsePathQueryPageAndExpandedSectionPerVisit()
    {
      var history = new KnowledgeBrowserHistory();
      var recipeId = new KnowledgeId("recipes.smelt");
      var category = KnowledgeRoute.Category("manufacturing/metal");
      var recipe = KnowledgeRoute.Entry(recipeId, browsePath: "manufacturing/metal");
      history.Reset(category);
      history.Query = "smithing";
      history.ResultPage = 2;
      history.Open(recipe, .4f, "entry:recipes.smelt");
      history.SetRendererPage("ingredients/slot:1", 1);
      history.Open(KnowledgeRoute.Entry(new KnowledgeId("materials.iron")), .7f, "ingredients/slot:1/iron");

      Assert.That(history.TryBack(1), Is.True);
      Assert.That(history.Route.BrowsePath, Is.EqualTo("manufacturing/metal"));
      Assert.That(history.GetRendererPage("ingredients/slot:1"), Is.EqualTo(1));
      Assert.That(history.Focus, Is.EqualTo("ingredients/slot:1/iron"));
      Assert.That(history.Scroll, Is.EqualTo(.7f));
      Assert.That(history.TryBack(.7f), Is.True);
      Assert.That(history.Route, Is.EqualTo(category));
      Assert.That(history.Focus, Is.EqualTo("entry:recipes.smelt"));
      Assert.That(history.Query, Is.EqualTo("smithing"));
      Assert.That(history.ResultPage, Is.EqualTo(2));
      Assert.That(history.TryForward(.4f), Is.True);
      Assert.That(history.Route, Is.EqualTo(recipe));
      Assert.That(history.Query, Is.Empty);
      Assert.That(history.Open(KnowledgeRoute.Entry(recipeId, browsePath: "recipes/refining"), 1), Is.True);
    }

    [Test]
    public void MarkdownParsesHeadingsParagraphsEmphasisListsAndImageKeys()
    {
      var blocks = KnowledgeMarkdown.Parse("# Forging\n\nA **strong** tool.\n\n- One\n2. Two\n\n![Hammer](workshop/hammer)\n");
      Assert.That(blocks.Select(block => block.Kind), Is.EqualTo(new[]
      {
        KnowledgeMarkdownKind.Heading,
        KnowledgeMarkdownKind.Paragraph,
        KnowledgeMarkdownKind.ListItem,
        KnowledgeMarkdownKind.ListItem,
        KnowledgeMarkdownKind.Image
      }));
      Assert.That(blocks[4].Resource, Is.EqualTo("workshop/hammer"));
      Assert.That(KnowledgeMarkdown.FormatInline(blocks[1].Text), Is.EqualTo("A <b>strong</b> tool."));
    }

    [Test]
    public void RawTmpTagsAndMarkdownInCodeRemainLiteral()
    {
      var blocks = KnowledgeMarkdown.Parse("~~~\n# Heading\n*literal*\n~~~");
      Assert.That(blocks.Single().Kind, Is.EqualTo(KnowledgeMarkdownKind.Code));
      Assert.That(blocks[0].Text, Is.EqualTo("# Heading\n*literal*"));
      Assert.That(KnowledgeMarkdown.FormatInline("<size=0>*value*</size>"), Does.Not.Contain("<size"));
    }

    [Test]
    public void CustomRendererMayExtendOrReplaceAKindAndDuplicatesFail()
    {
      var replacement = new TestRenderer("markdown");
      var custom = new TestRenderer("projection");
      var registry = new KnowledgeRendererRegistry(new[] { replacement, custom });
      Assert.That(registry.TryGet("markdown", out var markdown), Is.True);
      Assert.That(markdown, Is.SameAs(replacement));
      Assert.That(registry.TryGet("projection", out var projection), Is.True);
      Assert.That(projection, Is.SameAs(custom));
      Assert.That(registry.TryGet("table", out _), Is.True);
      Assert.That(registry.TryGet("unknown", out _), Is.False);
      Assert.Throws<ArgumentException>(() => new KnowledgeRendererRegistry(new[] { custom, custom }));
    }

    [Test]
    public void ResultPageClampsAfterDiscoveryOrLocaleChanges()
    {
      Assert.That(KnowledgeBrowserView.GetResultOffset(9, 0), Is.Zero);
      Assert.That(KnowledgeBrowserView.GetResultOffset(9, 25), Is.EqualTo(24));
      Assert.That(KnowledgeBrowserView.GetResultOffset(9, 24), Is.Zero);
      Assert.That(KnowledgeBrowserView.GetResultOffset(3, 10_000), Is.EqualTo(72));
    }

    private sealed class TestRenderer : IKnowledgeSectionRenderer
    {
      public TestRenderer(string kind) => Kind = kind;
      public string Kind { get; }
      public void Render(KnowledgeSection section, KnowledgeRenderContext context) { }
    }
  }
}
