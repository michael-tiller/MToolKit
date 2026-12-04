using System;
using System.Collections.Generic;
using System.Linq;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public enum KnowledgeTextStyle { Body, Heading, Secondary }

  public interface IKnowledgeSectionRenderer
  {
    string Kind { get; }
    void Render(KnowledgeSection section, KnowledgeRenderContext context);
  }

  public sealed class KnowledgeRenderContext
  {
    private readonly KnowledgeBrowserView browser;

    internal KnowledgeRenderContext(KnowledgeBrowserView browser) => this.browser = browser;

    public string Localize(string key, string fallback) => browser.Localize(key, fallback);
    public void Text(string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body) =>
      browser.AddText(KnowledgeMarkdown.Escape(value), style);
    public void Markdown(string value) => MarkdownSectionRenderer.RenderMarkdown(value, this);
    public void Link(KnowledgeReference target) => browser.AddReference(target);
    public void Image(string resource, string alternativeText = null) => browser.AddImage(resource, alternativeText);

    internal void StyledText(string value, KnowledgeTextStyle style = KnowledgeTextStyle.Body) =>
      browser.AddText(value, style);
  }

  internal sealed class KnowledgeRendererRegistry
  {
    private readonly Dictionary<string, IKnowledgeSectionRenderer> renderers = new(StringComparer.Ordinal)
    {
      ["markdown"] = new MarkdownSectionRenderer(),
      ["properties"] = new PropertiesSectionRenderer(),
      ["table"] = new TableSectionRenderer(),
      ["media"] = new MediaSectionRenderer(),
      ["reference"] = new ReferenceSectionRenderer()
    };

    public KnowledgeRendererRegistry(IEnumerable<IKnowledgeSectionRenderer> extensions)
    {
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
      foreach (var block in KnowledgeMarkdown.Parse(value))
      {
        switch (block.Kind)
        {
          case KnowledgeMarkdownKind.Heading:
            context.StyledText(KnowledgeMarkdown.FormatInline(block.Text), KnowledgeTextStyle.Heading);
            break;
          case KnowledgeMarkdownKind.Paragraph:
          case KnowledgeMarkdownKind.ListItem:
            context.StyledText(KnowledgeMarkdown.FormatInline(block.Text));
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
  }

  internal sealed class PropertiesSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "properties";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      foreach (var row in section.Content.Split('\n').Where(row => !string.IsNullOrWhiteSpace(row)))
      {
        var fields = row.Split(new[] { '|' }, 2);
        if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]))
        {
          context.Text(row);
          continue;
        }

        var key = fields[0].Trim();
        context.Text(context.Localize("knowledge.property." + key, key), KnowledgeTextStyle.Secondary);
        context.Text(fields[1].Trim());
      }
    }
  }

  internal sealed class TableSectionRenderer : IKnowledgeSectionRenderer
  {
    public string Kind => "table";

    public void Render(KnowledgeSection section, KnowledgeRenderContext context)
    {
      var rows = section.Content.Split('\n').Where(row => !string.IsNullOrWhiteSpace(row))
        .Select(row => row.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray()).ToArray();
      if (rows.Length == 0) return;

      var labels = rows[0];
      for (int row = 1; row < rows.Length; row++)
      {
        var values = rows[row];
        if (values.All(IsDivider)) continue;
        for (int column = 0; column < values.Length; column++)
        {
          if (column < labels.Length && labels[column].Length != 0)
            context.Text(context.Localize("knowledge.property." + labels[column], labels[column]),
              KnowledgeTextStyle.Secondary);
          context.Text(values[column]);
        }
        context.Text(" ");
      }
    }

    private static bool IsDivider(string cell)
    {
      var divider = cell.Trim(':');
      return divider.Length >= 3 && divider.All(character => character == '-');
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
