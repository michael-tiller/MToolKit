using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MToolKit.Knowledge.Unity.Presentation
{
  internal static class KnowledgeBrowserControls
  {
    public static T Create<T>(Transform parent, string name) where T : Component
    {
      var child = new GameObject(name, typeof(RectTransform));
      child.transform.SetParent(parent, false);
      var component = child.GetComponent<T>() ?? child.AddComponent<T>();
      if (component is TextMeshProUGUI label)
      {
        SetWrapping(label, true);
        label.overflowMode = TextOverflowModes.Overflow;
      }
      return component;
    }

    public static void Stretch(RectTransform rectangle)
    {
      rectangle.anchorMin = Vector2.zero;
      rectangle.anchorMax = Vector2.one;
      rectangle.offsetMin = Vector2.zero;
      rectangle.offsetMax = Vector2.zero;
    }

    public static RectTransform Column(Transform parent, string name, int padding, float spacing)
    {
      var layout = Create<VerticalLayoutGroup>(parent, name);
      layout.padding = new RectOffset(padding, padding, padding, padding);
      layout.spacing = spacing;
      layout.childControlWidth = true;
      layout.childControlHeight = true;
      layout.childForceExpandWidth = true;
      layout.childForceExpandHeight = false;
      return (RectTransform)layout.transform;
    }

    public static RectTransform Row(Transform parent, string name)
    {
      var layout = Create<HorizontalLayoutGroup>(parent, name);
      layout.spacing = 6;
      layout.childControlWidth = true;
      layout.childControlHeight = true;
      layout.childForceExpandWidth = true;
      layout.childForceExpandHeight = false;
      layout.gameObject.AddComponent<LayoutElement>().flexibleHeight = 0;
      return (RectTransform)layout.transform;
    }

    public static Button Button(Transform parent, string name, Action onClick)
    {
      var graphic = Create<Image>(parent, name);
      var button = graphic.gameObject.AddComponent<Button>();
      button.targetGraphic = graphic;
      button.onClick.AddListener(() => onClick());
      var layout = graphic.gameObject.AddComponent<VerticalLayoutGroup>();
      layout.childControlWidth = true;
      layout.childControlHeight = true;
      layout.childForceExpandWidth = true;
      layout.childForceExpandHeight = true;
      var size = graphic.gameObject.AddComponent<LayoutElement>();
      size.minWidth = 44;
      size.preferredWidth = 92;
      size.flexibleWidth = 1;
      var label = Create<TextMeshProUGUI>(graphic.transform, "Label");
      label.alignment = TextAlignmentOptions.MidlineLeft;
      return button;
    }

    public static TMP_InputField SearchField(Transform parent, Action<string> onChange)
    {
      var background = Create<Image>(parent, "Search");
      background.gameObject.SetActive(false);
      background.color = new Color32(31, 44, 60, 255);
      background.gameObject.AddComponent<LayoutElement>();
      var viewport = Create<RectMask2D>(background.transform, "Text viewport");
      Stretch(viewport.rectTransform);
      viewport.rectTransform.offsetMin = new Vector2(8, 0);
      viewport.rectTransform.offsetMax = new Vector2(-8, 0);

      var placeholder = Create<TextMeshProUGUI>(viewport.transform, "Placeholder");
      var text = Create<TextMeshProUGUI>(viewport.transform, "Search text");
      foreach (var label in new[] { placeholder, text })
      {
        Stretch(label.rectTransform);
        label.richText = false;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        SetWrapping(label, false);
      }

      var field = background.gameObject.AddComponent<TMP_InputField>();
      field.targetGraphic = background;
      field.textViewport = viewport.rectTransform;
      field.textComponent = text;
      field.placeholder = placeholder;
      field.lineType = TMP_InputField.LineType.SingleLine;
      field.contentType = TMP_InputField.ContentType.Standard;
      field.richText = false;
      field.onValueChanged.AddListener(value => onChange(value));
      background.gameObject.SetActive(true);
      return field;
    }

    private static void SetWrapping(TMP_Text label, bool wrap)
    {
#if UNITY_6000_0_OR_NEWER
      label.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
#else
      label.enableWordWrapping = wrap;
#endif
    }
  }

  internal sealed class KnowledgeBrowserFocus : MonoBehaviour, ISelectHandler, ICancelHandler
  {
    public Action Back { private get; set; }
    public Action Selected { private get; set; }

    public void OnSelect(BaseEventData eventData) => Selected?.Invoke();

    public void OnCancel(BaseEventData eventData)
    {
      eventData.Use();
      if (TryGetComponent<TMP_InputField>(out var field) && field.isFocused)
      {
        field.DeactivateInputField();
        return;
      }
      Back?.Invoke();
    }
  }
}
