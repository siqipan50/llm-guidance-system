using System.Collections;
using System.Collections.Generic;
using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceSystem : MonoBehaviour
    {
        public BehaviorGuidanceLogger logger;
        public BehaviorGuidanceTaskFlow taskFlow;
        public BehaviorGuidanceRuleEngine ruleEngine;
        public BehaviorGuidanceFeedbackManager feedbackManager;
        public BehaviorGuidanceLLMClient llmClient;
        public BehaviorGuidanceStatusOverlay statusOverlay;
        public float automaticFeedbackCooldownSeconds = 12f;
        public float onDemandFeedbackCooldownSeconds = 2f;
        public bool skipFeedbackWhileRequestInFlight = true;
        public int recentEventsInPrompt = 5;
        public bool generateTaskPolicyOnStart = true;
        public bool requireStartupPolicyForMonitoring = true;
        public bool requireLabManualForPolicyGeneration = false;
        public int maxSceneObjectsForPolicyGeneration = 80;
        public bool writeGeneratedPolicyJson = true;
        public string generatedPolicyFilePrefix = "behavior_guidance_policy_";
        public bool writePolicyGenerationContextJson = true;
        public string policyGenerationContextFilePrefix = "behavior_guidance_policy_context_";
        public bool throttleAutomaticLLMFeedback = true;
        public float llmMinimumAutomaticFeedbackCooldownSeconds = 25f;
        public float llmMinimumHesitationThresholdSeconds = 40f;
        public bool pauseMonitoringDuringPolicyGeneration = true;
        public float policyActivationGraceSeconds = 1.5f;
        public KeyCode standbyToggleKey = KeyCode.F8;
        public bool enableStandbyToggle = true;

        private bool feedbackRequestInFlight;
        private bool policyGenerationInFlight;
        private bool startupPolicyReady;
        private bool guidanceStandby;
        private float lastAutomaticFeedbackRequestTime = -999f;
        private float lastOnDemandFeedbackRequestTime = -999f;

        public bool IsPolicyGenerationInFlight => policyGenerationInFlight;
        public bool IsGuidanceStandby => guidanceStandby;

        private void Awake()
        {
            EnsureRuntimeComponents();
        }

        private void OnEnable()
        {
            if (ruleEngine != null)
            {
                ruleEngine.RuleTriggered += OnRuleTriggered;
            }
        }

        private void OnDisable()
        {
            if (ruleEngine != null)
            {
                ruleEngine.RuleTriggered -= OnRuleTriggered;
            }
        }

        private void Update()
        {
            HandleStandbyToggle();
        }

        private void Start()
        {
            SyncRuntimeConfiguration();
            Debug.Log("[BehaviorGuidance] Guidance system started. Debug hotkeys require Ctrl+Shift: P=progress, H=hesitation, R=repeated, I=invalid, S=wrong sequence, L=on-demand help test, T=session summary. " + standbyToggleKey + "=toggle standby.");
            Debug.Log("[BehaviorGuidance] LLM mode: " + DescribeLLMMode());

            if (generateTaskPolicyOnStart)
            {
                StartCoroutine(GenerateTaskPolicyAtStartup());
            }
        }

        private void OnRuleTriggered(GuidanceTrigger trigger)
        {
            if (!ShouldRequestFeedback(trigger))
            {
                return;
            }

            StartCoroutine(RequestFeedback(trigger));
        }

        private IEnumerator RequestFeedback(GuidanceTrigger trigger)
        {
            if (policyGenerationInFlight)
            {
                Debug.Log("[BehaviorGuidance] Feedback request skipped because startup policy generation is still running.");
                yield break;
            }

            feedbackRequestInFlight = true;
            var requestStepId = taskFlow == null ? trigger.stepId : taskFlow.CurrentStepId;
            var requestWasCompleted = taskFlow != null && taskFlow.experimentCompleted;
            var responseMessage = "";
            var feedbackSource = "fallback_no_llm_client";

            if (llmClient != null)
            {
                yield return llmClient.GenerateFeedback(trigger, BuildPromptContext(), message => responseMessage = message);
                feedbackSource = llmClient.lastFeedbackSource;
            }
            else
            {
                responseMessage = trigger.suggestedMessage;
            }

            if (IsFeedbackStillRelevant(trigger, requestStepId, requestWasCompleted))
            {
                logger?.LogFeedback(trigger, responseMessage, feedbackSource, true, "");
                ShowFeedback(responseMessage);
            }
            else
            {
                logger?.LogFeedback(trigger, responseMessage, feedbackSource, false, "task_state_changed_before_response");
                Debug.Log("[BehaviorGuidance] Feedback response discarded because the task state changed before it arrived.");
            }

            feedbackRequestInFlight = false;
        }

        private IEnumerator GenerateTaskPolicyAtStartup()
        {
            if (policyGenerationInFlight || llmClient == null || taskFlow == null)
            {
                if (requireStartupPolicyForMonitoring)
                {
                    BlockMonitoringUntilStartupPolicy("Startup policy generation could not start because a required component is missing.");
                }

                yield break;
            }

            if (requireLabManualForPolicyGeneration && !llmClient.HasLabManualContext())
            {
                Debug.LogWarning("[BehaviorGuidance] Startup policy generation skipped because lab manual context is required but unavailable.");
                if (requireStartupPolicyForMonitoring)
                {
                    BlockMonitoringUntilStartupPolicy("Startup policy generation requires lab manual context, but no lab manual is available.");
                }

                yield break;
            }

            policyGenerationInFlight = true;
            if (pauseMonitoringDuringPolicyGeneration && ruleEngine != null)
            {
                ruleEngine.PauseMonitoring("startup policy generation");
                Debug.Log("[BehaviorGuidance] Runtime task monitoring paused until startup policy generation finishes.");
            }

            Debug.Log("[BehaviorGuidance] Generating startup task policy from scene metadata and lab manual context.");

            var generatedJson = "";
            var sceneMetadata = BuildSceneMetadataForPolicyGeneration();
            var fallbackJson = taskFlow.ExportConfigJson();

            WritePolicyGenerationContextJson(sceneMetadata, fallbackJson);
            yield return llmClient.GenerateTaskFlowPolicy(sceneMetadata, fallbackJson, json => generatedJson = json);

            if (!string.IsNullOrWhiteSpace(generatedJson)
                && taskFlow.ApplyConfigJson(generatedJson, "LLM-generated startup policy"))
            {
                startupPolicyReady = true;
                WriteGeneratedPolicyJson(generatedJson);
                Debug.Log("[BehaviorGuidance] Startup task policy is now active.");
            }
            else
            {
                if (requireStartupPolicyForMonitoring)
                {
                    Debug.LogWarning("[BehaviorGuidance] Startup task policy generation did not produce a usable config. Runtime monitoring will remain paused because generated policy is required.");
                    policyGenerationInFlight = false;
                    BlockMonitoringUntilStartupPolicy("Startup LLM policy was not generated. Check Use LLM, API key, lab manual, and policy JSON repair logs.");
                    yield break;
                }

                Debug.LogWarning("[BehaviorGuidance] Startup task policy generation did not produce a usable config. Keeping current fallback task flow.");
            }

            policyGenerationInFlight = false;
            if (pauseMonitoringDuringPolicyGeneration && ruleEngine != null)
            {
                if (guidanceStandby)
                {
                    ruleEngine.PauseMonitoring("user standby");
                    Debug.Log("[BehaviorGuidance] Runtime task monitoring remains on standby after startup policy generation.");
                }
                else
                {
                    ruleEngine.ResumeMonitoring(policyActivationGraceSeconds);
                    Debug.Log("[BehaviorGuidance] Runtime task monitoring resumed after startup policy generation. Grace seconds: " + policyActivationGraceSeconds.ToString("0.0"));
                }
            }
        }

        private void BlockMonitoringUntilStartupPolicy(string reason)
        {
            if (ruleEngine != null)
            {
                ruleEngine.PauseMonitoring(reason);
            }

            Debug.LogWarning("[BehaviorGuidance] Runtime task monitoring paused: " + reason);
            ShowFeedback("Startup guidance policy is not active yet. Enable LLM policy generation or disable the generated-policy requirement for baseline debugging.");
        }

        private void HandleStandbyToggle()
        {
            if (!enableStandbyToggle || Input.GetKeyDown(standbyToggleKey) == false)
            {
                return;
            }

            guidanceStandby = !guidanceStandby;

            if (guidanceStandby)
            {
                if (ruleEngine != null)
                {
                    ruleEngine.PauseMonitoring("user standby");
                }

                Debug.Log("[BehaviorGuidance] Guidance standby enabled by user.");
                ShowFeedback("Guidance is on standby. Press " + standbyToggleKey + " to resume.");
                return;
            }

            if (CanResumeMonitoringAfterStandby())
            {
                if (ruleEngine != null)
                {
                    ruleEngine.ResumeMonitoring(policyActivationGraceSeconds);
                }

                Debug.Log("[BehaviorGuidance] Guidance standby disabled by user.");
                ShowFeedback("Guidance is active. Press " + standbyToggleKey + " for standby.");
            }
            else
            {
                if (ruleEngine != null)
                {
                    ruleEngine.PauseMonitoring("startup policy not active");
                }

                Debug.LogWarning("[BehaviorGuidance] Guidance standby disabled, but runtime monitoring cannot resume before startup policy is active.");
                ShowFeedback("Guidance is not ready yet. Wait for the startup policy to finish.");
            }
        }

        private bool CanResumeMonitoringAfterStandby()
        {
            if (policyGenerationInFlight)
            {
                return false;
            }

            return !requireStartupPolicyForMonitoring || startupPolicyReady || !generateTaskPolicyOnStart;
        }

        private void WriteGeneratedPolicyJson(string json)
        {
            if (!writeGeneratedPolicyJson || string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            try
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var fileName = (string.IsNullOrEmpty(generatedPolicyFilePrefix) ? "behavior_guidance_policy_" : generatedPolicyFilePrefix)
                    + timestamp + ".json";
                var path = Path.Combine(Application.persistentDataPath, fileName);
                File.WriteAllText(path, json, Encoding.UTF8);
                Debug.Log("[BehaviorGuidance] Generated task policy saved to " + path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to save generated task policy JSON: " + ex.Message);
            }
        }

        private void WritePolicyGenerationContextJson(string sceneMetadata, string fallbackJson)
        {
            if (!writePolicyGenerationContextJson)
            {
                return;
            }

            try
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var fileName = (string.IsNullOrEmpty(policyGenerationContextFilePrefix)
                    ? "behavior_guidance_policy_context_"
                    : policyGenerationContextFilePrefix) + timestamp + ".json";
                var path = Path.Combine(Application.persistentDataPath, fileName);
                var builder = new StringBuilder();

                builder.Append("{\"timestamp\":\"");
                builder.Append(EscapeMetadata(DateTime.Now.ToString("o")));
                builder.Append("\",\"sceneName\":\"");
                builder.Append(EscapeMetadata(SceneManager.GetActiveScene().name));
                builder.Append("\",\"labManualSource\":\"");
                builder.Append(EscapeMetadata(llmClient == null ? "" : llmClient.LabManualSourceDescription()));
                builder.Append("\",\"apiKeySource\":\"");
                builder.Append(EscapeMetadata(llmClient == null ? "" : llmClient.ApiKeySourceDescription()));
                builder.Append("\",\"sceneObjectSemantics\":\"");
                builder.Append(EscapeMetadata(llmClient == null ? "" : llmClient.sceneObjectSemantics));
                builder.Append("\",\"sceneMetadata\":");
                builder.Append(string.IsNullOrWhiteSpace(sceneMetadata) ? "{}" : sceneMetadata);
                builder.Append(",\"fallbackTaskFlow\":");
                builder.Append(string.IsNullOrWhiteSpace(fallbackJson) ? "{}" : fallbackJson);
                builder.Append("}");

                File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
                Debug.Log("[BehaviorGuidance] Startup policy generation context saved to " + path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to save startup policy context JSON: " + ex.Message);
            }
        }

        private bool ShouldRequestFeedback(GuidanceTrigger trigger)
        {
            if (feedbackRequestInFlight && skipFeedbackWhileRequestInFlight)
            {
                Debug.Log("[BehaviorGuidance] Feedback request skipped because another guidance response is still being generated.");
                return false;
            }

            var now = Time.realtimeSinceStartup;
            if (IsOnDemand(trigger))
            {
                if (now - lastOnDemandFeedbackRequestTime < onDemandFeedbackCooldownSeconds)
                {
                    Debug.Log("[BehaviorGuidance] On-demand feedback request skipped by cooldown.");
                    return false;
                }

                lastOnDemandFeedbackRequestTime = now;
                return true;
            }

            if (now - lastAutomaticFeedbackRequestTime < automaticFeedbackCooldownSeconds)
            {
                Debug.Log("[BehaviorGuidance] Automatic feedback request skipped by cooldown.");
                return false;
            }

            lastAutomaticFeedbackRequestTime = now;
            return true;
        }

        private bool IsOnDemand(GuidanceTrigger trigger)
        {
            return trigger != null
                && (trigger.indicator == "learner_help_request" || trigger.feedbackType == "on_demand_hint");
        }

        private bool IsFeedbackStillRelevant(GuidanceTrigger trigger, string requestStepId, bool requestWasCompleted)
        {
            if (taskFlow == null)
            {
                return true;
            }

            if (requestWasCompleted)
            {
                return taskFlow.experimentCompleted;
            }

            if (taskFlow.experimentCompleted)
            {
                return false;
            }

            if (IsOnDemand(trigger))
            {
                return true;
            }

            return taskFlow.CurrentStepId == requestStepId;
        }

        private void ShowFeedback(string message)
        {
            if (feedbackManager != null)
            {
                feedbackManager.ShowFeedback(message);
            }
        }

        private void SyncRuntimeConfiguration()
        {
            EnsureRuntimeComponents();

            if (ruleEngine == null || llmClient == null)
            {
                return;
            }

            ruleEngine.config.useLLM = llmClient.useLLM;
            ruleEngine.config.openAIApiKey = llmClient.openAIApiKey;
            ruleEngine.config.apiKeyEnvironmentVariable = llmClient.apiKeyEnvironmentVariable;
            ruleEngine.config.model = llmClient.model;
            ruleEngine.config.feedbackLanguage = llmClient.feedbackLanguage;
            ruleEngine.config.maxOutputTokens = llmClient.maxOutputTokens;
            ruleEngine.config.maxFeedbackCharacters = llmClient.maxFeedbackCharacters;

            if (llmClient.useLLM && throttleAutomaticLLMFeedback)
            {
                automaticFeedbackCooldownSeconds = Mathf.Max(
                    automaticFeedbackCooldownSeconds,
                    llmMinimumAutomaticFeedbackCooldownSeconds);
                ruleEngine.config.hesitationThresholdSeconds = Mathf.Max(
                    ruleEngine.config.hesitationThresholdSeconds,
                    llmMinimumHesitationThresholdSeconds);
            }
        }

        private void EnsureRuntimeComponents()
        {
            logger = EnsureComponent(logger);
            taskFlow = EnsureComponent(taskFlow);
            ruleEngine = EnsureComponent(ruleEngine);
            feedbackManager = EnsureComponent(feedbackManager);
            llmClient = EnsureComponent(llmClient);
            statusOverlay = EnsureComponent(statusOverlay);

            if (taskFlow != null)
            {
                taskFlow.logger = logger;
                taskFlow.autoSelectConfigByScene = true;
                taskFlow.loadConfigOnStart = true;
            }

            if (ruleEngine != null)
            {
                ruleEngine.logger = logger;
                ruleEngine.taskFlow = taskFlow;
            }

            if (statusOverlay != null)
            {
                statusOverlay.guidanceSystem = this;
                statusOverlay.ruleEngine = ruleEngine;
                statusOverlay.taskFlow = taskFlow;
            }
        }

        private T EnsureComponent<T>(T current) where T : Component
        {
            if (current != null)
            {
                return current;
            }

            var component = GetComponent<T>();
            return component != null ? component : gameObject.AddComponent<T>();
        }

        private string BuildPromptContext()
        {
            if (taskFlow == null)
            {
                return "";
            }

            return "Current task goal: " + taskFlow.CurrentStepGoal
                + ". Required object hint: " + taskFlow.CurrentStepExpectedObject
                + ". Required action hint: " + (string.IsNullOrEmpty(taskFlow.CurrentStepExpectedAction) ? "any interaction" : taskFlow.CurrentStepExpectedAction)
                + BuildCurrentObjectSemanticContext()
                + ". Task flow status: " + (taskFlow.experimentCompleted ? "completed" : "in progress") + "."
                + " Task policy source: " + taskFlow.activePolicySource + "."
                + BuildRecentEventContext();
        }

        private string BuildSceneMetadataForPolicyGeneration()
        {
            var scene = SceneManager.GetActiveScene();
            var builder = new StringBuilder();
            var addedObjects = 0;
            var roots = scene.GetRootGameObjects();

            builder.Append("{\"sceneName\":\"");
            builder.Append(EscapeMetadata(scene.name));
            builder.Append("\",\"objects\":[");

            foreach (var root in roots)
            {
                AppendObjectMetadata(root.transform, builder, ref addedObjects);
                if (addedObjects >= maxSceneObjectsForPolicyGeneration)
                {
                    break;
                }
            }

            builder.Append("],\"allowedActionTypes\":[\"mouse_down\",\"trigger_enter\",\"transform_moved\"],\"eventSchema\":\"trigger_enter records actorObjectName as the probed object and targetObjectName as the other collider object; Unity may report the reverse callback too\"}");
            return builder.ToString();
        }

        private void AppendObjectMetadata(Transform transform, StringBuilder builder, ref int addedObjects)
        {
            if (transform == null || addedObjects >= maxSceneObjectsForPolicyGeneration)
            {
                return;
            }

            var go = transform.gameObject;
            if (IsLikelyPolicyObject(go))
            {
                if (addedObjects > 0)
                {
                    builder.Append(",");
                }

                builder.Append("{\"name\":\"");
                builder.Append(EscapeMetadata(go.name));
                builder.Append("\",\"path\":\"");
                builder.Append(EscapeMetadata(GetHierarchyPath(transform)));
                builder.Append("\",\"active\":");
                builder.Append(go.activeInHierarchy ? "true" : "false");
                builder.Append(",\"tag\":\"");
                builder.Append(EscapeMetadata(go.tag));
                builder.Append("\",\"layer\":\"");
                builder.Append(EscapeMetadata(LayerMask.LayerToName(go.layer)));
                builder.Append("\",\"components\":\"");
                builder.Append(EscapeMetadata(ComponentSummary(go)));
                builder.Append("\",\"semanticHint\":\"");
                builder.Append(EscapeMetadata(SemanticHint(go)));
                builder.Append("\"}");
                addedObjects++;
            }

            for (var i = 0; i < transform.childCount && addedObjects < maxSceneObjectsForPolicyGeneration; i++)
            {
                AppendObjectMetadata(transform.GetChild(i), builder, ref addedObjects);
            }
        }

        private bool IsLikelyPolicyObject(GameObject go)
        {
            if (go == null)
            {
                return false;
            }

            var name = go.name.ToLowerInvariant();
            if (name.Contains("solenoid")
                || name.Contains("charge")
                || name.Contains("visual")
                || name.Contains("cube")
                || name.Contains("wire")
                || name.Contains("sphere")
                || name.Contains("plane")
                || name.Contains("plate")
                || name.Contains("polar")
                || name.Contains("wave")
                || name.Contains("path")
                || name.Contains("button")
                || name.Contains("field")
                || name.Contains("target")
                || name.Contains("area"))
            {
                return true;
            }

            if (go.GetComponent<BehaviorGuidanceProbe>() != null)
            {
                return true;
            }

            if (IsStateSettingSubregion(go))
            {
                return true;
            }

            var components = go.GetComponents<Component>();
            foreach (var component in components)
            {
                if (component == null)
                {
                    continue;
                }

                var typeName = component.GetType().Name;
                if (typeName.Contains("XRGrab")
                    || typeName.Contains("XRSocket")
                    || typeName.Contains("Interactable"))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsStateSettingSubregion(GameObject go)
        {
            if (go == null)
            {
                return false;
            }

            var name = go.name.ToLowerInvariant();
            var isPolarityName = name == "up"
                || name == "down"
                || name == "red"
                || name == "blue"
                || name == "positive"
                || name == "negative";

            return isPolarityName && HasAncestorName(go.transform, "charge");
        }

        private bool HasAncestorName(Transform transform, string nameFragment)
        {
            var current = transform == null ? null : transform.parent;
            while (current != null)
            {
                if (current.name.IndexOf(nameFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private string BuildCurrentObjectSemanticContext()
        {
            if (taskFlow == null || string.IsNullOrWhiteSpace(taskFlow.CurrentStepExpectedObject))
            {
                return "";
            }

            var expectedObjects = taskFlow.CurrentStepExpectedObject.Split(',');
            var builder = new StringBuilder();
            var added = 0;

            foreach (var expectedObject in expectedObjects)
            {
                var trimmed = expectedObject.Trim();
                var hint = SemanticHint(trimmed);
                if (string.IsNullOrWhiteSpace(trimmed) || string.IsNullOrWhiteSpace(hint))
                {
                    continue;
                }

                if (added == 0)
                {
                    builder.Append(". Required object semantic hints: ");
                }
                else
                {
                    builder.Append("; ");
                }

                builder.Append(trimmed);
                builder.Append(" = ");
                builder.Append(hint);
                added++;
            }

            return builder.ToString();
        }

        private string SemanticHint(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName))
            {
                return "";
            }

            var name = objectName.ToLowerInvariant();
            if (name.Contains("chargebox") || name.Contains("charge box") || name.Contains("charge"))
            {
                return "state-setting container; in electrostatics it may assign charge polarity, while in magnetostatics it may assign current direction or energize a field source";
            }

            if (name == "up"
                || name == "down"
                || name == "red"
                || name == "blue"
                || name == "positive"
                || name == "negative")
            {
                return "state-setting subregion of a charge or current-direction container; trigger_enter may represent selecting polarity or direction";
            }

            if (name.Contains("solenoid"))
            {
                return "current-carrying magnetic field source; it may need to be moved, immersed in a state-setting container, and then placed or observed in a visualization region";
            }

            if (name.Contains("wire"))
            {
                return "current-carrying field source; it may need current direction or energized state before field observation";
            }

            if (name.Contains("visual") || name.Contains("cube") || name.Contains("field"))
            {
                return "field observation or visualization region; trigger_enter may mean the field source is being inspected there";
            }

            if (name.Contains("polar") || name.Contains("quarter") || name.Contains("linear"))
            {
                return "optics or polarization element; likely manipulated to change the observed wave state";
            }

            if (name.Contains("sphere") || name.Contains("plate"))
            {
                return "electrostatics object; may receive charge or participate in field configuration";
            }

            if (name.Contains("button"))
            {
                return "direct interaction control; mouse_down may represent pressing or selecting";
            }

            if (name.Contains("area") || name.Contains("target"))
            {
                return "placement or task target region; trigger_enter may represent reaching the intended region";
            }

            return "";
        }

        private string SemanticHint(GameObject go)
        {
            if (go == null)
            {
                return "";
            }

            var hint = SemanticHint(go.name);
            if (!string.IsNullOrWhiteSpace(hint))
            {
                return hint;
            }

            var components = go.GetComponents<Component>();
            foreach (var component in components)
            {
                if (component == null)
                {
                    continue;
                }

                var typeName = component.GetType().Name;
                if (typeName.IndexOf("Polarizer", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return "optics or polarization element; this object may have a non-semantic mesh name, so use its hierarchy path or parent labels to identify it";
                }
            }

            return "";
        }

        private string ComponentSummary(GameObject go)
        {
            var components = go.GetComponents<Component>();
            var names = new List<string>();

            foreach (var component in components)
            {
                if (component == null)
                {
                    continue;
                }

                var name = component.GetType().Name;
                if (!names.Contains(name))
                {
                    names.Add(name);
                }

                if (names.Count >= 8)
                {
                    break;
                }
            }

            return string.Join(",", names.ToArray());
        }

        private string GetHierarchyPath(Transform transform)
        {
            var names = new List<string>();
            var current = transform;
            while (current != null)
            {
                names.Add(current.name);
                current = current.parent;
            }

            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        private string EscapeMetadata(string value)
        {
            return string.IsNullOrEmpty(value)
                ? ""
                : value.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", " ")
                    .Replace("\r", " ")
                    .Replace("\t", " ");
        }

        private string BuildRecentEventContext()
        {
            if (logger == null || recentEventsInPrompt <= 0)
            {
                return "";
            }

            var events = logger.GetEvents();
            if (events == null || events.Count == 0)
            {
                return "";
            }

            var builder = new StringBuilder();
            builder.Append(" Recent captured events: ");
            var added = 0;

            for (var i = events.Count - 1; i >= 0 && added < recentEventsInPrompt; i--)
            {
                var evt = events[i];
                if (evt == null || evt.objectName == "GuidanceSystem")
                {
                    continue;
                }

                if (added > 0)
                {
                    builder.Append("; ");
                }

                builder.Append(evt.actionType);
                builder.Append(" on ");
                builder.Append(EventObjectLabel(evt));
                builder.Append(" -> ");
                builder.Append(evt.result);
                added++;
            }

            return added == 0 ? "" : builder.Append(".").ToString();
        }

        private string EventObjectLabel(BehaviorGuidanceEvent evt)
        {
            if (evt == null)
            {
                return "";
            }

            var actor = string.IsNullOrEmpty(evt.actorObjectName) ? evt.objectName : evt.actorObjectName;
            if (string.IsNullOrEmpty(evt.targetObjectName))
            {
                return actor;
            }

            return actor + " -> " + evt.targetObjectName;
        }

        private string DescribeLLMMode()
        {
            if (llmClient == null)
            {
                return "disabled, no BehaviorGuidanceLLMClient component";
            }

            if (!llmClient.useLLM)
            {
                return llmClient.useMockWhenLLMDisabled ? "mock/local feedback" : "template feedback";
            }

            return "real API requested, model=" + llmClient.model
                + ", language=" + llmClient.feedbackLanguage
                + ", keySource=" + llmClient.ApiKeySourceDescription()
                + ", screenshot=" + (llmClient.includeGameViewScreenshot ? "on-trigger" : "off")
                + ", labManual=" + llmClient.LabManualSourceDescription();
        }
    }
}
