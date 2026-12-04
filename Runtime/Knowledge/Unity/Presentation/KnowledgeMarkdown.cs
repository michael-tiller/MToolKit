using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace MToolKit.Knowledge.Unity.Presentation
{
  internal enum KnowledgeMarkdownKind { Heading, Paragraph, ListItem, Image, Code }

  internal readonly struct KnowledgeMarkdownBlock
  {
    public KnowledgeMarkdownBlock(KnowledgeMarkdownKind kind, string text, string resource = null)
    {
      Kind = kind;
      Text = text;
      Resource = resource;
    }

    public KnowledgeMarkdownKind Kind { get; }
    public string Text { get; }
    public string Resource { get; }
  }

  internal static class KnowledgeMarkdown
  {
    private static readonly Regex Heading = new(@"^#{1,6}\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex List = new(@"^([-+*]|\d+[.)])\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex Image = new(@"^!\[([^\]]*)\]\(([a-zA-Z0-9][a-zA-Z0-9_.-]*(?:/[a-zA-Z0-9][a-zA-Z0-9_.-]*)*)\)$",
      RegexOptions.CultureInvariant);
    private static readonly Regex Fence = new(@"^ {0,3}(\x60{3,}|~{3,})(.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex InlineStyle = new(@"(\*\*|__)(\S.*?\S|\S)\1|(\*|_)(\S[^*_]*?\S|\S)\3",
      RegexOptions.CultureInvariant);

    public static IReadOnlyList<KnowledgeMarkdownBlock> Parse(string markdown)
    {
      var blocks = new List<KnowledgeMarkdownBlock>();
      var buffer = new StringBuilder();
      string fence = null;
      foreach (var line in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
      {
        var marker = Fence.Match(line);
        if (fence != null)
        {
          if (marker.Success && marker.Groups[1].Value[0] == fence[0] &&
            marker.Groups[1].Length >= fence.Length && string.IsNullOrWhiteSpace(marker.Groups[2].Value))
          {
            Flush(buffer, KnowledgeMarkdownKind.Code, blocks);
            fence = null;
          }
          else
          {
            buffer.Append(line).Append('\n');
          }

          continue;
        }

        if (marker.Success && (marker.Groups[1].Value[0] != '\u0060' ||
          !marker.Groups[2].Value.Contains("\u0060")))
        {
          Flush(buffer, KnowledgeMarkdownKind.Paragraph, blocks);
          fence = marker.Groups[1].Value;
          continue;
        }

        var trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
          Flush(buffer, KnowledgeMarkdownKind.Paragraph, blocks);
          continue;
        }

        var heading = Heading.Match(trimmed);
        var item = List.Match(trimmed);
        var image = Image.Match(trimmed);
        if (heading.Success || item.Success || image.Success)
        {
          Flush(buffer, KnowledgeMarkdownKind.Paragraph, blocks);
          if (heading.Success)
            blocks.Add(new KnowledgeMarkdownBlock(KnowledgeMarkdownKind.Heading, heading.Groups[1].Value));
          else if (item.Success)
            blocks.Add(new KnowledgeMarkdownBlock(KnowledgeMarkdownKind.ListItem,
              (char.IsDigit(item.Groups[1].Value[0]) ? item.Groups[1].Value : "•") + " " + item.Groups[2].Value));
          else
            blocks.Add(new KnowledgeMarkdownBlock(KnowledgeMarkdownKind.Image, image.Groups[1].Value, image.Groups[2].Value));
          continue;
        }

        if (buffer.Length != 0) buffer.Append(' ');
        buffer.Append(trimmed);
      }

      Flush(buffer, fence == null ? KnowledgeMarkdownKind.Paragraph : KnowledgeMarkdownKind.Code, blocks);
      return blocks;
    }

    public static string FormatInline(string value) => InlineStyle.Replace(Escape(value), match =>
      match.Groups[1].Success ? $"<b>{match.Groups[2].Value}</b>" : $"<i>{match.Groups[4].Value}</i>");

    // Treat supplied Markdown, labels and values as text before injecting any allowed styles.
    public static string Escape(string value) => (value ?? string.Empty).Replace('<', '＜').Replace('>', '＞');

    private static void Flush(StringBuilder buffer, KnowledgeMarkdownKind kind, List<KnowledgeMarkdownBlock> blocks)
    {
      if (buffer.Length == 0) return;
      if (kind == KnowledgeMarkdownKind.Code && buffer[buffer.Length - 1] == '\n') buffer.Length--;
      blocks.Add(new KnowledgeMarkdownBlock(kind, buffer.ToString()));
      buffer.Clear();
    }
  }
}
