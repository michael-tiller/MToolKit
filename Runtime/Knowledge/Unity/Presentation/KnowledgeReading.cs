using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace MToolKit.Knowledge.Unity.Presentation
{
  public enum KnowledgeReadingMode
  {
    Continuous,
    Paginated,
    InformationPopup,
    InformationSequence
  }

  /// <summary>Opens another presentation of an existing entry in the Knowledge navigation view.</summary>
  public interface IKnowledgeReaderService
  {
    /// <summary>Open an entry or section. The caller decides when discovery and presentation should occur.</summary>
    UniTask OpenReaderAsync(KnowledgeId id, KnowledgeReadingMode mode, string sectionId = null,
      CancellationToken cancellationToken = default);
  }

  internal static class KnowledgeReading
  {
    public static bool IsPaginated(KnowledgeReadingMode mode) =>
      mode == KnowledgeReadingMode.Paginated || mode == KnowledgeReadingMode.InformationSequence;

    public static bool IsInformational(KnowledgeReadingMode mode) =>
      mode == KnowledgeReadingMode.InformationPopup || mode == KnowledgeReadingMode.InformationSequence;

    public static int ResolvePage(IReadOnlyList<KnowledgeSection> sections, int page, string sectionId)
    {
      if (sectionId != null)
        for (int index = 0; index < sections.Count; index++)
          if (StringComparer.Ordinal.Equals(sections[index].Id, sectionId))
            return index;

      return Math.Max(0, Math.Min(page, sections.Count - 1));
    }
  }
}
