using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceTaskFlow : MonoBehaviour
    {
        public BehaviorGuidanceLogger logger;
        public List<TaskStep> steps = new List<TaskStep>();
        public int currentStepIndex;
        public string configFileName = "behavior_task_flow_static_magnetic.json";
        public bool autoSelectConfigByScene = true;
        public bool loadConfigOnStart = true;
        public bool experimentCompleted;
        public string activePolicySource = "built-in/default";
        public float postProgressDuplicateTriggerWindowSeconds = 0.75f;

        private TaskStep lastCompletedStep;
        private float lastCompletedStepTime = -999f;
        private string lastCompletedActionType = "";
        private string lastCompletedActorName = "";
        private string lastCompletedTargetName = "";

        public string CurrentStepId
        {
            get
            {
                if (experimentCompleted)
                {
                    return "COMPLETED";
                }

                if (steps.Count == 0 || currentStepIndex < 0 || currentStepIndex >= steps.Count)
                {
                    return "S1";
                }

                return steps[currentStepIndex].stepId;
            }
        }

        public string CurrentStepGoal
        {
            get
            {
                if (experimentCompleted)
                {
                    return "The configured task flow has already been completed.";
                }

                if (steps.Count == 0 || currentStepIndex < 0 || currentStepIndex >= steps.Count)
                {
                    return "No task flow is configured.";
                }

                return steps[currentStepIndex].goal;
            }
        }

        public string CurrentStepExpectedObject
        {
            get
            {
                var step = CurrentStep;
                if (step == null)
                {
                    return "";
                }

                return string.Join(", ", CollectExpectedObjectLabels(step).ToArray());
            }
        }

        public string CurrentStepExpectedAction
        {
            get
            {
                var step = CurrentStep;
                return step == null ? "" : step.expectedActionType;
            }
        }

        private void Reset()
        {
            BuildDefaultStaticMagneticFieldFlow();
        }

        private void Awake()
        {
            if (loadConfigOnStart && TryLoadConfig())
            {
                return;
            }

            if (steps.Count == 0)
            {
                BuildDefaultStaticMagneticFieldFlow();
            }
        }

        private void Start()
        {
            if (logger == null)
            {
                logger = BehaviorGuidanceLogger.Instance;
            }

            if (logger != null)
            {
                logger.SetStep(CurrentStepId);
            }
        }

        public TaskEvaluation Evaluate(BehaviorGuidanceEvent evt)
        {
            if (experimentCompleted)
            {
                return TaskEvaluation.NoProgress("The configured task flow has already been completed.");
            }

            if (steps.Count == 0)
            {
                return TaskEvaluation.NoProgress("No task flow is configured.");
            }

            var currentStep = steps[Mathf.Clamp(currentStepIndex, 0, steps.Count - 1)];

            if (Matches(evt, currentStep))
            {
                var completed = currentStep.stepId;
                RememberCompletedEvent(evt, currentStep);
                AdvanceStep();
                return TaskEvaluation.Progress("Completed " + completed + ": " + currentStep.goal);
            }

            if (IsImmediateDuplicateOfLastCompletedStep(evt))
            {
                return TaskEvaluation.NoProgress("Ignored immediate duplicate trigger after step transition.");
            }

            var futureIndex = FindMatchingFutureStep(evt);
            if (futureIndex > currentStepIndex)
            {
                if (evt.actionType == "transform_moved")
                {
                    return TaskEvaluation.NoProgress("Movement is tracked as interaction evidence but does not complete the current ordered task step.");
                }

                return TaskEvaluation.WrongSequence(
                    "This action matches " + steps[futureIndex].stepId
                    + ", but the current required step is " + currentStep.stepId
                    + ": " + currentStep.goal);
            }

            if (evt.actionType == "transform_moved")
            {
                return TaskEvaluation.NoProgress("Movement is tracked as interaction evidence but does not complete the current ordered task step.");
            }

            return TaskEvaluation.NoProgress("The event did not match the current task goal: " + currentStep.goal);
        }

        public void BuildDefaultStaticMagneticFieldFlow()
        {
            steps.Clear();

            steps.Add(new TaskStep
            {
                stepId = "S1",
                goal = "Pick up or begin moving the solenoid toward the charge box.",
                actorObjectNameContains = "Solenoid",
                expectedActionType = "transform_moved"
            });

            steps.Add(new TaskStep
            {
                stepId = "S2",
                goal = "Immerse the solenoid into the charge box.",
                actorObjectNameContains = "Solenoid",
                targetObjectNameContains = "Chargebox",
                expectedActionType = "trigger_enter"
            });

            steps.Add(new TaskStep
            {
                stepId = "S3",
                goal = "Observe the visualization cube after the solenoid enters the area.",
                actorObjectNameContains = "Solenoid",
                targetObjectNameContains = "Visualization_Cube",
                expectedActionType = "trigger_enter"
            });

            currentStepIndex = 0;
            experimentCompleted = false;
            activePolicySource = "built-in/default static magnetic flow";
            ResetTransitionMemory();
        }

        public bool TryLoadConfig()
        {
            var resolvedConfigFileName = ResolveConfigFileName();
            var path = Path.Combine(Application.streamingAssetsPath, resolvedConfigFileName);

            if (!File.Exists(path) && !string.IsNullOrEmpty(configFileName) && configFileName != resolvedConfigFileName)
            {
                var explicitPath = Path.Combine(Application.streamingAssetsPath, configFileName);
                if (File.Exists(explicitPath))
                {
                    path = explicitPath;
                    resolvedConfigFileName = configFileName;
                }
            }

            if (!File.Exists(path))
            {
                Debug.Log("[BehaviorGuidance] Task flow config not found, using built-in default: " + path);
                return false;
            }

            try
            {
                var json = File.ReadAllText(path);
                var config = JsonUtility.FromJson<TaskFlowConfig>(json);

                if (config == null || config.steps == null || config.steps.Length == 0)
                {
                    Debug.LogWarning("[BehaviorGuidance] Task flow config is empty, using built-in default.");
                    return false;
                }

                steps.Clear();
                steps.AddRange(config.steps);
                configFileName = resolvedConfigFileName;
                currentStepIndex = 0;
                experimentCompleted = false;
                activePolicySource = path;
                ResetTransitionMemory();

                Debug.Log("[BehaviorGuidance] Loaded task flow config for "
                    + config.experimentId + " (" + steps.Count + " steps) from " + path);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to load task flow config: " + ex.Message);
                return false;
            }
        }

        public bool ApplyConfigJson(string json, string sourceDescription)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                Debug.LogWarning("[BehaviorGuidance] Generated task flow config is empty.");
                return false;
            }

            try
            {
                var config = JsonUtility.FromJson<TaskFlowConfig>(json);
                if (!IsValidConfig(config))
                {
                    Debug.LogWarning("[BehaviorGuidance] Generated task flow config is invalid.");
                    return false;
                }

                steps.Clear();
                steps.AddRange(config.steps);
                currentStepIndex = 0;
                experimentCompleted = false;
                activePolicySource = string.IsNullOrEmpty(sourceDescription) ? "runtime/generated" : sourceDescription;
                ResetTransitionMemory();

                if (logger != null)
                {
                    logger.SetStep(CurrentStepId);
                }

                Debug.Log("[BehaviorGuidance] Applied task flow config for "
                    + config.experimentId + " (" + steps.Count + " steps) from " + activePolicySource);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to apply generated task flow config: " + ex.Message);
                return false;
            }
        }

        public string ExportConfigJson()
        {
            var config = new TaskFlowConfig
            {
                experimentId = "current_runtime_flow",
                sceneName = SceneManager.GetActiveScene().name,
                steps = steps.ToArray()
            };

            return JsonUtility.ToJson(config, true);
        }

        private bool IsValidConfig(TaskFlowConfig config)
        {
            if (config == null || config.steps == null || config.steps.Length == 0)
            {
                return false;
            }

            foreach (var step in config.steps)
            {
                if (step == null
                    || string.IsNullOrWhiteSpace(step.stepId)
                    || string.IsNullOrWhiteSpace(step.goal))
                {
                    return false;
                }
            }

            return true;
        }

        private void AdvanceStep()
        {
            if (currentStepIndex < steps.Count - 1)
            {
                currentStepIndex++;
            }
            else
            {
                experimentCompleted = true;
            }

            if (logger != null)
            {
                logger.SetStep(experimentCompleted ? "COMPLETED" : CurrentStepId);
            }
        }

        private TaskStep CurrentStep
        {
            get
            {
                if (experimentCompleted || steps.Count == 0 || currentStepIndex < 0 || currentStepIndex >= steps.Count)
                {
                    return null;
                }

                return steps[currentStepIndex];
            }
        }

        private int FindMatchingFutureStep(BehaviorGuidanceEvent evt)
        {
            for (var i = currentStepIndex + 1; i < steps.Count; i++)
            {
                if (Matches(evt, steps[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private bool IsImmediateDuplicateOfLastCompletedStep(BehaviorGuidanceEvent evt)
        {
            if (evt == null
                || lastCompletedStep == null
                || evt.actionType != "trigger_enter"
                || Time.realtimeSinceStartup - lastCompletedStepTime > postProgressDuplicateTriggerWindowSeconds)
            {
                return false;
            }

            return IsSameTriggerPairAsLastCompletedEvent(evt);
        }

        private void ResetTransitionMemory()
        {
            lastCompletedStep = null;
            lastCompletedStepTime = -999f;
            lastCompletedActionType = "";
            lastCompletedActorName = "";
            lastCompletedTargetName = "";
        }

        private void RememberCompletedEvent(BehaviorGuidanceEvent evt, TaskStep step)
        {
            lastCompletedStep = step;
            lastCompletedStepTime = Time.realtimeSinceStartup;
            lastCompletedActionType = evt == null ? "" : evt.actionType;
            lastCompletedActorName = NormalizeEventName(EventActorName(evt));
            lastCompletedTargetName = NormalizeEventName(EventTargetName(evt));
        }

        private bool IsSameTriggerPairAsLastCompletedEvent(BehaviorGuidanceEvent evt)
        {
            if (evt == null || string.IsNullOrEmpty(lastCompletedActionType))
            {
                return false;
            }

            if (!string.Equals(evt.actionType, lastCompletedActionType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var actor = NormalizeEventName(EventActorName(evt));
            var target = NormalizeEventName(EventTargetName(evt));
            if (string.IsNullOrEmpty(actor) && string.IsNullOrEmpty(target))
            {
                return false;
            }

            return (string.Equals(actor, lastCompletedActorName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(target, lastCompletedTargetName, StringComparison.OrdinalIgnoreCase))
                || (string.Equals(actor, lastCompletedTargetName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(target, lastCompletedActorName, StringComparison.OrdinalIgnoreCase));
        }

        private string NormalizeEventName(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? ""
                : value.Replace("(Clone)", "").Trim();
        }

        private string ResolveConfigFileName()
        {
            if (!autoSelectConfigByScene && !string.IsNullOrEmpty(configFileName))
            {
                return configFileName;
            }

            var sceneName = SceneManager.GetActiveScene().name;
            if (sceneName == "Static_Magnetic_Field")
            {
                return "behavior_task_flow_static_magnetic.json";
            }

            if (sceneName == "Static_Electric_Field")
            {
                return "behavior_task_flow_static_electric.json";
            }

            if (sceneName == "Wave_Polarization")
            {
                return "behavior_task_flow_wave_polarization.json";
            }

            return "behavior_task_flow_" + ToSnakeCase(sceneName) + ".json";
        }

        private string ToSnakeCase(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "default";
            }

            return value.Trim().Replace(" ", "_").Replace("-", "_").ToLowerInvariant();
        }

        private bool Matches(BehaviorGuidanceEvent evt, TaskStep step)
        {
            if (!string.IsNullOrEmpty(step.expectedActionType)
                && evt.actionType != step.expectedActionType)
            {
                return false;
            }

            if (HasActorOrTargetConstraint(step))
            {
                return MatchesActorTarget(evt, step) && MatchesDetailConstraints(evt, step);
            }

            return MatchesLegacyObjectConstraints(evt, step) && MatchesDetailConstraints(evt, step);
        }

        private bool HasActorOrTargetConstraint(TaskStep step)
        {
            return HasNameConstraint(step.actorObjectNameContains, step.actorObjectNameContainsAny)
                || HasNameConstraint(step.targetObjectNameContains, step.targetObjectNameContainsAny);
        }

        private bool HasNameConstraint(string contains, string[] containsAny)
        {
            return !string.IsNullOrEmpty(contains)
                || (containsAny != null && containsAny.Length > 0);
        }

        private bool MatchesActorTarget(BehaviorGuidanceEvent evt, TaskStep step)
        {
            var hasActorConstraint = HasNameConstraint(step.actorObjectNameContains, step.actorObjectNameContainsAny);
            var hasTargetConstraint = evt.actionType == "trigger_enter"
                && HasNameConstraint(step.targetObjectNameContains, step.targetObjectNameContainsAny);

            if (evt.actionType == "trigger_enter" && hasActorConstraint && hasTargetConstraint)
            {
                var actorName = EventActorName(evt);
                var targetName = EventTargetName(evt);

                if (MatchesNameConstraint(actorName, step.actorObjectNameContains, step.actorObjectNameContainsAny)
                    && MatchesTargetConstraint(evt, step.targetObjectNameContains, step.targetObjectNameContainsAny))
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(targetName)
                    && MatchesNameConstraint(targetName, step.actorObjectNameContains, step.actorObjectNameContainsAny)
                    && MatchesNameConstraint(actorName, step.targetObjectNameContains, step.targetObjectNameContainsAny))
                {
                    return true;
                }

                return !string.IsNullOrEmpty(targetName)
                    && MatchesNameConstraint(targetName, step.actorObjectNameContains, step.actorObjectNameContainsAny)
                    && MatchesNameConstraint(targetName, step.targetObjectNameContains, step.targetObjectNameContainsAny);
            }

            if (hasActorConstraint
                && !MatchesNameConstraint(EventActorName(evt), step.actorObjectNameContains, step.actorObjectNameContainsAny))
            {
                return false;
            }

            if (hasTargetConstraint
                && !MatchesTargetConstraint(evt, step.targetObjectNameContains, step.targetObjectNameContainsAny))
            {
                return false;
            }

            return true;
        }

        private bool MatchesTargetConstraint(BehaviorGuidanceEvent evt, string contains, string[] containsAny)
        {
            if (MatchesNameConstraint(EventTargetName(evt), contains, containsAny))
            {
                return true;
            }

            return string.IsNullOrEmpty(evt.targetObjectName)
                && MatchesNameConstraint(evt.detail, contains, containsAny);
        }

        private string EventActorName(BehaviorGuidanceEvent evt)
        {
            if (evt == null)
            {
                return "";
            }

            return string.IsNullOrEmpty(evt.actorObjectName) ? evt.objectName : evt.actorObjectName;
        }

        private string EventTargetName(BehaviorGuidanceEvent evt)
        {
            if (evt == null)
            {
                return "";
            }

            return evt.targetObjectName;
        }

        private bool MatchesLegacyObjectConstraints(BehaviorGuidanceEvent evt, TaskStep step)
        {
            return MatchesNameConstraint(EventActorName(evt), step.expectedObjectNameContains, step.expectedObjectNameContainsAny);
        }

        private bool MatchesDetailConstraints(BehaviorGuidanceEvent evt, TaskStep step)
        {
            return MatchesNameConstraint(evt.detail, step.expectedDetailContains, step.expectedDetailContainsAny);
        }

        private bool MatchesNameConstraint(string value, string contains, string[] containsAny)
        {
            if (!string.IsNullOrEmpty(contains)
                && (string.IsNullOrEmpty(value)
                    || value.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0))
            {
                return false;
            }

            if (containsAny == null || containsAny.Length == 0)
            {
                return true;
            }

            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            foreach (var expectedName in containsAny)
            {
                if (!string.IsNullOrEmpty(expectedName)
                    && value.IndexOf(expectedName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private List<string> CollectExpectedObjectLabels(TaskStep step)
        {
            var labels = new List<string>();
            AddExpectedObjectLabel(labels, step.actorObjectNameContains);
            AddExpectedObjectLabels(labels, step.actorObjectNameContainsAny);
            AddExpectedObjectLabel(labels, step.targetObjectNameContains);
            AddExpectedObjectLabels(labels, step.targetObjectNameContainsAny);
            AddExpectedObjectLabel(labels, step.expectedObjectNameContains);
            AddExpectedObjectLabels(labels, step.expectedObjectNameContainsAny);
            return labels;
        }

        private void AddExpectedObjectLabels(List<string> labels, string[] values)
        {
            if (values == null)
            {
                return;
            }

            foreach (var value in values)
            {
                AddExpectedObjectLabel(labels, value);
            }
        }

        private void AddExpectedObjectLabel(List<string> labels, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            foreach (var existing in labels)
            {
                if (string.Equals(existing, value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            labels.Add(value.Trim());
        }
    }

    [Serializable]
    public class TaskStep
    {
        public string stepId;
        public string goal;
        public string actorObjectNameContains;
        public string[] actorObjectNameContainsAny;
        public string targetObjectNameContains;
        public string[] targetObjectNameContainsAny;
        public string expectedObjectNameContains;
        public string[] expectedObjectNameContainsAny;
        public string expectedDetailContains;
        public string[] expectedDetailContainsAny;
        public string expectedActionType;
    }

    [Serializable]
    public class TaskFlowConfig
    {
        public string experimentId;
        public string sceneName;
        public TaskStep[] steps;
    }

    public struct TaskEvaluation
    {
        public string result;
        public string detail;

        public static TaskEvaluation Progress(string detail)
        {
            return new TaskEvaluation { result = "progress", detail = detail };
        }

        public static TaskEvaluation WrongSequence(string detail)
        {
            return new TaskEvaluation { result = "wrong_sequence", detail = detail };
        }

        public static TaskEvaluation NoProgress(string detail)
        {
            return new TaskEvaluation { result = "no_progress", detail = detail };
        }
    }
}
