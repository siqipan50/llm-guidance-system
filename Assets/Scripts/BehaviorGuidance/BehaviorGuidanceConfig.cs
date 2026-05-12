using System;

namespace BehaviorGuidance
{
    [Serializable]
    public class BehaviorGuidanceConfig
    {
        public string experimentId = "static_magnetic_field";
        public string defaultStepId = "S1";
        public bool useLLM = false;
        public string openAIApiKey = "";
        public string apiKeyEnvironmentVariable = "OPENAI_API_KEY";
        public string model = "gpt-4.1-mini";
        public string feedbackLanguage = "English";
        public int maxOutputTokens = 120;
        public int maxFeedbackCharacters = 160;
        public float hesitationThresholdSeconds = 30f;
        public float hesitationActivityGraceSeconds = 8f;
        public float repeatedActionWindowSeconds = 12f;
        public int repeatedActionCount = 3;
        public int invalidActionCount = 1;
        public bool enableHotkeys = true;
        public RuleConfig[] rules;
    }

    [Serializable]
    public class RuleConfig
    {
        public string ruleId;
        public string stepId;
        public bool enabled = true;
        public float thresholdSeconds = 20f;
        public int maxCount = 3;
        public string feedbackType = "procedural_hint";
        public string message;
    }
}
