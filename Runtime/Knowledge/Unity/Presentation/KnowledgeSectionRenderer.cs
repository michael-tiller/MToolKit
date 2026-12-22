using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public enum KnowledgeTextStyle { Body, Heading, Secondary }

  public interface IKnowledgeSectionRenderer
  {
    string Kind { get; }
    void Render(KnowledgeSection section, KnowledgeRenderContext context);
  }

  /// <summary>Projects readable entries into a host's category tree. Null keeps the composition category.
  /// An empty list leaves the entry reachable through search, all entries, and direct links.</summary>
  public interface IKnowledgeBrowsePlacementProvider
  {
    IReadOnlyList<string> GetPaths(KnowledgeEntry entry);
  }

  /// <summary>Optional host presentation for the browser's published entries.
  /// Relationship groups contain only readable targets on the current page.</summary>
  public interface IKnowledgeEntryPresentation
  {
    /// <summary>Applies host UI policy to the laid-out panel once per browser attachment.</summary>
    void PreparePanel(RectTransform panel);
    void RenderHeader(KnowledgeEntry entry, KnowledgeRenderContext context);
    void RenderUndiscovered(KnowledgeRenderContext context);
    bool TryRenderSection(KnowledgeEntry entry, KnowledgeSection section, KnowledgeRenderContext context);
    bool TryRenderRelationships(string type, bool incoming, IReadOnlyList<KnowledgeEntry> targets,
      KnowledgeRenderContext context);
  }

  internal sealed class KnowledgeRendererRegistry
  {
    private readonly Dictionary<string, IKnowledgeSectionRenderer> renderers = new(StringComparer.Ordinal)
    {
      ["markdown"] = new MarkdownSectionRenderer(),
      ["properties"] = new PropertiesSectionRenderer(),
      ["table"] = new TableSectionRenderer(),
      ["media"] = new MediaSectionRenderer(),
      ["audio"] = new AudioSectionRenderer(),
      ["video"] = new VideoSectionRenderer(),
      ["reference"] = new ReferenceSectionRenderer()
    };

    public KnowledgeRendererRegistry(IEnumerable<IKnowledgeSectionRenderer> extensions,
      IEnumerable<IKnowledgeDynamicResolver> dynamicResolvers = null)
    {
      renderers["dynamic"] = new DynamicSectionRenderer(dynamicResolvers);
      var custom = new HashSet<string>(StringComparer.Ordinal);
      foreach (var renderer in extensions)
      {
        if (renderer == null || string.IsNullOrWhiteSpace(renderer.Kind) || !custom.Add(renderer.Kind))
          throw new ArgumentException("Each custom knowledge renderer requires a unique kind.", nameof(extensions));
        renderers[renderer.Kind] = renderer;
      }
    }

    public bool TryGet(string kind, out IKnowledgeSectionRenderer renderer) => renderers.TryGetValue(kind, out renderer);
  }

  internal sealed class MarkdownSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "markdown";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context) => RenderMarkdown(section.Content, context);

    internal static void RenderMarkdown(string value, KnowledgeRenderContext context)
    {
      foreach (var block in PresentationBlocks(value))
      {
        switch (block.Kind)
        {
          case KnowledgeMarkdownKind.Heading:
            context.StyledText(KnowledgeMarkdown.FormatInline(block.Text), KnowledgeTextStyle.Heading);
            break;
          case KnowledgeMarkdownKind.Paragraph:
            context.StyledText(block.Text);
            break;
          case KnowledgeMarkdownKind.Code:
            context.Text(block.Text, KnowledgeTextStyle.Secondary);
            break;
          case KnowledgeMarkdownKind.Image:
            context.Image(block.Resource, block.Text);
            break;
        }
      }
    }

    internal static IEnumerable<KnowledgeMarkdownBlock> PresentationBlocks(string value)
    {
      var text = new StringBuilder();
      var previous = KnowledgeMarkdownKind.Paragraph;
      foreach (var block in KnowledgeMarkdown.Parse(value))
      {
        if (block.Kind == KnowledgeMarkdownKind.Paragraph || block.Kind == KnowledgeMarkdownKind.ListItem)
        {
          if (text.Length > 0)
            text.Append(block.Kind == KnowledgeMarkdownKind.ListItem && previous == block.Kind ? "\n" : "\n\n");
          text.Append(KnowledgeMarkdown.FormatInline(block.Text));
          previous = block.Kind;
          continue;
        }

        if (text.Length > 0)
        {
          yield return new KnowledgeMarkdownBlock(KnowledgeMarkdownKind.Paragraph, text.ToString());
          text.Clear();
        }
        yield return block;
      }

      if (text.Length > 0)
        yield return new KnowledgeMarkdownBlock(KnowledgeMarkdownKind.Paragraph, text.ToString());
    }
  }

  internal sealed class PropertiesSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "properties";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      IReadOnlyList<KnowledgePropertyValue> properties;
      try { properties = KnowledgeSectionPayload.ParseProperties(section.Content); }
      catch (KnowledgePayloadException error)
      {
        context.Text(error.Message, KnowledgeTextStyle.Secondary);
        return;
      }

      bool useRow = TableSectionRenderer.CanUseColumns(context.AvailableWidth, context.TextScale, 2);
      foreach (var property in properties)
      {
        var row = useRow ? context.Row("Property row") : context.Column("Property");
        var label = row.Label(row.Localize("knowledge.property." + property.Label, property.Label),
          KnowledgeTextStyle.Secondary);
        var value = row.Label(property.Unit == null ? property.Value : $"{property.Value} {property.Unit}");
        if (useRow)
        {
          TableSectionRenderer.SetCellWidth(label, 1);
          TableSectionRenderer.SetCellWidth(value, 2);
        }

        if (property.Reference.HasValue)
          context.Link(property.Reference.Value);
      }
    }
  }

  internal sealed class TableSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "table";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      KnowledgeTable table;
      try { table = KnowledgeSectionPayload.ParseTable(section.Content); }
      catch (KnowledgePayloadException error)
      {
        context.Text(error.Message, KnowledgeTextStyle.Secondary);
        return;
      }

      if (table.Columns.Count == 0) return;

      var labels = table.Columns.Select(label => context.Localize("knowledge.property." + label, label)).ToArray();
      if (CanUseColumns(context.AvailableWidth, context.TextScale, labels.Length))
      {
        RenderRow(context.Row("Column headings"), labels, KnowledgeTextStyle.Heading);
        foreach (var row in table.Rows)
          RenderRow(context.Row("Table row"), row, KnowledgeTextStyle.Body);
        return;
      }

      foreach (var values in table.Rows)
      {
        var record = context.Column("Table record");
        for (int column = 0; column < values.Count; column++)
        {
          record.Text(labels[column], KnowledgeTextStyle.Secondary);
          record.Text(values[column]);
        }
      }
    }

    internal static bool CanUseColumns(float width, float textScale, int count) =>
      count > 0 && width >= 112 * textScale * count;

    private static void RenderRow(KnowledgeRenderContext row, IReadOnlyList<string> values, KnowledgeTextStyle style)
    {
      foreach (var value in values) SetCellWidth(row.Label(value, style), 1);
    }

    internal static void SetCellWidth(TMPro.TMP_Text label, float ratio)
    {
      var width = label.gameObject.AddComponent<LayoutElement>();
      width.minWidth = 16;
      width.preferredWidth = 16;
      width.flexibleWidth = ratio;
    }
  }

  internal sealed class MediaSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "media";
    public void Render(KnowledgeSection section, KnowledgeRenderContext context) =>
      context.Image(section.Resource, section.Content);
  }

  internal sealed class ReferenceSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "reference";
    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      if (section.Reference.HasValue) context.Link(section.Reference.Value);
    }
  }
}
