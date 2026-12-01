using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class AugmentSlotView : MonoBehaviour
    {
        [SerializeField] private Image backdrop;
        [SerializeField] private Image icon;
        [SerializeField] private Text title, status, description;
        [SerializeField] private Color normalColor = new Color32(248, 243, 228, 255);
        [SerializeField] private Color activeColor = new Color32(188, 214, 177, 255);
        [SerializeField] private Color unavailableColor = new Color32(226, 224, 215, 255);

        internal void Show(AugmentData data, Sprite image, string state, bool active, bool available)
        {
            gameObject.SetActive(data != null);
            if (data == null)
                return;
            title.text = data.Name;
            status.text = state;
            icon.sprite = image;
            icon.enabled = image != null;
            backdrop.color = active ? activeColor : available ? normalColor : unavailableColor;
            if (description != null)
                description.text = data.Explain();
        }
    }
}
