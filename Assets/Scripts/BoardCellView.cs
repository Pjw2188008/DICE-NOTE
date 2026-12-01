using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class BoardCellView : MonoBehaviour, IPointerDownHandler, IPointerEnterHandler
    {
        [SerializeField] private Image surface;
        [SerializeField] private Text mark;
        [SerializeField] private Image protectionIcon;
        [SerializeField] private Text targetMark;
        [Header("영역 상태별 색상")]
        [SerializeField] private Color emptyColor = new Color32(250, 247, 235, 255);
        [SerializeField] private Color allyColor = new Color32(69, 126, 183, 255);
        [SerializeField] private Color opponentColor = new Color32(181, 82, 79, 255);
        [SerializeField] private Color availableColor = new Color32(192, 218, 155, 255);
        [SerializeField] private Color previewColor = new Color32(148, 191, 225, 255);
        [SerializeField] private Color opponentPreviewColor = new Color32(226, 158, 152, 255);
        [SerializeField] private Color attackColor = new Color32(246, 177, 92, 255);
        [SerializeField] private Color attackPreviewColor = new Color32(225, 107, 44, 255);
        [SerializeField] private Color specialColor = new Color32(193, 173, 230, 255);
        [SerializeField] private Color specialPreviewColor = new Color32(152, 114, 209, 255);

        private GameUI game;
        private int index;

        internal void Bind(GameUI owner, int cell)
        {
            game = owner;
            index = cell;
        }

        internal void Show(int owner, int colorPlayer, bool available, bool preview, int actingPlayer,
            bool protectedCell, bool hostile, bool special)
        {
            if (hostile && (available || preview))
                surface.color = preview ? attackPreviewColor : attackColor;
            else if (special)
                surface.color = preview ? specialPreviewColor : specialColor;
            else
                surface.color = preview ? (actingPlayer == colorPlayer ? previewColor : opponentPreviewColor)
                    : owner == 0 ? (available ? availableColor : emptyColor)
                    : owner == colorPlayer + 1 ? allyColor : opponentColor;
            mark.text = preview ? "+" : owner == 0 ? "" : owner == 1 ? "A" : "B";
            if (protectionIcon != null)
                protectionIcon.enabled = protectedCell;
            if (targetMark != null)
                targetMark.text = hostile && (available || preview) ? "!" : special ? "*" : "";
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                game?.BeginCell(index);
        }

        public void OnPointerEnter(PointerEventData eventData) => game?.DragCell(index);
    }
}
