using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class StoneListItem : MonoBehaviour
{
    [Header("UI (Optional)")]
    [SerializeField] private TMP_Text txtTitle;
    [SerializeField] private Button btnSelect;
    [SerializeField] private Image imgThumbnail;
    [SerializeField] private Sprite fallbackSprite;

    [Header("Used Visual State")]
    [SerializeField, Range(0.2f, 1f)] private float usedAlpha = 0.45f;

    private StoneInfo _stone;
    private InteractionPlacementController _controller;
    private CanvasGroup _canvasGroup;

    private void Reset()
    {
        if (txtTitle == null) txtTitle = GetComponentInChildren<TMP_Text>(true);
        if (btnSelect == null) btnSelect = GetComponent<Button>();
        if (imgThumbnail == null) imgThumbnail = GetComponent<Image>();
    }

    public void Bind(StoneInfo stone, InteractionPlacementController controller, bool isUsed)
    {
        _stone = stone;
        _controller = controller;

        if (txtTitle != null && stone != null)
            txtTitle.text = $"{stone.Id} {stone.Name}";

        if (imgThumbnail != null)
        {
            if (fallbackSprite == null)
                fallbackSprite = imgThumbnail.sprite;

            Sprite sp = null;
            if (_controller != null && _stone != null)
                sp = _controller.GetStoneThumbnailSprite(_stone);

            imgThumbnail.sprite = sp != null ? sp : fallbackSprite;
            imgThumbnail.preserveAspect = true;
            imgThumbnail.enabled = imgThumbnail.sprite != null;
        }

        ApplyUsedVisual(isUsed);

        if (btnSelect != null)
        {
            btnSelect.onClick.RemoveAllListeners();
            btnSelect.onClick.AddListener(OnClick);
            btnSelect.interactable = true;
        }
    }

    public void Bind(StoneInfo stone, InteractionPlacementController controller)
    {
        Bind(stone, controller, false);
    }

    private void ApplyUsedVisual(bool isUsed)
    {
        if (_canvasGroup == null)
        {
            _canvasGroup = GetComponent<CanvasGroup>();
            if (_canvasGroup == null) _canvasGroup = gameObject.AddComponent<CanvasGroup>();
        }

        _canvasGroup.alpha = isUsed ? usedAlpha : 1f;
        _canvasGroup.interactable = true;
        _canvasGroup.blocksRaycasts = true;
    }

    private void OnClick()
    {
        if (_controller != null && _stone != null)
            _controller.SelectStone(_stone);
    }
}
