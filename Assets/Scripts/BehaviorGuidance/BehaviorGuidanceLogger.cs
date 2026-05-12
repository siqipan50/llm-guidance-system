using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceLogger : MonoBehaviour
    {
        public static BehaviorGuidanceLogger Instance { get; private set; }

        public string currentStepId = "S1";
        public bool writeJsonLines = true;
        public bool echoToConsole = true;
        public bool writeSessionSummary = true;
        public bool echoEventsAfterCompletion = false;
        public bool includeInternalEventsInSessionSummary = false;
        public bool includeCompletedEventsInSessionSummary = false;

        private readonly List<BehaviorGuidanceEvent> events = new List<BehaviorGuidanceEvent>();
        private readonly List<GuidanceTrigger> triggers = new List<GuidanceTrigger>();
        private string logPath;
        private float sessionStartTime;

        public event Action<BehaviorGuidanceEvent> EventLogged;
        public event Action<GuidanceTrigger> TriggerLogged;

        private void Awake()
        {
            Instance = this;
            sessionStartTime = Time.realtimeSinceStartup;
            var fileName = "behavior_guidance_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jsonl";
            logPath = Path.Combine(Application.persistentDataPath, fileName);
            Debug.Log("[BehaviorGuidance] Log path: " + logPath);
        }

        private void OnApplicationQuit()
        {
            if (writeSessionSummary)
            {
                WriteSessionSummary("application_quit");
            }
        }

        public void SetStep(string stepId)
        {
            currentStepId = string.IsNullOrEmpty(stepId) ? currentStepId : stepId;
            LogEvent("GuidanceSystem", "set_step", "progress", "Current step set to " + currentStepId, transform.position);
        }

        public void LogEvent(string objectName, string actionType, string result, string detail, Vector3 position)
        {
            LogEvent(objectName, "", actionType, result, detail, position);
        }

        public void LogEvent(string actorObjectName, string targetObjectName, string actionType, string result, string detail, Vector3 position)
        {
            var evt = BehaviorGuidanceEvent.Create(
                SceneManager.GetActiveScene().name,
                currentStepId,
                actorObjectName,
                targetObjectName,
                actionType,
                result,
                detail,
                position);

            events.Add(evt);

            // Let listeners classify the event before it is persisted or echoed.
            // This keeps saved study traces aligned with the final guidance decision.
            EventLogged?.Invoke(evt);

            AppendLine("EVENT", JsonUtility.ToJson(evt));

            if (echoToConsole && (echoEventsAfterCompletion || currentStepId != "COMPLETED" || actorObjectName == "GuidanceSystem"))
            {
                Debug.Log("[BehaviorGuidance] Event " + evt.actionType + " / " + evt.result + " / " + EventObjectLabel(evt));
            }
        }

        public void LogTrigger(GuidanceTrigger trigger)
        {
            triggers.Add(trigger);
            AppendLine("TRIGGER", JsonUtility.ToJson(trigger));

            if (echoToConsole)
            {
                Debug.Log("[BehaviorGuidance] Trigger " + trigger.indicator + ": " + trigger.observedBehavior);
            }

            TriggerLogged?.Invoke(trigger);
        }

        public void LogFeedback(GuidanceTrigger trigger, string message, string source, bool displayed, string discardReason)
        {
            var record = GuidanceFeedbackRecord.Create(trigger, message, source, displayed, discardReason);
            AppendLine("FEEDBACK", JsonUtility.ToJson(record));

            if (echoToConsole)
            {
                Debug.Log("[BehaviorGuidance] Feedback record "
                    + record.indicator
                    + " / source="
                    + record.source
                    + " / displayed="
                    + record.displayed
                    + " / "
                    + record.message);
            }
        }

        public IReadOnlyList<BehaviorGuidanceEvent> GetEvents()
        {
            return events;
        }

        public IReadOnlyList<GuidanceTrigger> GetTriggers()
        {
            return triggers;
        }

        public string GetLogPath()
        {
            return logPath;
        }

        public void WriteSessionSummary(string reason)
        {
            var summaryEvents = CollectSummaryEvents();
            var summary = new BehaviorGuidanceSessionSummary
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                sceneName = SceneManager.GetActiveScene().name,
                currentStepId = currentStepId,
                durationSeconds = Time.realtimeSinceStartup - sessionStartTime,
                totalEvents = summaryEvents.Count,
                totalTriggers = triggers.Count,
                eventResults = BuildEventCounter("result", summaryEvents),
                actionTypes = BuildEventCounter("actionType", summaryEvents),
                triggerIndicators = BuildTriggerCounter()
            };

            AppendLine("SUMMARY", JsonUtility.ToJson(summary));

            Debug.Log("[BehaviorGuidance] Session summary written. Events="
                + summary.totalEvents
                + ", triggers="
                + summary.totalTriggers
                + ", currentStep="
                + summary.currentStepId
                + ", reason="
                + reason
                + ", path="
                + logPath);
        }

        private void AppendLine(string recordType, string json)
        {
            if (!writeJsonLines)
            {
                return;
            }

            try
            {
                File.AppendAllText(logPath, "{\"type\":\"" + recordType + "\",\"payload\":" + json + "}" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to write log: " + ex.Message);
            }
        }

        private List<BehaviorGuidanceEvent> CollectSummaryEvents()
        {
            if (includeInternalEventsInSessionSummary)
            {
                return new List<BehaviorGuidanceEvent>(events);
            }

            var filtered = new List<BehaviorGuidanceEvent>();
            foreach (var evt in events)
            {
                if (evt == null || evt.objectName == "GuidanceSystem" || evt.objectName == "DebugKeyboard")
                {
                    continue;
                }

                if (!includeCompletedEventsInSessionSummary && evt.result == "completed")
                {
                    continue;
                }

                filtered.Add(evt);
            }

            return filtered;
        }

        private CounterItem[] BuildEventCounter(string fieldName, List<BehaviorGuidanceEvent> sourceEvents)
        {
            var counts = new Dictionary<string, int>();

            foreach (var evt in sourceEvents)
            {
                var key = fieldName == "actionType" ? evt.actionType : evt.result;
                AddCount(counts, key);
            }

            return ToCounterArray(counts);
        }

        private CounterItem[] BuildTriggerCounter()
        {
            var counts = new Dictionary<string, int>();

            foreach (var trigger in triggers)
            {
                AddCount(counts, trigger.indicator);
            }

            return ToCounterArray(counts);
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
    }
}
