using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace MToolKit.Knowledge.Unity.Presentation.Tests
{
  public sealed class KnowledgeRendererLifetimeTests
  {
    [Test]
    public void OwnedActionsCancelFirstAndDisposeInReverseOrder()
    {
      var scope = new KnowledgeRenderScope();
      var observed = new List<string>();
      var token = scope.Token;
      using var registration = token.Register(() => observed.Add("cancel"));
      scope.Own(() => observed.Add("first"));
      scope.Own(() => observed.Add("second"));
      scope.Dispose();
      scope.Dispose();
      scope.Own(() => observed.Add("late"));

      Assert.That(observed, Is.EqualTo(new[] { "cancel", "second", "first", "late" }));
      Assert.That(token.IsCancellationRequested, Is.True);
    }

    [Test]
    public void DuplicateDynamicKeysFailAtRegistration()
    {
      var resolver = new TestResolver("fixtures.stats");
      Assert.Throws<ArgumentException>(() => new KnowledgeRendererRegistry(
        Array.Empty<IKnowledgeSectionRenderer>(), new[] { resolver, resolver }));
    }

    [Test]
    public void TableWidthAdaptsToAvailableSpaceAndHostTextScale()
    {
      Assert.That(TableSectionRenderer.CanUseColumns(700, 1, 3), Is.True);
      Assert.That(TableSectionRenderer.CanUseColumns(250, 1, 3), Is.False);
      Assert.That(TableSectionRenderer.CanUseColumns(700, 2.5f, 3), Is.False);
    }

    [Test]
    public void MarkdownCoalescesAdjacentTextWithoutMergingMediaAndHeadings()
    {
      var blocks = MarkdownSectionRenderer.PresentationBlocks(
        "First **strong** paragraph.\n\nSecond paragraph.\n\n- First\n- Second\n# Heading\n![Image](workshop/hammer)").ToArray();
      Assert.That(blocks.Select(block => block.Kind), Is.EqualTo(new[]
      {
        KnowledgeMarkdownKind.Paragraph, KnowledgeMarkdownKind.Heading, KnowledgeMarkdownKind.Image
      }));
      Assert.That(blocks[0].Text, Is.EqualTo("First <b>strong</b> paragraph.\n\nSecond paragraph.\n\n• First\n• Second"));
    }

    private sealed class TestResolver : IKnowledgeDynamicResolver
    {
      public TestResolver(string key) => Key = key;
      public string Key { get; }
      public event Action Invalidated { add { } remove { } }
      public UniTask RenderAsync(KnowledgeDynamicRequest request, KnowledgeRenderContext context) =>
        UniTask.CompletedTask;
    }
  }
}
