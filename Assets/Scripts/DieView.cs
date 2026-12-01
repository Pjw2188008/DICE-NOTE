using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class DieView : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private Text face;
        [SerializeField] private Image faceImage;
        [SerializeField, Tooltip("1부터 6까지의 주사위 눈 이미지. 비어 있는 항목에는 숫자를 표시합니다.")]
        private Sprite[] faces = new Sprite[6];
        [SerializeField] private GameObject selectedOutline;
        [SerializeField] private GameObject spentMark;

        internal void Show(int value, bool spent, bool selected, bool canClick)
        {
            Sprite sprite = value > 0 && value <= faces.Length ? faces[value - 1] : null;
            faceImage.sprite = sprite;
            faceImage.enabled = sprite != null;
            face.enabled = sprite == null;
            face.text = value > 0 ? value.ToString() : "–";
            button.interactable = canClick && !spent;
            selectedOutline.SetActive(selected);
            spentMark.SetActive(spent);
        }
    }
}
