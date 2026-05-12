using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceRuleEngine : MonoBehaviour
    {
        public BehaviorGuidanceLogger logger;
        public BehaviorGuidanceTaskFlow taskFlow;
        public BehaviorGuidanceConfig config = new BehaviorGuidanceConfig();
        public bool monitoringPaused;
        public string monitoringPauseReason = "";
        public float ignoreEventsUntil;

        private float lastProgressTime;
        private float lastActivityTime;
        private float lastTriggerTime;
        private string lastActionKey = "";
        private float repeatedWindowStart;
        private int repeatedActionCount;
        private int invalidActionCount;

        public event Action<GuidanceTrigger> RuleTriggered;

        private void Start()
        {
            if (logger == null)
            {
                logger = BehaviorGuidanceLogger.Instance;
            }

            if (taskFlow == null)
            {
                taskFlow = GetComponent<BehaviorGuidanceTaskFlow>();
            }

            if (taskFlow == null)
            {
                taskFlow = gameObject.AddComponent<BehaviorGuidanceTaskFlow>();
                taskFlow.logger = logger;
                Debug.Log("[BehaviorGuidance] TaskFlow component was missing and has been created automatically.");
            }

            lastProgressTime = Time.realtimeSinceStartup;
            lastActivityTime = Time.realtimeSinceStartup;

            if (logger != null)
            {
                logger.EventLogged += OnEventLogged;
            }
        }

        private void OnDestroy()
        {
            if (logger != null)
            {
                logger.EventLogged -= OnEventLogged;
            }
        }

        private void Update()
        {
            if (monitoringPaused || Time.realtimeSinceStartup < ignoreEventsUntil)
            {
                return;
            }

            DetectHesitation();
            HandleDebugHotkeys();
        }

        private void OnEventLogged(BehaviorGuidanceEvent evt)
        {
            if (ShouldIgnoreForMonitoring(evt))
            {
                evt.stepId = CurrentStep();
                evt.result = "ignored";
                evt.detail = monitoringPaused
                    ? "Monitoring is paused: " + monitoringPauseReason
                    : "Event occurred during policy activation grace period.";
                return;
            }

            if (taskFlow != null
                && taskFlow.experimentCompleted
                && evt.objectName != "GuidanceSystem"
                && evt.objectName != "DebugKeyboard")
            {
                evt.stepId = taskFlow.CurrentStepId;
                evt.result = "completed";
                evt.detail = "The configured task flow has already been completed.";
                return;
            }

            if (taskFlow != null && evt.objectName != "GuidanceSystem" && evt.objectName != "DebugKeyboard")
            {
                var evaluatedStepId = taskFlow.CurrentStepId;
                var evaluation = taskFlow.Evaluate(evt);
                evt.stepId = evaluation.result == "progress" ? evaluatedStepId : taskFlow.CurrentStepId;
                evt.result = evaluation.result;
                evt.detail = evaluation.detail;

                Debug.Log("[BehaviorGuidance] TaskFlow " + EventObjectLabel(evt) + " -> " + evt.result + ": " + evt.detail);
            }

            if (evt.objectName == "DebugKeyboard")
            {
                return;
            }

            if (evt.objectName != "GuidanceSystem")
            {
                lastActivityTime = Time.realtimeSinceStartup;
            }

            if (evt.result == "progress")
            {
                lastProgressTime = Time.realtimeSinceStartup;
                lastActivityTime = Time.realtimeSinceStartup;
                repeatedActionCount = 0;
                invalidActionCount = 0;
                return;
            }

            DetectRepeatedIneffectiveAction(evt);
            DetectInvalidAction(evt);
        }

        public void PauseMonitoring(string reason)
        {
            monitoringPaused = true;
            monitoringPauseReason = string.IsNullOrEmpty(reason) ? "paused" : reason;
            ResetDetectionState();
        }

        public void ResumeMonitoring(float graceSeconds)
        {
            monitoringPaused = false;
            monitoringPauseReason = "";
            ignoreEventsUntil = Time.realtimeSinceStartup + Mathf.Max(0f, graceSeconds);
            ResetDetectionState();
        }

        public void ResetDetectionState()
        {
            var now = Time.realtimeSinceStartup;
            lastProgressTime = now;
            lastActivityTime = now;
            lastTriggerTime = 0f;
            lastActionKey = "";
            repeatedWindowStart = now;
            repeatedActionCount = 0;
            invalidActionCount = 0;
        }

        private bool ShouldIgnoreForMonitoring(BehaviorGuidanceEvent evt)
        {
            if (evt == null || evt.objectName == "GuidanceSystem" || evt.objectName == "DebugKeyboard")
            {
                return false;
            }

            return monitoringPaused || Time.realtimeSinceStartup < ignoreEventsUntil;
        }

        private void DetectHesitation()
        {
            if (taskFlow != null && taskFlow.experimentCompleted)
            {
                return;
            }

            var now = Time.realtimeSinceStartup;
            if (now - lastProgressTime < config.hesitationThresholdSeconds)
            {
                return;
            }

            if (now - lastActivityTime < config.hesitationActivityGraceSeconds)
            {
                return;
            }

            if (!CanTrigger())
            {
                return;
            }

            var trigger = GuidanceTrigger.Create(
                SceneManager.GetActiveScene().name,
                CurrentStep(),
                "hesitation_detection",
                "procedural_hint",
                "The learner stayed on the current step for " + Mathf.RoundToInt(config.hesitationThresholdSeconds) + " seconds without progress or recent captured interaction. Current task goal: " + CurrentGoal() + ". Required object hint: " + CurrentExpectedObject() + ".",
                "Find " + ReadableObjectName(CurrentExpectedObject()) + " and interact with it to continue.");

            Fire(trigger);
            lastProgressTime = now;
            lastActivityTime = now;
        }

        private void DetectRepeatedIneffectiveAction(BehaviorGuidanceEvent evt)
        {
            if (evt.actionType == "transform_moved")
            {
                return;
            }

            var key = evt.stepId + "|" + EventObjectLabel(evt) + "|" + evt.actionType + "|" + evt.result;

            if (key != lastActionKey || Time.realtimeSinceStartup - repeatedWindowStart > config.repeatedActionWindowSeconds)
            {
                lastActionKey = key;
                repeatedWindowStart = Time.realtimeSinceStartup;
                repeatedActionCount = 1;
                return;
            }

            repeatedActionCount++;

            if (repeatedActionCount < config.repeatedActionCount || !CanTrigger())
            {
                return;
            }

            var trigger = GuidanceTrigger.Create(
                evt.sceneName,
                evt.stepId,
                "repeated_ineffective_action",
                "reflection_prompt",
                "The learner repeated " + evt.actionType + " on " + EventObjectLabel(evt) + " " + repeatedActionCount + " times without progress. Current task goal: " + CurrentGoal() + ".",
                "Pause and compare " + EventObjectLabel(evt) + " with the current goal before repeating the same move.");

            Fire(trigger);
            repeatedActionCount = 0;
        }

        private void DetectInvalidAction(BehaviorGuidanceEvent evt)
        {
            if (evt.result != "invalid" && evt.result != "task_mismatch" && evt.result != "wrong_sequence")
            {
                return;
            }

            invalidActionCount++;

            if (invalidActionCount < config.invalidActionCount || !CanTrigger())
            {
                return;
            }

            var indicator = evt.result == "wrong_sequence" ? "wrong_sequence_detection" : "task_state_mismatch";
            var feedbackType = evt.result == "wrong_sequence" ? "next_step_hint" : "conceptual_hint";

            var trigger = GuidanceTrigger.Create(
                evt.sceneName,
                evt.stepId,
                indicator,
                feedbackType,
                "The learner produced " + invalidActionCount + " " + evt.result + " event. Latest detail: " + evt.detail + ". Current task goal: " + CurrentGoal() + ". Required object hint: " + CurrentExpectedObject() + ".",
                "Complete this step first: " + CurrentGoal());

            Fire(trigger);
            invalidActionCount = 0;
        }

        private bool CanTrigger()
        {
            return Time.realtimeSinceStartup - lastTriggerTime > 3f;
        }

        private string CurrentStep()
        {
            return logger == null ? config.defaultStepId : logger.currentStepId;
        }

        private string CurrentGoal()
        {
            return taskFlow == null ? "the current lab step" : taskFlow.CurrentStepGoal;
        }

        private string CurrentExpectedObject()
        {
            return taskFlow == null ? "" : taskFlow.CurrentStepExpectedObject;
        }

        private string CurrentExpectedAction()
        {
            return taskFlow == null ? "" : taskFlow.CurrentStepExpectedAction;
        }

        private string ReadableObjectName(string objectName)
        {
            return string.IsNullOrEmpty(objectName) ? "the required object" : objectName.Replace("_", " ");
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

        private void Fire(GuidanceTrigger trigger)
        {
            lastTriggerTime = Time.realtimeSinceStartup;
            var mode = trigger.indicator == "learner_help_request" ? "On-demand" : "Automatic";
            Debug.Log("[BehaviorGuidance] " + mode + " guidance trigger: " + trigger.indicator + " / " + trigger.feedbackType + ".");
            logger?.LogTrigger(trigger);
            RuleTriggered?.Invoke(trigger);
        }

        private void HandleDebugHotkeys()
        {
            if (!config.enableHotkeys || logger == null)
            {
                return;
            }

            if (!DebugHotkeyModifierHeld())
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.P))
            {
                logger.LogEvent("DebugKeyboard", "manual_progress", "progress", "Manual progress marker.", transform.position);
            }
            else if (Input.GetKeyDown(KeyCode.H))
            {
                var trigger = GuidanceTrigger.Create(SceneManager.GetActiveScene().name, CurrentStep(), "hesitation_detection", "procedural_hint", "Manual hesitation test.", "Try checking the current instruction and identify the next object to interact with.");
                Fire(trigger);
            }
            else if (Input.GetKeyDown(KeyCode.R))
            {
                logger.LogEvent("DebugKeyboard", "repeated_test", "no_progress", "Manual repeated action test.", transform.position);
            }
            else if (Input.GetKeyDown(KeyCode.I))
            {
                logger.LogEvent("DebugKeyboard", "invalid_configuration_test", "invalid", "Manual invalid configuration test.", transform.position);
            }
            else if (Input.GetKeyDown(KeyCode.S))
            {
                logger.LogEvent("DebugKeyboard", "wrong_sequence_test", "wrong_sequence", "Manual wrong sequence test.", transform.position);
            }
            else if (Input.GetKeyDown(KeyCode.L))
            {
                var stepId = CurrentStep();
                var goal = CurrentGoal();
                var expectedObject = CurrentExpectedObject();
                var expectedAction = CurrentExpectedAction();
                var trigger = GuidanceTrigger.Create(
                    SceneManager.GetActiveScene().name,
                    stepId,
                    "learner_help_request",
                    "on_demand_hint",
                    "The learner actively requested help while working on " + stepId
                        + ". Current task goal: " + goal
                        + ". Required object hint: " + expectedObject
                        + ". Required action hint: " + (string.IsNullOrEmpty(expectedAction) ? "any interaction" : expectedAction) + ".",
                    "Complete this step first: " + goal);
                Fire(trigger);
            }
            else if (Input.GetKeyDown(KeyCode.T))
            {
                logger.WriteSessionSummary("manual_hotkey");
                var metrics = GetComponent<BehaviorGuidanceEvaluationMetrics>();
                if (metrics != null)
                {
                    metrics.WriteEvaluationSummary("manual_hotkey");
                }
            }
        }

        private bool DebugHotkeyModifierHeld()
        {
            var controlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            return controlHeld && shiftHeld;
        }
    }
}

