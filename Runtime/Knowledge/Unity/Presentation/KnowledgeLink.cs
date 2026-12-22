using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using VContainer;

namespace MToolKit.Knowledge.Unity.Presentation
{
  [RequireComponent(typeof(Button))]
  public sealed class KnowledgeLink : MonoBehaviour
  {
    [SerializeField] private string entryId = string.Empty;
    [SerializeField] private string sectionId = string.Empty;

    private IKnowledgeNavigationService navigator;
    private Button button;

    [Inject]
    public void Construct(IKnowledgeNavigationService navigationService) =>
      navigator = navigationService ?? throw new ArgumentNullException(nameof(navigationService));

    public void Bind(KnowledgeId entry, string section = null)
    {
      var target = new KnowledgeReference(entry, section);
      entryId = target.EntryId.Value;
      sectionId = target.SectionId;
    }

    public UniTask OpenAsync()
    {
      if (navigator == null)
        throw new InvalidOperationException("Inject KnowledgeLink from a scope with a knowledge navigation service.");
      return navigator.OpenEntryAsync(new KnowledgeId(entryId),
        string.IsNullOrEmpty(sectionId) ? null : sectionId, this.GetCancellationTokenOnDestroy());
    }

    private void OnEnable()
    {
      button = GetComponent<Button>();
      button.onClick.AddListener(OnClick);
    }

    private void OnDisable()
    {
      if (button != null) button.onClick.RemoveListener(OnClick);
    }

    private void OnClick() => OpenAsync().Forget(Debug.LogException);
  }
}
