using UnityEngine;
using UnityEngine.UI;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceStatusOverlay : MonoBehaviour
    {
        public BehaviorGuidanceSystem guidanceSystem;
        public BehaviorGuidanceRuleEngine ruleEngine;
        public BehaviorGuidanceTaskFlow taskFlow;
        public GameObject statusPanel;
        public Image statusDot;
        public Text statusText;
        public bool showToggleHint = true;

        private string lastState = "";
        private string lastText = "";

        private void Awake()
        {
            ResolveReferences();
            ApplyRuntimeStyle();
            RefreshStatus(true);
        }

        private void Update()
        {
            ResolveReferences();
            RefreshStatus(false);
        }

        private void OnValidate()
        {
            ApplyRuntimeStyle();
        }

        private void ResolveReferences()
        {
            if (guidanceSystem == null)
            {
                guidanceSystem = GetComponent<BehaviorGuidanceSystem>();
            }

            if (ruleEngine == null)
            {
                ruleEngine = GetComponent<BehaviorGuidanceRuleEngine>();
            }

            if (taskFlow == null)
            {
                taskFlow = GetComponent<BehaviorGuidanceTaskFlow>();
            }

            if (statusPanel == null || statusDot == null || statusText == null)
            {
                EnsureStatusUi();
            }
        }

        private void RefreshStatus(bool force)
        {
            var state = "Preparing";
            var color = new Color(0.95f, 0.72f, 0.25f, 1f);
            var hint = "";

            if (guidanceSystem != null && guidanceSystem.IsGuidanceStandby)
            {
                state = "Standby";
                color = new Color(0.55f, 0.60f, 0.66f, 1f);
                hint = "Press " + guidanceSystem.standbyToggleKey + " to resume";
            }
            else if (guidanceSystem != null && guidanceSystem.IsPolicyGenerationInFlight)
            {
                state = "Preparing";
                color = new Color(0.95f, 0.72f, 0.25f, 1f);
                hint = "Building policy";
            }
            else if (taskFlow != null && taskFlow.experimentCompleted)
            {
                state = "Complete";
                color = new Color(0.38f, 0.66f, 1f, 1f);
                hint = "";
            }
            else if (ruleEngine != null && ruleEngine.monitoringPaused)
            {
                state = "Not Ready";
                color = new Color(0.95f, 0.32f, 0.28f, 1f);
                hint = "Waiting for guidance policy";
            }
            else
            {
                state = "Active";
                color = new Color(0.23f, 0.78f, 0.43f, 1f);
                hint = guidanceSystem == null ? "" : "Press " + guidanceSystem.standbyToggleKey + " for standby";
            }

            var text = "Guidance " + state;
            if (showToggleHint && !string.IsNullOrEmpty(hint))
            {
                text += "  |  " + hint;
            }

            if (!force && state == lastState && text == lastText)
            {
                return;
            }

            lastState = state;
            lastText = text;

            if (statusPanel != null)
            {
                statusPanel.SetActive(true);
            }

            if (statusDot != null)
            {
                statusDot.color = color;
            }

            if (statusText != null)
            {
                statusText.text = text;
            }
        }

        private void ApplyRuntimeStyle()
        {
            if (statusPanel != null)
            {
                var panelRect = statusPanel.GetComponent<RectTransform>();
                if (panelRect != null)
                {
                    panelRect.anchorMin = new Vector2(0.66f, 0.935f);
                    panelRect.anchorMax = new Vector2(0.985f, 0.985f);
                    panelRect.offsetMin = Vector2.zero;
                    panelRect.offsetMax = Vector2.zero;
                }

                var image = statusPanel.GetComponent<Image>();
                if (image != null)
                {
                    image.color = new Color(0.035f, 0.04f, 0.05f, 0.82f);
                }
            }

            if (statusText != null)
            {
                if (statusText.font == null)
                {
                    statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                }

                statusText.fontSize = 14;
                statusText.resizeTextForBestFit = true;
                statusText.resizeTextMinSize = 10;
                statusText.resizeTextMaxSize = 14;
                statusText.alignment = TextAnchor.MiddleLeft;
                statusText.color = Color.white;
                statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
                statusText.verticalOverflow = VerticalWrapMode.Truncate;
                statusText.raycastTarget = false;
            }

            if (statusDot != null)
            {
                statusDot.raycastTarget = false;
            }
        }

        private void EnsureStatusUi()
        {
            var canvas = GameObject.Find("GuidanceFeedbackCanvas");
            if (canvas == null)
            {
                canvas = new GameObject("GuidanceFeedbackCanvas");
                var canvasComponent = canvas.AddComponent<Canvas>();
                canvasComponent.renderMode = RenderMode.ScreenSpaceOverlay;
                canvasComponent.sortingOrder = 100;
                canvas.AddComponent<CanvasScaler>();
                canvas.AddComponent<GraphicRaycaster>();
            }

            if (statusPanel == null)
            {
                statusPanel = GameObject.Find("GuidanceStatusPanel");
                if (statusPanel == null)
                {
                    statusPanel = new GameObject("GuidanceStatusPanel");
                    statusPanel.transform.SetParent(canvas.transform, false);
                }
            }

            var panelImage = GetOrAdd<Image>(statusPanel);
            panelImage.raycastTarget = false;

            if (statusDot == null)
            {
                var dotObject = GameObject.Find("GuidanceStatusDot");
                if (dotObject == null)
                {
                    dotObject = new GameObject("GuidanceStatusDot");
                    dotObject.transform.SetParent(statusPanel.transform, false);
                }

                statusDot = GetOrAdd<Image>(dotObject);
            }

            var dotRect = statusDot.GetComponent<RectTransform>();
            if (dotRect != null)
            {
                dotRect.anchorMin = new Vector2(0.045f, 0.34f);
                dotRect.anchorMax = new Vector2(0.095f, 0.66f);
                dotRect.offsetMin = Vector2.zero;
                dotRect.offsetMax = Vector2.zero;
            }

            if (statusText == null)
            {
                var textObject = GameObject.Find("GuidanceStatusText");
                if (textObject == null)
                {
                    textObject = new GameObject("GuidanceStatusText");
                    textObject.transform.SetParent(statusPanel.transform, false);
                }

                statusText = GetOrAdd<Text>(textObject);
            }

            var textRect = statusText.GetComponent<RectTransform>();
            if (textRect != null)
            {
                textRect.anchorMin = new Vector2(0.13f, 0.12f);
                textRect.anchorMax = new Vector2(0.96f, 0.88f);
                textRect.offsetMin = Vector2.zero;
                textRect.offsetMax = Vector2.zero;
            }

            ApplyRuntimeStyle();
        }

        private T GetOrAdd<T>(GameObject target) where T : Component
        {
            var component = target.GetComponent<T>();
            return component != null ? component : target.AddComponent<T>();
        }
    }
}
