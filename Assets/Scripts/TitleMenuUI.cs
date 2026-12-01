using UnityEngine;
using UnityEngine.UI;

namespace DiceNote
{
    public sealed class TitleMenuUI : MonoBehaviour
    {
        private const string VolumeKey = "DiceNote.MasterVolume";
        private const string FullscreenKey = "DiceNote.Fullscreen";

        [Header("메뉴 화면")]
        [SerializeField] private GameObject titlePanel;
        [SerializeField] private GameObject onlinePanel;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private Button onlineBack;
        [SerializeField] private Text notice;

        [Header("환경설정")]
        [SerializeField] private Slider masterVolume;
        [SerializeField] private Text volumeValue;
        [SerializeField] private Text displayMode;

        private bool fullscreen;

        private void Awake()
        {
            float volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
            masterVolume.SetValueWithoutNotify(volume);
            ApplyVolume(volume);

            fullscreen = PlayerPrefs.GetInt(FullscreenKey, Screen.fullScreen ? 1 : 0) == 1;
            if (PlayerPrefs.HasKey(FullscreenKey))
                ApplyDisplayMode();
            UpdateDisplayLabel();

            ShowTitle();
        }

        private void Update()
        {
            RoomSession session = RoomSession.Instance;
            onlineBack.interactable = session?.Busy != true;
            if (titlePanel.activeSelf)
                notice.text = session?.Status ?? "";
            if ((onlinePanel.activeSelf || settingsPanel.activeSelf) && Input.GetKeyDown(KeyCode.Escape))
                ShowTitle();
        }

        public void ShowTitle()
        {
            if (RoomSession.Instance?.Busy == true)
                return;
            SwitchPanel(titlePanel);
        }

        public void ShowOnline() => SwitchPanel(onlinePanel);

        public void ShowSettings() => SwitchPanel(settingsPanel);

        public void SetMasterVolume(float volume)
        {
            ApplyVolume(volume);
            PlayerPrefs.SetFloat(VolumeKey, volume);
        }

        public void ToggleDisplayMode()
        {
            fullscreen = !fullscreen;
            ApplyDisplayMode();
            UpdateDisplayLabel();
            PlayerPrefs.SetInt(FullscreenKey, fullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void SwitchPanel(GameObject panel)
        {
            bool leavingSettings = settingsPanel.activeSelf && panel != settingsPanel;
            titlePanel.SetActive(panel == titlePanel);
            onlinePanel.SetActive(panel == onlinePanel);
            settingsPanel.SetActive(panel == settingsPanel);
            if (leavingSettings)
                PlayerPrefs.Save();
        }

        private void ApplyVolume(float volume)
        {
            AudioListener.volume = volume;
            volumeValue.text = Mathf.RoundToInt(volume * 100f) + "%";
        }

        private void ApplyDisplayMode()
        {
            if (!Application.isEditor)
                Screen.fullScreenMode = fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }

        private void UpdateDisplayLabel() => displayMode.text = fullscreen ? "전체 화면" : "창 모드";
    }
}
