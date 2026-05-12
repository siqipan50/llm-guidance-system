using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceEvaluationMetrics : MonoBehaviour
    {
        public BehaviorGuidanceLogger logger;
        public bool writeEvaluationSummary = true;
        public bool echoEvaluationSummaryToConsole = true;
        public bool includeInternalEvents = false;
        public bool includeCompletedEvents = false;
        public string metricsFilePrefix = "behavior_guidance_metrics_";
        public float interventionRecoveryWindowSeconds = 60f;

        private readonly Dictionary<string, int> eventResultCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> actionTypeCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> triggerIndicatorCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> progressByStepCounts = new Dictionary<string, int>();

        private float sessionStartTime;
        private float firstProgressTime = -1f;
        private float lastProgressTime = -1f;
        private float completionTime = -1f;
        private float lastInterventionTime = -1f;
        private string lastInterventionIndicator = "";
        private string lastInterventionStepId = "";
        private bool summaryWritten;

        private int totalEvents;
        private int progressEvents;
        private int noProgressEvents;
        private int wrongSequenceEvents;
        private int invalidEvents;
        private int ignoredEvents;
        private int completedEvents;
        private int totalTriggers;
        private int automaticInterventions;
        private int onDemandHelpRequests;
        private int hesitationTriggers;
        private int repeatedIneffectiveTriggers;
        private int wrongSequenceTriggers;
        private int interventionRecoveryCount;

        private void Start()
        {
            sessionStartTime = Time.realtimeSinceStartup;

            if (logger == null)
            {
                logger = BehaviorGuidanceLogger.Instance;
            }

            if (logger != null)
            {
                logger.EventLogged += OnEventLogged;
                logger.TriggerLogged += OnTriggerLogged;
            }
        }

        private void OnDestroy()
        {
            if (logger != null)
            {
                logger.EventLogged -= OnEventLogged;
                logger.TriggerLogged -= OnTriggerLogged;
            }
        }

        private void OnApplicationQuit()
        {
            if (!summaryWritten)
            {
                WriteEvaluationSummary("application_quit", true);
            }
        }

        public string WriteEvaluationSummary(string reason)
        {
            return WriteEvaluationSummary(reason, false);
        }

        private string WriteEvaluationSummary(string reason, bool markFinal)
        {
            if (markFinal)
            {
                summaryWritten = true;
            }

            var summary = BuildSummary(string.IsNullOrEmpty(reason) ? "manual_export" : reason);
            var json = JsonUtility.ToJson(summary, true);
            var path = "";

            if (writeEvaluationSummary)
            {
                try
                {
                    var fileName = (string.IsNullOrEmpty(metricsFilePrefix) ? "behavior_guidance_metrics_" : metricsFilePrefix)
                        + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json";
                    path = Path.Combine(Application.persistentDataPath, fileName);
                    File.WriteAllText(path, json);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[BehaviorGuidance] Failed to write evaluation metrics: " + ex.Message);
                }
            }

            if (echoEvaluationSummaryToConsole)
            {
                Debug.Log("[BehaviorGuidance] Evaluation metrics: events="
                    + summary.totalEvents
                    + ", progress="
                    + summary.progressEvents
                    + ", wrongSequence="
                    + summary.wrongSequenceEvents
                    + ", triggers="
                    + summary.totalTriggers
                    + ", recoveries="
                    + summary.interventionRecoveryCount
                    + ", completed="
                    + summary.taskCompleted
                    + (string.IsNullOrEmpty(path) ? "" : ", path=" + path));
            }

            return path;
        }

        private void OnEventLogged(BehaviorGuidanceEvent evt)
        {
            if (evt == null)
            {
                return;
            }

            var actorName = EventActorName(evt);
            if (evt.actionType == "set_step"
                && actorName == "GuidanceSystem"
                && evt.stepId == "COMPLETED"
                && completionTime < 0f)
            {
                completionTime = Time.realtimeSinceStartup;
            }

            if (!includeInternalEvents && (actorName == "GuidanceSystem" || actorName == "DebugKeyboard"))
            {
                return;
            }

            if (!includeCompletedEvents && evt.result == "completed")
            {
                return;
            }

            totalEvents++;
            AddCount(eventResultCounts, evt.result);
            AddCount(actionTypeCounts, evt.actionType);

            if (evt.result == "progress")
            {
                progressEvents++;
                AddCount(progressByStepCounts, evt.stepId);

                if (firstProgressTime < 0f)
                {
                    firstProgressTime = Time.realtimeSinceStartup;
                }

                lastProgressTime = Time.realtimeSinceStartup;

                if (lastInterventionTime >= 0f
                    && Time.realtimeSinceStartup - lastInterventionTime <= Mathf.Max(1f, interventionRecoveryWindowSeconds))
                {
                    interventionRecoveryCount++;
                    lastInterventionTime = -1f;
                    lastInterventionIndicator = "";
                    lastInterventionStepId = "";
                }
            }
            else if (evt.result == "no_progress")
            {
                noProgressEvents++;
            }
            else if (evt.result == "wrong_sequence")
            {
                wrongSequenceEvents++;
            }
            else if (evt.result == "invalid" || evt.result == "task_mismatch")
            {
                invalidEvents++;
            }
            else if (evt.result == "ignored")
            {
                ignoredEvents++;
            }
            else if (evt.result == "completed")
            {
                completedEvents++;
            }

        }

        private void OnTriggerLogged(GuidanceTrigger trigger)
        {
            if (trigger == null)
            {
                return;
            }

            totalTriggers++;
            AddCount(triggerIndicatorCounts, trigger.indicator);

            if (trigger.indicator == "learner_help_request")
            {
                onDemandHelpRequests++;
            }
            else
            {
                automaticInterventions++;
                lastInterventionTime = Time.realtimeSinceStartup;
                lastInterventionIndicator = trigger.indicator;
                lastInterventionStepId = trigger.stepId;
            }

            if (trigger.indicator == "hesitation_detection")
            {
                hesitationTriggers++;
            }
            else if (trigger.indicator == "repeated_ineffective_action")
            {
                repeatedIneffectiveTriggers++;
            }
            else if (trigger.indicator == "wrong_sequence_detection")
            {
                wrongSequenceTriggers++;
            }
        }

        private BehaviorGuidanceEvaluationSummary BuildSummary(string reason)
        {
            var now = Time.realtimeSinceStartup;
            var duration = now - sessionStartTime;
            var taskCompleted = completionTime >= 0f || (logger != null && logger.currentStepId == "COMPLETED");

            return new BehaviorGuidanceEvaluationSummary
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                reason = reason,
                sceneName = SceneManager.GetActiveScene().name,
                currentStepId = logger == null ? "" : logger.currentStepId,
                logPath = logger == null ? "" : logger.GetLogPath(),
                durationSeconds = duration,
                taskCompleted = taskCompleted,
                taskCompletionSeconds = taskCompleted && completionTime >= 0f ? completionTime - sessionStartTime : -1f,
                firstProgressSeconds = firstProgressTime >= 0f ? firstProgressTime - sessionStartTime : -1f,
                lastProgressSeconds = lastProgressTime >= 0f ? lastProgressTime - sessionStartTime : -1f,
                totalEvents = totalEvents,
                progressEvents = progressEvents,
                noProgressEvents = noProgressEvents,
                wrongSequenceEvents = wrongSequenceEvents,
                invalidEvents = invalidEvents,
                ignoredEvents = ignoredEvents,
                completedEvents = completedEvents,
                totalTriggers = totalTriggers,
                automaticInterventions = automaticInterventions,
                onDemandHelpRequests = onDemandHelpRequests,
                hesitationTriggers = hesitationTriggers,
                repeatedIneffectiveTriggers = repeatedIneffectiveTriggers,
                wrongSequenceTriggers = wrongSequenceTriggers,
                interventionRecoveryCount = interventionRecoveryCount,
                pendingInterventionIndicator = lastInterventionIndicator,
                pendingInterventionStepId = lastInterventionStepId,
                eventResults = ToCounterArray(eventResultCounts),
                actionTypes = ToCounterArray(actionTypeCounts),
                triggerIndicators = ToCounterArray(triggerIndicatorCounts),
                progressByStep = ToCounterArray(progressByStepCounts)
            };
        }

        private string EventActorName(BehaviorGuidanceEvent evt)
        {
            return string.IsNullOrEmpty(evt.actorObjectName) ? evt.objectName : evt.actorObjectName;
        }

        private void AddCount(Dictionary<string, int> counts, string key)
        {
            key = string.IsNullOrEmpty(key) ? "(empty)" : key;
            if (!counts.ContainsKey(key))
            {
                counts[key] = 0;
            }

            counts[key]++;
        }

        private CounterItem[] ToCounterArray(Dictionary<string, int> counts)
        {
            var items = new List<CounterItem>();
            foreach (var pair in counts)
            {
                items.Add(new CounterItem { name = pair.Key, count = pair.Value });
            }

            items.Sort((a, b) => b.count.CompareTo(a.count));
            return items.ToArray();
        }
    }

    [Serializable]
    public class BehaviorGuidanceEvaluationSummary
    {
        public string timestamp;
        public string reason;
        public string sceneName;
        public string currentStepId;
        public string logPath;
        public float durationSeconds;
        public bool taskCompleted;
        public float taskCompletionSeconds;
        public float firstProgressSeconds;
        public float lastProgressSeconds;
        public int totalEvents;
        public int progressEvents;
        public int noProgressEvents;
        public int wrongSequenceEvents;
        public int invalidEvents;
        public int ignoredEvents;
        public int completedEvents;
        public int totalTriggers;
        public int automaticInterventions;
        public int onDemandHelpRequests;
        public int hesitationTriggers;
        public int repeatedIneffectiveTriggers;
        public int wrongSequenceTriggers;
        public int interventionRecoveryCount;
        public string pendingInterventionIndicator;
        public string pendingInterventionStepId;
        public CounterItem[] eventResults;
        public CounterItem[] actionTypes;
        public CounterItem[] triggerIndicators;
        public CounterItem[] progressByStep;
    }
}
