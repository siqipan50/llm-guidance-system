using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceFeedbackManager : MonoBehaviour
    {
        public GameObject feedbackPanel;
        public Text feedbackText;
        public float visibleSeconds = 10f;

        private Coroutine hideRoutine;

        private void Awake()
        {
            ApplyRuntimeStyle();
        }

        private void OnValidate()
        {
            ApplyRuntimeStyle();
        }

        public void ShowFeedback(string message)
        {
            ApplyRuntimeStyle();

            if (feedbackPanel != null)
            {
                feedbackPanel.SetActive(true);
            }

            if (feedbackText != null)
            {
                feedbackText.text = string.IsNullOrEmpty(message) ? "Check the current step and try again." : message;
            }

            Debug.Log("[BehaviorGuidance] Feedback: " + message);

            if (hideRoutine != null)
            {
                StopCoroutine(hideRoutine);
            }

            hideRoutine = StartCoroutine(HideLater());
        }

        private IEnumerator HideLater()
        {
            yield return new WaitForSeconds(visibleSeconds);

            if (feedbackPanel != null)
            {
                feedbackPanel.SetActive(false);
            }
        }

        private void ApplyRuntimeStyle()
        {
            if (visibleSeconds < 10f)
            {
                visibleSeconds = 10f;
            }

            if (feedbackPanel != null)
            {
                var panelRect = feedbackPanel.GetComponent<RectTransform>();
                if (panelRect != null)
                {
                    panelRect.anchorMin = new Vector2(0.16f, 0.72f);
                    panelRect.anchorMax = new Vector2(0.84f, 0.92f);
                    panelRect.offsetMin = Vector2.zero;
                    panelRect.offsetMax = Vector2.zero;
                }

                var image = feedbackPanel.GetComponent<Image>();
                if (image != null)
                {
                    image.color = new Color(0.04f, 0.05f, 0.06f, 0.88f);
                }
            }

            if (feedbackText != null)
            {
                if (feedbackText.font == null)
                {
                    feedbackText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                }

                feedbackText.fontSize = 20;
                feedbackText.resizeTextForBestFit = true;
                feedbackText.resizeTextMinSize = 14;
                feedbackText.resizeTextMaxSize = 20;
                feedbackText.alignment = TextAnchor.MiddleLeft;
                feedbackText.color = Color.white;
                feedbackText.horizontalOverflow = HorizontalWrapMode.Wrap;
                feedbackText.verticalOverflow = VerticalWrapMode.Truncate;
                feedbackText.raycastTarget = false;

                var textRect = feedbackText.GetComponent<RectTransform>();
                if (textRect != null)
                {
                    textRect.anchorMin = new Vector2(0.04f, 0.12f);
                    textRect.anchorMax = new Vector2(0.96f, 0.88f);
                    textRect.offsetMin = Vector2.zero;
                    textRect.offsetMax = Vector2.zero;
                }
            }
        }
    }
}
