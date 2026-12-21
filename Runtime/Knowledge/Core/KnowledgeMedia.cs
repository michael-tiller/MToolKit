using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MToolKit.Knowledge
{
    /// <summary>Identifies logical media references in portable Knowledge sections.</summary>
    public static class KnowledgeMedia
    {
        private static readonly Regex Image = new Regex(
            @"^!\[([^\]]*)\]\(([a-zA-Z0-9][a-zA-Z0-9_.-]*(?:/[a-zA-Z0-9][a-zA-Z0-9_.-]*)*)\)$",
            RegexOptions.CultureInvariant);
        private static readonly Regex Fence = new Regex(@"^ {0,3}(\x60{3,}|~{3,})(.*)$", RegexOptions.CultureInvariant);

        public static bool TryParseMarkdownImage(string line, out string alternativeText, out string resourceKey)
        {
            var match = Image.Match((line ?? string.Empty).Trim());
            alternativeText = match.Success ? match.Groups[1].Value : null;
            resourceKey = match.Success ? match.Groups[2].Value : null;
            return match.Success;
        }

        public static IEnumerable<string> GetResourceKeys(KnowledgeSection section)
        {
            if (section == null)
                throw new ArgumentNullException(nameof(section));

            if (section.Kind == "media" || section.Kind == "audio" || section.Kind == "video")
            {
                if (section.Resource != null)
                    yield return section.Resource;
                yield break;
            }

            if (section.Kind != "markdown")
                yield break;

            string fence = null;
            foreach (var line in section.Content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var marker = Fence.Match(line);
                if (fence != null)
                {
                    if (marker.Success && marker.Groups[1].Value[0] == fence[0] &&
                        marker.Groups[1].Length >= fence.Length && string.IsNullOrWhiteSpace(marker.Groups[2].Value))
                    {
                        fence = null;
                    }
                    continue;
                }

                if (marker.Success && (marker.Groups[1].Value[0] != '\u0060' ||
                    !marker.Groups[2].Value.Contains("\u0060")))
                {
                    fence = marker.Groups[1].Value;
                    continue;
                }

                if (TryParseMarkdownImage(line, out _, out var key))
                    yield return key;
            }
        }
    }
}
